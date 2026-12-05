using System;
using System.Windows;
using sk0ya.Loomo.App.DependencyInjection;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.App.Views;
using sk0ya.Loomo.App.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using sk0ya.Loomo.Core.Settings;

namespace sk0ya.Loomo.App;

public partial class App : Application
{
    private ServiceProvider? _services;
    private InstanceRelayServer? _relay;
    /// <summary>新しい版へ乗り換えるために閉じている（ターミナルのシェルを常駐ホストに残す）。</summary>
    private bool _handoff;
    /// <summary>乗り換えで閉じたあとに起こす新しい版の実行ファイル。</summary>
    private string? _handoffTo;

    protected override void OnStartup(StartupEventArgs e)
    {
        // データのフォルダーの指定（LOOMO_DATA_DIR）を読んで、子のプロセスへは渡さない（LoomoDataPaths.Capture）。
        LoomoDataPaths.Capture();
        StartupProfiler.Mark("OnStartup 開始");

        // 乗り換えで前の Loomo に起こされた：前の Loomo が常駐ホストのシェルを放すまで待つ（同じシェルは先勝ち・§34.5）。
        if (StartupArguments.TryGetHandoffFrom(e.Args) is { } previous)
            WaitForPreviousLoomo(previous);

        // 普段使いの安定版の置き場（stable\next）から起きた：前の版が閉じたので固定のフォルダーへ写し、そこから起こし直す。
        if (StableInstall.TryInstallAndRelaunch(e.Args))
        {
            Shutdown();
            return;
        }

        // 既定のアプリとして起こされた（ファイル・URL・フォルダーが渡された）なら、まず起動中の部屋へ渡す。
        // 全部渡せたらこのプロセスは何も開かずに終わる——部屋を増やさない（ExternalOpenRouting）。
        // 何も渡されていない普通の起動は問い合わせすらしない（起動を遅くしない）。
        var startupRequest = ExternalOpenStartup.Dispatch(StartupArguments.Parse(e.Args));
        if (startupRequest is null)
        {
            Shutdown();
            return;
        }

        // 未処理例外でアプリが落ちるとき、Debug.Assert で例外の詳細（型・メッセージ・スタック）を出す。
        // Debug ビルドではアサートダイアログに全文が表示され、その場で内訳を確認できる（Release は無効）。
        RegisterUnhandledExceptionAsserts();

        // エディタ構築の初回JITコスト（.vimrc 解析パス, 約250ms）をバックグラウンドで先に償却する。
        // WPF 初期化と並行して走らせ、最初の VimEditorControl 生成がウォーム済みパス（約1ms）に
        // 当たるようにする。fire-and-forget が想定された使い方（プロセス毎に一度だけ実行・スレッド安全）。
        _ = Editor.Controls.VimEditorControl.WarmUpAsync();

        // ワークスペース一覧＋アクティブぶんの読込（実測 ~137ms。大半は System.Text.Json の初回コスト）は
        // ShellViewModel の解決中＝WPF 初期化と直列に払っていた。ここで先に走らせておくと、その時間が
        // WPF 初期化と並走して消える。結果を受け取るのは WorkspaceListViewModel の ctor。
        WorkspaceStateStore.BeginStartupLoad();

        base.OnStartup(e);

        // 確認・入力のモーダルの見た目（ロジック側の Dialogs はビューを知らない）。
        Dialogs.Use(LoomoMessageBox.Show, InputDialog.Prompt);

        // 汎用ホスト（Host.CreateDefaultBuilder）は appsettings.json 探索・環境変数/コマンドライン構成・
        // 既定ロギングプロバイダ（Console/Debug/EventSource/EventLog）の登録を起動毎に行うが、本アプリは
        // どれも使わない。臨界パスを縮めるため最小の ServiceProvider を直接構築する。
        var services = new ServiceCollection();
        ConfigureServices(services);
        _services = services.BuildServiceProvider();
        StartupProfiler.Mark("ServiceProvider 構築完了");

        _services.GetRequiredService<AppBootstrapper>().Initialize();

        // 端末の常駐ホスト（§34）を先に起こしておく。前回ふつうに閉じたならホストも終わっていて、最初の
        // ターミナルがホストの起動を待つことになる。WPF の初期化と並べればその待ちが消える（使わなければ
        // ホストはセッションの無いまま 1 分で自分から終わる）。
        if (_services.GetRequiredService<LoomoSettings>().PersistentTerminalSessions)
        {
            var ptyHost = _services.GetRequiredService<sk0ya.Loomo.Services.Terminal.PtyHostClient>();
            _ = Task.Run(ptyHost.EnsureHostStarted);
        }

        // 文書の本文検索の一時キャッシュ：ほかに Loomo がいなければ、前回落ちて消し損ねたぶんを捨てる。
        // プロセス列挙を伴うので起動の臨界パスには載せない。
        _ = Task.Run(sk0ya.Loomo.Services.Search.DocumentTextCache.CleanupIfLastInstance);

        // 取り込み待ちのログイン情報を流し込む（設計書 §21.5.4）。ここでしかできない——
        // Login Data は稼働中の WebView2 が掴んでいて書けず、WebView2 がまだ1つも作られていないのは
        // この瞬間だけ。待ちが無いときはファイルの有無を見るだけで抜ける（起動を遅くしない）。
        var pendingImport = ApplyPendingPasswordImport();

        // 前回のプロセスが残した上書き退避先を片付ける（台帳に控えたぶんだけ）。臨界パスへは載せない。
        _ = System.Threading.Tasks.Task.Run(ConflictBackupJournal.Sweep);

        // タスクバーの Recent から起動された場合も、通常のフォルダー引数と同じ経路で
        // ワークスペースを先にアクティブ化する。ShellWindow 解決後だと空の初期ペインを
        // いったん作ってから切り替えることになるため、ウィンドウ生成前に済ませる。
        // 中継の受け口はウィンドウより先に立てる。同時に起こされた兄弟プロセス（複数ファイルを一度に開いた等）が
        // 待っているのはこれ——立ったら取り合いを降りて、後から来た要求を受け始める（届いたものは初フレームまで溜める）。
        _relay = new InstanceRelayServer(InstanceRelay.PipeName(Environment.ProcessId));
        var workspace = _services.GetRequiredService<IWorkspaceService>();
        // ローカル HTML が部品として読める範囲＝そのページを担当するワークスペースフォルダー（§21.5.1）。
        LocalFileServer.UseWorkspace(workspace);
        workspace.FoldersChanged += (_, _) => _relay.SetFolders(workspace.Folders);
        _relay.SetFolders(workspace.Folders);
        ExternalOpenStartup.ReleaseElection();

        if (startupRequest.WorkspaceFolder is { } startupFolder)
            _services.GetRequiredService<WorkspaceListViewModel>().ActivateFolder(startupFolder);

        var shell = _services.GetRequiredService<ShellWindow>();
        shell.AttachExternalOpen(_relay, startupRequest);
        shell.AttachFileMoveParticipant(_services.GetRequiredService<LspFileMoveParticipant>());
        StartupProfiler.Mark("ShellWindow 解決完了");
        // 新しい版への乗り換え（普段使いの安定版の入れ替え）：ふつうに閉じるがホストへ「終わる」とは言わない。
        // シェルは落ちたときと同じく常駐ホストに残り、次に起きた版が同じタブ ID で繋ぎ直す——ターミナルの
        // 中で動いている Claude Code もそのまま続く（§34.6）。
        var shellClosed = false;
        shell.Closed += (_, _) => shellClosed = true;
        _relay.HandoffRequested += executable => Dispatcher.BeginInvoke(() =>
        {
            if (shellClosed)
                return;
            _handoff = true;
            _handoffTo = executable;
            shell.Close();   // Closed は Close の中で同期に飛ぶ
            if (!shellClosed)
                (_handoff, _handoffTo) = (false, null);   // 閉じられなかった。次のふつうの終了ではシェルを片づける
        });
        shell.ContentRendered += (_, _) => StartupProfiler.Mark("ContentRendered（初フレーム）");
        // 裏での取得（§24.92）は初フレームの後から。起動の重い時間に git を足さない。
        shell.ContentRendered += (_, _) => _services.GetRequiredService<GitAutoFetchScheduler>().Start();
        shell.Show();
        StartupProfiler.Mark("Show() 呼び出し完了");
        // MCP サーバーなど窓の無いプロセスが出したサインインのアカウント選択が Loomo の奥に隠れるのを、前面にいる間だけ引き上げる（§34.12.1）
        sk0ya.Loomo.App.Services.SignInDialogRaiser.Start();

        // 取り込みの結果はここで出す。ToastService は購読者がいなければ黙って捨てる作りで、
        // 購読者（ToastHostViewModel）が生まれるのは ShellWindow を解決した後——
        // 適用した場所でそのまま鳴らすと、成功も失敗も<b>誰にも届かない</b>。
        pendingImport?.Invoke();
    }

