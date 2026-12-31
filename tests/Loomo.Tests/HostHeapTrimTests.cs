using sk0ya.Loomo.Pty.Host;

namespace sk0ya.Loomo.Tests;

/// <summary>常駐ホストのヒープの片付け（§34.17）が、いつ走っていつ走らないか。</summary>
public sealed class HostHeapTrimTests
{
    private static readonly DateTime Start = new(2026, 12, 31, 0, 0, 0, DateTimeKind.Utc);
    private int _collected;
    private long _allocated;
    private int _second;

    private HostHeapTrim Create() => new(() => _collected++);

    /// <summary>2 秒ごとの見回りを <paramref name="ticks"/> 回。1 回ごとに <paramref name="bytesPerTick"/> 確保したことにする。</summary>
    private void Run(HostHeapTrim trim, int ticks, long bytesPerTick)
    {
        for (int i = 0; i < ticks; i++)
        {
            _allocated += bytesPerTick;
            trim.Tick(Start.AddSeconds(_second), _allocated);
            _second += 2;
        }
    }

    [Fact]
    public void 出力が止まってから一度だけ片付ける()
    {
        var trim = Create();
        Run(trim, 5, 10 * 1024 * 1024);
        Assert.Equal(0, _collected);
        Run(trim, 100, 0);
        Assert.Equal(1, _collected);
    }

    [Fact]
    public void 少ししか確保していなければ片付けない()
    {
        var trim = Create();
        Run(trim, 1000, 1024);
        Assert.Equal(0, _collected);
    }

    [Fact]
    public void 出力が途切れなくても一分に一回は片付ける()
    {
        var trim = Create();
        Run(trim, 90, 1024 * 1024);   // 180 秒
        Assert.InRange(_collected, 2, 3);
    }
}
