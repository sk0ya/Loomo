using System.Windows.Threading;
using sk0ya.Loomo.App.Services;

namespace sk0ya.Loomo.Tests;

public class IdleMemoryTrimTests
{
    [Fact]
    public void 続けて頼まれても片付けは一度だけ() => RunSta(() =>
    {
        var count = 0;
        var trim = new IdleMemoryTrim(TimeSpan.FromMilliseconds(30), () => false, () => count++);

        trim.Request();
        trim.Request();
        PumpUntil(() => count > 0);
        Pump(TimeSpan.FromMilliseconds(150));

        Assert.Equal(1, count);
    });

    [Fact]
    public void 使っているあいだは待ち_終わってから片付ける() => RunSta(() =>
    {
        var (count, asked, busy) = (0, 0, true);
        var trim = new IdleMemoryTrim(TimeSpan.FromMilliseconds(20), () => { asked++; return busy; }, () => count++);

        trim.Request();
        PumpUntil(() => asked >= 2);
        Assert.Equal(0, count);

        busy = false;
        PumpUntil(() => count > 0);
        Assert.Equal(1, count);
    });

    private static void Pump(TimeSpan time)
    {
        var until = DateTime.UtcNow + time;
        PumpUntil(() => DateTime.UtcNow >= until);
    }

    private static void PumpUntil(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(20);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException("条件が満たされないまま時間切れ");
            var frame = new DispatcherFrame();
            _ = Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() => frame.Continue = false));
            Dispatcher.PushFrame(frame);
            Thread.Sleep(5);
        }
    }

    private static void RunSta(Action action)
    {
        Exception? exception = null;
        var thread = new Thread(() =>
        {
            try { action(); }
            catch (Exception ex) { exception = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (exception is not null)
            throw new Xunit.Sdk.XunitException(exception.ToString());
    }
}