    /// <summary>他のブラウザから取り込んだログイン情報を、WebView2 がまだ動いていないうちに
    /// プロファイルへ流し込む（設計書 §21.5.4）。待ちが無ければ何もしない。
    /// <b>失敗しても起動は続ける</b>——取り込みのために部屋が開かないのは本末転倒で、
    /// 控えは残るので次の起動でやり直せる。</summary>
    /// <returns>利用者へ伝えることがあれば、それを鳴らす仕事。ウィンドウが出てから呼ぶ。</returns>
    private static Action? ApplyPendingPasswordImport()
    {
        try
        {
            if (!new PendingPasswordImportStore().HasPending)
                return null;
            var result = LoginDataWriter.ApplyPending(Services.WebViewProfile.UserDataFolder);
            StartupProfiler.Mark("取り込み待ちのログイン情報を適用");
            if (result.Error is { } error)
                return () => ToastService.Error($"ログイン情報を取り込めませんでした: {error}");
            if (result.Added > 0)
                return () => ToastService.Success($"ログイン情報 {result.Added} 件を取り込みました。");
            // 全部が重複だった＝やることは済んでいる。黙って終える（何度も同じ通知を出さない）。
            return null;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[取り込み] 保留分の適用に失敗: {ex}");
            return null;
        }
    }

