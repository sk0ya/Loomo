using sk0ya.Loomo.App.Services;

namespace sk0ya.Loomo.Tests;

/// <summary>クリップボードの読み取りが UI スレッドを塞がず、ほかのアプリが開いている間は待って読み直すこと。</summary>
public sealed class ClipboardTextCaptureTests
{
    [Fact]
    public void 読めるまで試し直し_呼んだスレッドでは読まず_渡すのは呼んだスレッド() => TestDispatcher.Run(async () =>
    {
        var caller = Environment.CurrentManagedThreadId;
        var readers = new List<int>();
        var got = new List<(string Text, int Thread)>();
        var capture = new ClipboardTextCapture(() =>
        {
            readers.Add(Environment.CurrentManagedThreadId);
            return readers.Count < 3 ? new(true, null) : new(false, "a");
        }, text => got.Add((text, Environment.CurrentManagedThreadId)), TimeSpan.FromMilliseconds(1));

        await capture.CaptureAsync();

        Assert.Equal(3, readers.Count);
        Assert.DoesNotContain(caller, readers);
        Assert.Equal([("a", caller)], got);
    });

    [Fact]
    public void 読めないままなら諦め_次の変化ではまた読む() => TestDispatcher.Run(async () =>
    {
        var busy = true;
        var got = new List<string>();
        var capture = new ClipboardTextCapture(() => new(busy, busy ? null : "b"), got.Add, TimeSpan.FromMilliseconds(1));

        await capture.CaptureAsync();
        Assert.Empty(got);
        busy = false;
        await capture.CaptureAsync();

        Assert.Equal(["b"], got);
    });

    [Fact]
    public void 読んでいる間にまた変わったら_読み終えてから読み直す() => TestDispatcher.Run(async () =>
    {
        using var entered = new SemaphoreSlim(0);
        using var release = new SemaphoreSlim(0);
        var count = 0;
        var got = new List<string>();
        var capture = new ClipboardTextCapture(() =>
        {
            var n = Interlocked.Increment(ref count);
            if (n == 1) { entered.Release(); release.Wait(); }
            return new(false, n.ToString());
        }, got.Add);

        var first = capture.CaptureAsync();
        await entered.WaitAsync();
        await capture.CaptureAsync();   // 重ねては読まない
        release.Release();
        await first;

        Assert.Equal(["1", "2"], got);
    });
}
