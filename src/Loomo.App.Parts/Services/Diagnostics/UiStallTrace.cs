using System;
using System.Diagnostics;
using System.Reflection;
using System.Threading;
using System.Windows.Threading;
using sk0ya.Loomo.Services.Terminal;

namespace sk0ya.Loomo.App.Services;

/// <summary>
/// UI スレッドが止まった時刻・長さ・そのとき走っていた処理の名前を <see cref="TerminalTraceLog"/> へ残す（設計 §34.14）。
/// 普段使いの版でいつも動く。詳しく測る <see cref="UiJankProfiler"/>（開発時だけ・24ms から）と違い、人が「固まった」と感じる長さだけを拾う。
/// <para>裏のスレッドが 0.1 秒おきに UI スレッドへ合図を送り、返らなければ、いま走っている Dispatcher の処理の名前（メソッド名）を控える。
/// クリックなど窓のメッセージから直に走る処理には名前が無いので、最後に受け取った窓メッセージの番号（<see cref="UiMessageMarks"/>）と直前の節目（<see cref="Note"/>）も添える。</para>
/// </summary>
internal sealed class UiStallTrace
{
    /// <summary>合図は 0.1 秒おきなので、止まりはじめから合図までのぶん短く測れる。0.3 秒の停止を漏らさない値。</summary>
    internal const int StallMs = 200;
    private const int IntervalMs = 100;
    private const long NoteNearMs = 10_000;

    private static (string Name, long At)? s_note;
    private static readonly object s_noteGate = new();

    private readonly Dispatcher _dispatcher;
    private readonly TerminalTraceLog _log;
    private readonly UiMessageMarks _messages = new();
    private volatile DispatcherOperation? _running;
    private volatile bool _stopped;

    private UiStallTrace(Dispatcher dispatcher, TerminalTraceLog log)
    {
        _dispatcher = dispatcher;
        _log = log;
        dispatcher.Hooks.OperationStarted += OnStarted;
        dispatcher.Hooks.OperationCompleted += OnCompleted;
        new Thread(Watch) { IsBackground = true, Name = "UiStallTrace", Priority = ThreadPriority.AboveNormal }.Start();
    }

    /// <summary>UI スレッドから呼ぶ。記録先が無ければ（テスト）何もしない。</summary>
    public static UiStallTrace? Start(Dispatcher dispatcher, TerminalTraceLog? log)
        => log is null ? null : new UiStallTrace(dispatcher, log);

    /// <summary>止まりやすい所の節目（固定の名前だけ。パスやタブの名前は渡さない）。</summary>
    public static void Note(string name)
    {
        lock (s_noteGate) s_note = (name, Environment.TickCount64);
    }

    /// <summary>UI スレッドから呼ぶ。</summary>
    internal void Stop()
    {
        _stopped = true;
        _messages.Dispose();
        _dispatcher.Hooks.OperationStarted -= OnStarted;
        _dispatcher.Hooks.OperationCompleted -= OnCompleted;
    }

    private void OnStarted(object? sender, DispatcherHookEventArgs e) => _running = e.Operation;
    private void OnCompleted(object? sender, DispatcherHookEventArgs e) => _running = null;

    private static readonly FieldInfo? s_method = typeof(DispatcherOperation).GetField("_method", BindingFlags.Instance | BindingFlags.NonPublic);

    /// <summary>
    /// 走っている処理そのもののメソッド名。中身を辿る <see cref="UiJankProfiler.DescribeOperation"/> は、相手の画面を購読しているだけの
    /// 処理の名前まで拾うので、本体が .NET の包み（await の続き・タイマー）で分からないときだけ使い、推測の印「~」を付ける。
    /// </summary>
    internal static string Describe(DispatcherOperation operation)
    {
        if (s_method?.GetValue(operation) is not Delegate { Method: var method })
            return "~" + UiJankProfiler.DescribeOperation(operation);
        var name = $"{method.DeclaringType?.FullName}.{method.Name}";
        return name.StartsWith("System.", StringComparison.Ordinal)
            ? $"{name} ~{UiJankProfiler.DescribeOperation(operation)}"
            : name;
    }

    private void Watch()
    {
        while (!_stopped && !_dispatcher.HasShutdownStarted)
        {
            var gc = GC.CollectionCount(2);
            var began = Environment.TickCount64;
            var clock = Stopwatch.StartNew();
            var answered = new ManualResetEventSlim();   // 遅れて届く Set と競わせないよう、破棄はしない
            _dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(answered.Set));
            if (!answered.Wait(StallMs))
            {
                // この待ち自体が延びていたら、Loomo でなく PC 全体（スリープ・過負荷）が止まっていた。
                var overshoot = clock.ElapsedMilliseconds - StallMs;
                var work = _running is { } operation ? Describe(operation) : "";
                var posted = _messages.LastPosted;   // 止まっている間に読む（解けたあとでは次のメッセージに替わる）
                var sent = _messages.LastSent;
                (string Name, long At)? note;
                lock (s_noteGate) note = s_note;
                while (!answered.Wait(1000))
                {
                    if (_stopped || _dispatcher.HasShutdownStarted) return;
                }
                var ago = note is { } n ? began - n.At : long.MaxValue;
                _log.UiStall(clock.ElapsedMilliseconds, work, ago <= NoteNearMs ? note!.Value.Name : "",
                    ago <= NoteNearMs ? ago : 0, overshoot, GC.CollectionCount(2) - gc,
                    posted.Message, posted.AgoMs, sent.Message, sent.AgoMs);
            }
            Thread.Sleep(IntervalMs);
        }
    }
}