    private static void ConfigureServices(IServiceCollection services)
    {
        services
            .AddLoomoCore()
            .AddLoomoGit()
            .AddLoomoEditorSupport()
            .AddLoomoPresentation();
    }

    // アプリを落としうる 3 系統の未処理例外をそれぞれ捕まえ、Debug.Assert で詳細を出す。
    //   - DispatcherUnhandledException : UI スレッド（大半のクラッシュ）
    //   - AppDomain.UnhandledException : UI 以外のスレッド（バックグラウンドスレッド等）
    //   - TaskScheduler.UnobservedTaskException : await されず GC された Task の例外
    private void RegisterUnhandledExceptionAsserts()
    {
        DispatcherUnhandledException += (_, args) =>
            AssertException(args.Exception, "Dispatcher（UI スレッド）");

        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            AssertException(args.ExceptionObject as Exception, "AppDomain（非 UI スレッド）");

        System.Threading.Tasks.TaskScheduler.UnobservedTaskException += (_, args) =>
            AssertException(args.Exception, "未観測 Task");
    }

    private static void AssertException(Exception? ex, string source)
    {
        if (ex is null)
            return;

        // Debug.Assert は Debug ビルドでプロセスを即 FailFast させる＝直後に何も書けないので、
        // 先に %APPDATA%/Loomo/crash.log へ残す（アサートのダイアログが出ない環境では、これだけが
        // 手掛かりになる）。書き込み自体が失敗してもアサートは必ず出す。
        try
        {
            var path = Path.Combine(
                LoomoDataPaths.Roaming, "crash.log");
            File.AppendAllText(path,
                $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] 未処理例外（{source}）{Environment.NewLine}{ex}{Environment.NewLine}{Environment.NewLine}");
        }
        catch { }

        // ToString() は型・メッセージ・スタックトレース・InnerException 連鎖まで含む。
        System.Diagnostics.Debug.Assert(false, $"未処理例外（{source}）", ex.ToString());
    }

