using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows.Interop;
using System.Windows.Threading;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.Services.Terminal;

namespace sk0ya.Loomo.Tests;

/// <summary>UI スレッドの停止の記録（§34.14）：止まった長さと、走っていた処理の名前・直前の節目が残る。</summary>
public sealed class UiStallTraceTests
{
    [Fact]
    public void 止まった長さと走っていた処理の名前を残す()
    {
        var path = Path.Combine(Path.GetTempPath(), $"loomo-stall-{Guid.NewGuid():N}.jsonl");
        try
        {
            var log = new TerminalTraceLog(path);
            var thread = new Thread(() =>
            {
                var dispatcher = Dispatcher.CurrentDispatcher;
                var trace = UiStallTrace.Start(dispatcher, log)!;
                UiStallTrace.Note("test-note");
                dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(BlockForTest));
                var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
                timer.Tick += (_, _) => { trace.Stop(); dispatcher.InvokeShutdown(); };
                timer.Start();
                Dispatcher.Run();
            }) { IsBackground = true };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            Assert.True(thread.Join(TimeSpan.FromSeconds(30)));

            // 記録は見張りのスレッドが、止まりが解けた後に書く。
            Assert.True(SpinWait.SpinUntil(() => { log.Flush(); return File.Exists(path); }, TimeSpan.FromSeconds(10)));
            var line = File.ReadAllLines(path).Select(l => JsonDocument.Parse(l).RootElement)
                .First(l => l.GetProperty("work").GetString()!.Contains(nameof(BlockForTest)));
            Assert.Equal("ui-stall", line.GetProperty("kind").GetString());
            Assert.InRange(line.GetProperty("ms").GetInt64(), 400, 20_000);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void 相手を購読しているだけの処理の名前は_走っている処理として出さない()
    {
        var target = new Target();
        target.Changed += BlockForTest;
        // ディスパッチャーは回さないので、処理は積まれたまま。
        var operation = Dispatcher.CurrentDispatcher.BeginInvoke(new Action(target.Run));

        var name = UiStallTrace.Describe(operation);

        operation.Abort();
        Assert.EndsWith("Target.Run", name);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void 名前の無い停止には_そのとき処理していた窓メッセージの番号を残す(bool sent)
    {
        const int message = 0x8000 + 77;   // WM_APP の範囲
        var path = Path.Combine(Path.GetTempPath(), $"loomo-stall-{Guid.NewGuid():N}.jsonl");
        try
        {
            var log = new TerminalTraceLog(path);
            var thread = new Thread(() =>
            {
                var dispatcher = Dispatcher.CurrentDispatcher;
                var trace = UiStallTrace.Start(dispatcher, log)!;
                using var window = new HwndSource(new HwndSourceParameters("stall") { ParentWindow = new IntPtr(-3), WindowStyle = 0 });   // メッセージ専用の窓
                window.AddHook((IntPtr _, int msg, IntPtr _, IntPtr _, ref bool handled) =>
                {
                    if (msg != message) return IntPtr.Zero;
                    handled = true;
                    // 処理の途中で WPF が自分の合図を列から取り除いても、番号は元のまま残る。
                    dispatcher.BeginInvoke(DispatcherPriority.Background, () => { trace.Stop(); dispatcher.InvokeShutdown(); });
                    BlockForTest();
                    return IntPtr.Zero;
                });
                var handle = window.Handle;
                new Thread(() =>
                {
                    Thread.Sleep(300);
                    if (sent) SendMessage(handle, message, IntPtr.Zero, IntPtr.Zero);
                    else PostMessage(handle, message, IntPtr.Zero, IntPtr.Zero);
                }) { IsBackground = true }.Start();
                Dispatcher.Run();
            }) { IsBackground = true };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            Assert.True(thread.Join(TimeSpan.FromSeconds(30)));

            // 重い並列実行では前後に別の停止も拾いうるので、狙った番号の行を探す。
            var key = sent ? "sent" : "msg";
            JsonElement? Line() => !File.Exists(path) ? null : File.ReadAllLines(path).Select(l => (JsonElement?)JsonDocument.Parse(l).RootElement)
                .FirstOrDefault(l => l!.Value.GetProperty(key).GetInt32() == message);
            Assert.True(SpinWait.SpinUntil(() => { log.Flush(); return Line() is not null; }, TimeSpan.FromSeconds(10)));
            var line = Line()!.Value;
            Assert.InRange(line.GetProperty(key + "Ago").GetInt64(), 150, 20_000);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);

    private sealed class Target
    {
        public event Action? Changed;
        public void Run() => Changed?.Invoke();
    }

    private static void BlockForTest() => Thread.Sleep(900);
}
