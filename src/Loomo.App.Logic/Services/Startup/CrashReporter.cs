namespace sk0ya.Loomo.App.Services;

/// <summary>
/// アプリを落としうる 3 系統の未処理例外をそれぞれ捕まえ、crash.log に残して人に見せる。箱（Loomo.App）と部屋（Loomo.Room）が 1 つずつ持つ。
/// <list type="bullet">
/// <item>DispatcherUnhandledException：UI スレッド（大半）。<see cref="Ready"/> の後なら処理済みにして続ける
/// ——いまの操作は途中で止まるが、Loomo ごと落ちてターミナルの中の作業まで失うよりよい。</item>
/// <item>AppDomain.UnhandledException：UI 以外のスレッド。.NET はここから戻ると必ず終了するので、知らせてから終わる。</item>
/// <item>TaskScheduler.UnobservedTaskException：await されず GC された Task の例外。落ちないので、トーストで知らせる。</item>
/// </list>
/// 以前は Debug.Assert を出していたが、.NET の Debug.Assert はダイアログを出さずに FailFast する（Debug ビルドが即終了した）。
/// </summary>
internal sealed class CrashReporter
{
    /// <summary>画面が出来上がった。ここからは UI スレッドの未処理例外を落とさずに続ける。</summary>
    public volatile bool Ready;

    /// <summary>同じ所で投げ続けるとき（描画・レイアウトのたび等）、ダイアログを積み重ねない。閉じてから 5 秒は記録だけ。</summary>
    private readonly UnhandledExceptionThrottle _dialogs = new(TimeSpan.FromSeconds(5));

    /// <summary>同じ例外の連発は、全文もダイアログも 1 回だけ。30 秒途切れたら別の出来事として扱う。</summary>
    private readonly UnhandledExceptionRuns _runs = new(TimeSpan.FromSeconds(30));

    private static string LogPath => Path.Combine(LoomoDataPaths.Roaming, "crash.log");

    public CrashReporter(Application application)
    {
        var dispatcher = application.Dispatcher;
        application.DispatcherUnhandledException += (_, args) =>
        {
            const string source = "Dispatcher（UI スレッド）";
            Write(args.Exception, source);
            BreakIfDebugging();
            // 起動の途中（画面がまだ無い）は続けても窓の無い Loomo が残るだけ。知らせて今までどおり終わる。
            var continuing = Ready;
            args.Handled = continuing;
            if (continuing)
            {
                // 投げた処理のスタックを抜けてから出す（ダイアログの入れ子のメッセージループで同じ処理が走り直さないように）。
                var exception = args.Exception;
                dispatcher.BeginInvoke(() => ShowDialog(exception, source, continuing: true));
            }
            else
            {
                ShowDialog(args.Exception, source, continuing: false);
            }
        };

        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            const string source = "AppDomain（非 UI スレッド）";
            if (args.ExceptionObject is not Exception exception)
                return;
            Write(exception, source);
            Flush();   // このあと終わるので、数えかけの合計もここで書く
            BreakIfDebugging();
            // このスレッドから戻るとプロセスは終わる。終わる前に何が起きたかだけは見せる（Win32 のメッセージボックス：どのスレッドからでも出せる）。
            ShowPlain(exception, source, continuing: false);
        };

        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            Write(args.Exception, "未観測 Task");
            args.SetObserved();
            var text = UnhandledExceptionReport.ToastText(args.Exception);
            // 呼ばれるのはファイナライザーのスレッド。
            dispatcher.BeginInvoke(() => ToastService.Warning(text));
        };
    }

    /// <summary>数えかけの連発の合計を書く（終わるとき）。</summary>
    public void Flush() => Append(_runs.Flush());

    private void Write(Exception exception, string source) => Append(_runs.Record(exception, source, DateTime.Now));

    private static void Append(string text)
    {
        if (text.Length == 0)
            return;
        // 書き込み自体が失敗しても、見せる・続けるほうは止めない。
        try { File.AppendAllText(LogPath, text); }
        catch { }
    }

    private static void BreakIfDebugging()
    {
        if (Debugger.IsAttached)
            Debugger.Break();
    }

    private void ShowDialog(Exception exception, string source, bool continuing)
    {
        if (!_runs.NeedsDialog(exception))
            return;   // 同じ例外の連発は 1 回だけ見せる
        if (!_dialogs.TryBegin())
            return;   // 出している間・閉じた直後の続きは crash.log にだけ残る
        _runs.MarkDialogShown(exception);
        try
        {
            Dialogs.Message(null, UnhandledExceptionReport.DialogText(exception, source, LogPath, continuing),
                "Loomo：例外", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        catch
        {
            // 自前のダイアログが出せない（リソースが壊れた等）ときは Win32 の箱で。
            ShowPlain(exception, source, continuing);
        }
        finally
        {
            _dialogs.Closed();
        }
    }

    private static void ShowPlain(Exception exception, string source, bool continuing)
    {
        try
        {
            MessageBox.Show(UnhandledExceptionReport.DialogText(exception, source, LogPath, continuing),
                "Loomo：例外", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        catch { }
    }
}