    protected override void OnExit(ExitEventArgs e)
    {
        // 上書き貼り付けの退避先（.loomo-conflict-*）は Undo のためだけに残している隠しコピーなので、
        // 履歴と一緒にここで捨てる。落ちて通らなかったぶんは次回起動の Sweep が拾う。
        try { _services?.GetService<FileOperationHistory>()?.Clear(); } catch { }
        sk0ya.Loomo.App.Services.SignInDialogRaiser.Stop();
        // 端末の常駐ホスト（§34.6）：最後の Loomo が正常に終わるならシェルを残さない。落ちたときはここを通らないので、
        // シェルは生き残って次の起動で戻る。
        // 新しい版への乗り換えのときは伝えない（シェルを次の版へ渡す）。
        if (!_handoff)
            try { _services?.GetService<sk0ya.Loomo.Services.Terminal.PtyHostClient>()?.Leave(); } catch { }
        // 文書の本文検索の一時キャッシュは、最後の Loomo が終わるときに捨てる（ほかが動いていれば残す）。
        try { sk0ya.Loomo.Services.Search.DocumentTextCache.CleanupIfLastInstance(); } catch { }
        if (_handoffTo is { } next)
            StartHandoffTarget(next);
        _relay?.Dispose();
        _services?.Dispose();
        base.OnExit(e);
    }

    /// <summary>乗り換えで閉じた：新しい版を起こす（<c>--handoff-from</c> でこのプロセスの終わりを待たせる）。
    /// 起こすのはこのプロセス——頼んできたターミナルの中から起こすと、新しい版がそのタブと一緒に終わるため。</summary>
    private static void StartHandoffTarget(string executable)
    {
        try
        {
            var start = new System.Diagnostics.ProcessStartInfo(executable)
            {
                UseShellExecute = false,
                WorkingDirectory = System.IO.Path.GetDirectoryName(executable)!,
            };
            start.ArgumentList.Add(StartupArguments.HandoffFromOption);
            start.ArgumentList.Add(Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture));
            // 同じデータのまま乗り換える。データの置き場所の指定は起動時にこのプロセスの環境から消してあるので
            // （LoomoDataPaths.Capture）、明示して渡さないと開発版の乗り換えが普段使いのデータで立ち上がる。
            if (LoomoDataPaths.IsOverridden)
                start.Environment[LoomoDataPaths.DataDirectoryVariable] = LoomoDataPaths.Roaming;
            System.Diagnostics.Process.Start(start)?.Dispose();
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or System.IO.IOException)
        {
            // 起こせなかった。シェルはホストに残っているので、人がスタートメニューから開けば繋ぎ直す。
            System.Diagnostics.Trace.WriteLine($"新しい版を起こせませんでした: {ex.Message}");
        }
    }

    /// <summary>前の Loomo が終わるまで待つ（長くても 30 秒。それを過ぎたら待たずに立ち上がる）。</summary>
    private static void WaitForPreviousLoomo(int processId)
    {
        try
        {
            using var previous = System.Diagnostics.Process.GetProcessById(processId);
            using var self = System.Diagnostics.Process.GetCurrentProcess();
            // 前の Loomo がもう終わって PID が別のプロセスに使い回されていたら、待つ相手ではない。
            if (string.Equals(previous.ProcessName, self.ProcessName, StringComparison.OrdinalIgnoreCase))
                previous.WaitForExit(TimeSpan.FromSeconds(30));
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // もう居ない。
        }
    }
}
