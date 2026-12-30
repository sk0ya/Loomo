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
    /// <summary>全体の系統（設定・ワークスペースの一覧など）。</summary>
    private ServiceProvider? _services;

    /// <summary>ワークスペース個別の系統。スコープ 1 つが部屋 1 つ。</summary>
    private IServiceScope? _room;
    private InstanceRelayServer? _relay;
    /// <summary>新しい版へ乗り換えるために閉じている（ターミナルのシェルを常駐ホストに残す）。</summary>
    private bool _handoff;
    /// <summary>乗り換えで閉じたあとに起こす新しい版の実行ファイル。</summary>
    private string? _handoffTo;
    /// <summary>ソースの更新での作り直し（§46）。安定版か bin\Debug で動いているときだけ。</summary>
    private SelfUpdateFeature? _selfUpdate;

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

        // 前回ソースの更新から作った新しい版が入れ替えを待っている（§46）：そちらを起こして終わる。
        if (SelfUpdateLayout.TryStartPendingVersion(e.Args))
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

        // 未処理例外：crash.log に残し、何が起きたかをダイアログで出す。UI スレッドの例外は落とさずに続ける。
        RegisterUnhandledExceptionHandlers();

        // エディタ構築の初回JITコスト（.vimrc 解析パス, 約250ms）をバックグラウンドで先に償却する。
        // WPF 初期化と並行して走らせ、最初の VimEditorControl 生成がウォーム済みパス（約1ms）に
        // 当たるようにする。fire-and-forget が想定された使い方（プロセス毎に一度だけ実行・スレッド安全）。
        _ = Editor.Controls.VimEditorControl.WarmUpAsync();

        // ワークスペース一覧＋アクティブぶんの読込（実測 ~137ms。大半は System.Text.Json の初回コスト）は
        // ShellViewModel の解決中＝WPF 初期化と直列に払っていた。ここで先に走らせておくと、その時間が
        // WPF 初期化と並走して消える。結果を受け取るのは WorkspaceListViewModel の ctor。
        WorkspaceStartupLoad.Begin();

        base.OnStartup(e);
        sk0ya.Loomo.Services.Terminal.TerminalTraceLog.Start();   // 再現しない端末の不具合の手がかり（§34.14）

        // 確認・入力のモーダルの見た目（ロジック側の Dialogs はビューを知らない）。
        Dialogs.Use(LoomoMessageBox.Show, InputDialog.Prompt);

        // 汎用ホスト（Host.CreateDefaultBuilder）は appsettings.json 探索・環境変数/コマンドライン構成・
        // 既定ロギングプロバイダ（Console/Debug/EventSource/EventLog）の登録を起動毎に行うが、本アプリは
        // どれも使わない。臨界パスを縮めるため最小の ServiceProvider を直接構築する。
        var services = new ServiceCollection();
        ConfigureServices(services);
        _services = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        _room = _services.CreateScope();
        var room = _room.ServiceProvider;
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

        // やめた機能（PDF の本文検索）が残したキャッシュを捨てる。無ければ何もしない。
        _ = Task.Run(sk0ya.Loomo.Services.Search.RetiredSearchCaches.Delete);
        _ = Task.Run(TrailStore.PrewarmDriver);   // 軌跡の最初の読み込み（UI スレッド）より先に SQLite を読み込んでおく

        // 取り込み待ちのログイン情報を流し込む（設計書 §21.5.4）。ここでしかできない——
        // Login Data は稼働中の WebView2 が掴んでいて書けず、WebView2 がまだ1つも作られていないのは
        // この瞬間だけ。待ちが無いときはファイルの有無を見るだけで抜ける（起動を遅くしない）。
        var pendingImport = ApplyPendingPasswordImport();

        // 前回のプロセスが残した上書き退避先を片付ける（台帳に控えたぶんだけ）。臨界パスへは載せない。
        // 別の Loomo が動いているあいだは触らない——そちらの「元に戻す」がまだ使う。
        _ = System.Threading.Tasks.Task.Run(() =>
        {
            if (!OtherLoomoRunning()) ConflictBackupJournal.Sweep();
        });

        // タスクバーの Recent から起動された場合も、通常のフォルダー引数と同じ経路で
        // ワークスペースを先にアクティブ化する。ShellWindow 解決後だと空の初期ペインを
        // いったん作ってから切り替えることになるため、ウィンドウ生成前に済ませる。
        // 中継の受け口はウィンドウより先に立てる。同時に起こされた兄弟プロセス（複数ファイルを一度に開いた等）が
        // 待っているのはこれ——立ったら取り合いを降りて、後から来た要求を受け始める（届いたものは初フレームまで溜める）。
        _relay = new InstanceRelayServer(InstanceRelay.PipeName(Environment.ProcessId));
        var workspace = room.GetRequiredService<IWorkspaceService>();
        // ローカル HTML が部品として読める範囲＝そのページを担当するワークスペースフォルダー（§21.5.1）。
        LocalFileServer.UseWorkspace(workspace);
        workspace.FoldersChanged += (_, _) => _relay.SetFolders(workspace.Folders);
        _relay.SetFolders(workspace.Folders);
        ExternalOpenStartup.ReleaseElection();

        if (startupRequest.WorkspaceFolder is { } startupFolder)
            room.GetRequiredService<WorkspaceListViewModel>().ActivateFolder(startupFolder);

        var shell = room.GetRequiredService<ShellWindow>();
        shell.AttachExternalOpen(_relay, startupRequest);
        shell.AttachFileMoveParticipant(room.GetRequiredService<LspFileMoveParticipant>());
        StartupProfiler.Mark("ShellWindow 解決完了");
        // 新しい版への乗り換え（普段使いの安定版の入れ替え）：ふつうに閉じるがホストへ「終わる」とは言わない。
        // シェルは落ちたときと同じく常駐ホストに残り、次に起きた版が同じタブ ID で繋ぎ直す——ターミナルの
        // 中で動いている Claude Code もそのまま続く（§34.6）。
        var shellClosed = false;
        shell.Closed += (_, _) => shellClosed = true;
        void Handoff(string executable)
        {
            if (shellClosed)
                return;
            _handoff = true;
            _handoffTo = executable;
            shell.Close();   // Closed は Close の中で同期に飛ぶ
            if (!shellClosed)
                (_handoff, _handoffTo) = (false, null);   // 閉じられなかった。次のふつうの終了ではシェルを片づける
        }
        _relay.HandoffRequested += executable => Dispatcher.BeginInvoke(() => Handoff(executable));
        // ソースが pull されたら作り直して、手が空いたときに同じ乗り換えで入れ替える（§46）。安定版か bin\Debug で動いているときだけ。
        shell.ContentRendered += (_, _) =>
        {
            _selfUpdate = SelfUpdateFeature.TryCreate(
                _services.GetRequiredService<LoomoSettings>(), shell.StableSwitchBlocker, Handoff);
            _selfUpdate?.Start();
        };
        shell.ContentRendered += (_, _) => StartupProfiler.Mark("ContentRendered（初フレーム）");
        // ここからは UI スレッドの未処理例外を落とさずに続ける（部屋が出来上がっている）。
        shell.ContentRendered += (_, _) => _roomReady = true;
        // 裏での取得（§24.92）は初フレームの後から。起動の重い時間に git を足さない。
        shell.ContentRendered += (_, _) =>
        {
            var autoFetch = room.GetRequiredService<GitAutoFetchScheduler>();
            autoFetch.TerminalGitRunning = shell.IsRemoteGitRunningInTerminal;   // ターミナルの git とぶつけない
            autoFetch.Start();
        };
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
            .AddLoomoShared()
            .AddLoomoRoom();
    }

    // アプリを落としうる 3 系統の未処理例外をそれぞれ捕まえ、crash.log に残して人に見せる。
    //   - DispatcherUnhandledException : UI スレッド（大半）。部屋が出来上がっていれば処理済みにして続ける
    //     ——いまの操作は途中で止まるが、Loomo ごと落ちてターミナルの中の作業まで失うよりよい。
    //   - AppDomain.UnhandledException : UI 以外のスレッド。.NET はここから戻ると必ず終了するので、知らせてから終わる。
    //   - TaskScheduler.UnobservedTaskException : await されず GC された Task の例外。落ちないので、トーストで知らせる。
    // 以前は Debug.Assert を出していたが、.NET の Debug.Assert はダイアログを出さずに FailFast する（Debug ビルドが即終了した）。
    private void RegisterUnhandledExceptionHandlers()
    {
        DispatcherUnhandledException += (_, args) =>
        {
            const string source = "Dispatcher（UI スレッド）";
            WriteCrashLog(args.Exception, source);
            BreakIfDebugging();
            // 起動の途中（部屋がまだ無い）は続けても窓の無い Loomo が残るだけ。知らせて今までどおり終わる。
            var continuing = _roomReady;
            args.Handled = continuing;
            if (continuing)
            {
                // 投げた処理のスタックを抜けてから出す（ダイアログの入れ子のメッセージループで同じ処理が走り直さないように）。
                var exception = args.Exception;
                Dispatcher.BeginInvoke(() => ShowCrashDialog(exception, source, continuing: true));
            }
            else
            {
                ShowCrashDialog(args.Exception, source, continuing: false);
            }
        };

        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            const string source = "AppDomain（非 UI スレッド）";
            if (args.ExceptionObject is not Exception exception)
                return;
            WriteCrashLog(exception, source);
            AppendCrashLog(_exceptionRuns.Flush());   // このあと終わるので、数えかけの合計もここで書く
            BreakIfDebugging();
            // このスレッドから戻るとプロセスは終わる。終わる前に何が起きたかだけは見せる（Win32 のメッセージボックス：どのスレッドからでも出せる）。
            try
            {
                MessageBox.Show(UnhandledExceptionReport.DialogText(exception, source, CrashLogPath, continuing: false),
                    "Loomo：例外", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            catch { }
        };

        System.Threading.Tasks.TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            WriteCrashLog(args.Exception, "未観測 Task");
            args.SetObserved();
            var text = UnhandledExceptionReport.ToastText(args.Exception);
            // 呼ばれるのはファイナライザーのスレッド。
            Dispatcher.BeginInvoke(() => ToastService.Warning(text));
        };
    }

    /// <summary>部屋（ShellWindow）が初フレームまで出来上がった。ここからは UI スレッドの未処理例外を落とさずに続ける。</summary>
    private volatile bool _roomReady;

    /// <summary>同じ所で投げ続けるとき（描画・レイアウトのたび等）、ダイアログを積み重ねない。閉じてから 5 秒は記録だけ。</summary>
    private readonly UnhandledExceptionThrottle _crashDialogs = new(TimeSpan.FromSeconds(5));

    /// <summary>同じ例外の連発は、全文もダイアログも 1 回だけ。30 秒途切れたら別の出来事として扱う。</summary>
    private readonly UnhandledExceptionRuns _exceptionRuns = new(TimeSpan.FromSeconds(30));

    private static bool OtherLoomoRunning()
    {
        using var me = System.Diagnostics.Process.GetCurrentProcess();
        return System.Diagnostics.Process.GetProcessesByName(me.ProcessName).Length > 1;
    }

    private static string CrashLogPath => Path.Combine(LoomoDataPaths.Roaming, "crash.log");

    private void WriteCrashLog(Exception exception, string source)
        => AppendCrashLog(_exceptionRuns.Record(exception, source, DateTime.Now));

    private static void AppendCrashLog(string text)
    {
        if (text.Length == 0)
            return;
        // 書き込み自体が失敗しても、見せる・続けるほうは止めない。
        try { File.AppendAllText(CrashLogPath, text); }
        catch { }
    }

    private static void BreakIfDebugging()
    {
        if (System.Diagnostics.Debugger.IsAttached)
            System.Diagnostics.Debugger.Break();
    }

    private void ShowCrashDialog(Exception exception, string source, bool continuing)
    {
        if (!_exceptionRuns.NeedsDialog(exception))
            return;   // 同じ例外の連発は 1 回だけ見せる
        if (!_crashDialogs.TryBegin())
            return;   // 出している間・閉じた直後の続きは crash.log にだけ残る
        _exceptionRuns.MarkDialogShown(exception);
        try
        {
            LoomoMessageBox.Show(null, UnhandledExceptionReport.DialogText(exception, source, CrashLogPath, continuing),
                "Loomo：例外", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        catch
        {
            // 自前のダイアログが出せない（リソースが壊れた等）ときは Win32 の箱で。
            try
            {
                MessageBox.Show(UnhandledExceptionReport.DialogText(exception, source, CrashLogPath, continuing),
                    "Loomo：例外", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            catch { }
        }
        finally
        {
            _crashDialogs.Closed();
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        // 上書き貼り付けの退避先（.loomo-conflict-*）は Undo のためだけに残している隠しコピーなので、
        // 履歴と一緒にここで捨てる。落ちて通らなかったぶんは次回起動の Sweep が拾う。
        try { _room?.ServiceProvider.GetService<FileOperationHistory>()?.Clear(); } catch { }
        sk0ya.Loomo.App.Services.SignInDialogRaiser.Stop();
        _selfUpdate?.Dispose();
        // 端末の常駐ホスト（§34.6）：最後の Loomo が正常に終わるならシェルを残さない。落ちたときはここを通らないので、
        // シェルは生き残って次の起動で戻る。
        // 新しい版への乗り換えのときは伝えない（シェルを次の版へ渡す）。
        if (!_handoff)
            try { _services?.GetService<sk0ya.Loomo.Services.Terminal.PtyHostClient>()?.Leave(); } catch { }
        if (_handoffTo is { } next)
            StartHandoffTarget(next);
        _relay?.Dispose();
        _room?.Dispose();
        _services?.Dispose();
        AppendCrashLog(_exceptionRuns.Flush());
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
