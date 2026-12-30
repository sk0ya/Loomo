using System.IO;
using System.Text.Json;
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

    private sealed class Target
    {
        public event Action? Changed;
        public void Run() => Changed?.Invoke();
    }

    private static void BlockForTest() => Thread.Sleep(900);
}
