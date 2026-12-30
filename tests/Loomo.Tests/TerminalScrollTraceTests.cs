using System.IO;
using System.Text.Json;
using sk0ya.Loomo.Services.Terminal;

namespace sk0ya.Loomo.Tests;

/// <summary>タブを前に出した直後のスクロールの遅れ（§34.14）：遅れた所だけを、どこで遅れたかと一緒に残す。</summary>
public sealed class TerminalScrollTraceTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"loomo-scroll-{Guid.NewGuid():N}.jsonl");
    private readonly TerminalTraceLog _log;
    private readonly TerminalScrollTrace _trace;
    private readonly byte[] _up = "\u001b[<64;10;5M"u8.ToArray();
    private readonly byte[] _down = "\u001b[<65;10;5M"u8.ToArray();

    public TerminalScrollTraceTests()
    {
        _log = new TerminalTraceLog(_path);
        _trace = new TerminalScrollTrace(Guid.NewGuid(), _log, done => done());
    }

    public void Dispose() => File.Delete(_path);

    [Fact]
    public void 速ければ書かない()
    {
        _trace.Shown(1000);
        _trace.WheelArrived(20, 1100);
        _trace.Sent(_up, 1100);
        Reply(1140, drawnAt: 1160);
        Assert.Empty(Lines());
    }

    [Fact]
    public void 返事が遅ければ_作業中の小さな描き直しは数えずに測る()
    {
        _trace.Shown(1000);
        _trace.Sent(_up, 1200);
        _trace.Output(130, 1300, () => 1300);
        _trace.Sent(_up, 2200);
        Reply(4200, drawnAt: 4220);

        var line = Assert.Single(Lines());
        Assert.Equal("scroll", line.GetProperty("kind").GetString());
        Assert.Equal((200, 3000, 2000, 2, 20), (Ms(line, "shown"), Ms(line, "reply"), Ms(line, "sinceLast"), Ms(line, "wheels"), Ms(line, "draw")));
    }

    [Fact]
    public void 描くのが遅ければ_draw_に出る()
    {
        _trace.Shown(1000);
        _trace.Sent(_up, 1100);
        Reply(1140, drawnAt: 3140);
        Assert.Equal(2000, Ms(Assert.Single(Lines()), "draw"));
    }

    [Fact]
    public void 受け取りが遅ければ_溜まった先頭だけを書く()
    {
        _trace.Shown(1000);
        _trace.WheelArrived(2500, 4000);
        _trace.WheelArrived(2300, 4001);
        var line = Assert.Single(Lines());
        Assert.Equal("scroll-late", line.GetProperty("kind").GetString());
        Assert.Equal((500, 2500), (Ms(line, "shown"), Ms(line, "late")));
    }

    [Fact]
    public void 端で動かない回転の後に逆へ回したら_そこから測る()
    {
        _trace.Shown(1000);
        _trace.Sent(_down, 1100);
        _trace.Sent(_up, 4000);
        Reply(4040, drawnAt: 4050);
        Assert.Empty(Lines());
    }

    [Fact]
    public void 返事が来ないままなら一度だけ書く()
    {
        _trace.Shown(1000);
        _trace.Sent(_up, 1100);
        _trace.Output(60, 11_200, () => 11_200);
        _trace.Output(60, 11_300, () => 11_300);
        Assert.Equal("scroll-no-reply", Assert.Single(Lines()).GetProperty("kind").GetString());
    }

    [Fact]
    public void 前に出してから時間が経ったスクロールとホイール以外の入力は見ない()
    {
        _trace.Shown(1000);
        _trace.Sent("\u001b[<35;10;5M"u8, 1100);
        Reply(5000, drawnAt: 5000);
        _trace.Sent(_up, 12_000);
        Reply(15_000, drawnAt: 15_000);
        _trace.WheelArrived(900, 20_000);
        Assert.Empty(Lines());
    }

    private void Reply(long at, long drawnAt) => _trace.Output(1650, at, () => drawnAt);

    private static long Ms(JsonElement line, string name) => line.GetProperty(name).GetInt64();

    private List<JsonElement> Lines()
    {
        _log.Flush();
        return File.Exists(_path) ? File.ReadAllLines(_path).Select(l => JsonDocument.Parse(l).RootElement).ToList() : [];
    }
}
