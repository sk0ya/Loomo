using System.IO;
using System.Text;
using sk0ya.Loomo.Services.Terminal;

namespace sk0ya.Loomo.Tests;

/// <summary>再現しない端末の不具合の手がかり（§34.14）：怪しい所の前後だけを、中身を残さずに書く。</summary>
public sealed class TerminalTraceTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"loomo-trace-{Guid.NewGuid():N}.jsonl");
    private readonly DateTime _now = new(2026, 12, 27, 0, 0, 0, DateTimeKind.Utc);

    public void Dispose()
    {
        File.Delete(_path);
        File.Delete(_path + ".old");
    }

    [Theory]
    [InlineData("hello", "text")]
    [InlineData("あ", "wide")]
    [InlineData("\r", "control")]
    [InlineData("\u001b", "esc")]
    [InlineData("\u001bv", "alt-v")]
    [InlineData("\u001b[118;3u", "alt-v")]
    [InlineData("\u001bb", "alt-key")]
    [InlineData("\u001b[A", "key")]
    [InlineData("\u001bOP", "key")]
    [InlineData("\u001b[<35;12;20M", "mouse")]
    [InlineData("\u001b[M !!", "mouse-old")]
    [InlineData("\u001b[I", "focus")]
    [InlineData("\u001b[?1;2c", "reply")]
    [InlineData("\u001b]11;rgb:0/0/0\u0007", "reply")]
    [InlineData("\u001b[<35;12", "broken")]
    [InlineData("[<35;12;20M", "tail-without-esc")]
    [InlineData("[I", "tail-without-esc")]
    [InlineData("a;b", "text")]
    [InlineData("12", "text")]
    public void 送ったひとかたまりを種類へ分ける(string input, string kind)
    {
        var bytes = Encoding.UTF8.GetBytes(input);
        var inPaste = false;
        Assert.Equal([(kind, bytes.Length)], TerminalInputTrace.Classify(bytes, ref inPaste));
    }

    [Fact]
    public void 貼り付けの中身は_制御列に見えても_またいでも貼り付けのまま()
    {
        var inPaste = false;
        Assert.Equal([("paste-begin", 6), ("paste", 3)], TerminalInputTrace.Classify("\u001b[200~\u001b[A"u8, ref inPaste));
        Assert.Equal([("paste", 2), ("paste-end", 6)], TerminalInputTrace.Classify("ab\u001b[201~"u8, ref inPaste));
        Assert.False(inPaste);
    }

    [Fact]
    public void 普段の打鍵は書かず_Alt_V_の前後だけを中身なしで書く()
    {
        var log = new TerminalTraceLog(_path);
        var trace = new TerminalInputTrace(Guid.NewGuid(), log);

        trace.Feed("himitsu"u8, _now);
        log.Flush();
        Assert.False(File.Exists(_path));

        trace.Feed("\u001bv"u8, _now);
        trace.Feed("\u001b[<35;1;1M"u8, _now.AddSeconds(1));
        trace.Feed("ato"u8, _now.AddSeconds(5));
        log.Flush();

        var text = File.ReadAllText(_path);
        Assert.Equal(["text", "alt-v", "mouse"], File.ReadAllLines(_path).Select(Kind));
        Assert.DoesNotContain("himitsu", text);
    }

    [Fact]
    public void マウス報告の直後の全角文字は残し_続けては残さない()
    {
        var log = new TerminalTraceLog(_path);
        var trace = new TerminalInputTrace(Guid.NewGuid(), log);

        trace.Feed("漢"u8, _now);                                   // マウスと関係ない日本語入力
        trace.Feed("\u001b[<35;1;1M"u8, _now.AddSeconds(3));
        trace.Feed("漢"u8, _now.AddSeconds(3.1));
        trace.Feed("\u001b[<35;1;1M"u8, _now.AddSeconds(7));
        trace.Feed("漢"u8, _now.AddSeconds(7.1));
        log.Flush();

        Assert.Equal(["wide", "mouse", "wide"], File.ReadAllLines(_path).Select(Kind));
    }

    [Fact]
    public void タブの記録は名前の長さだけを残し_大きくなったら一世代だけ回す()
    {
        File.WriteAllText(_path, new string('x', (int)TerminalTraceLog.MaxBytes + 1));
        var log = new TerminalTraceLog(_path);
        log.Tab(Guid.NewGuid(), "tab-add", "サーバー", "サーバー · pwsh");
        log.Flush();

        var line = Assert.Single(File.ReadAllLines(_path));
        Assert.Contains("\"name\":4", line);
        Assert.DoesNotContain("pwsh", line);
        Assert.True(File.Exists(_path + ".old"));
    }

    private static string Kind(string line)
        => System.Text.Json.JsonDocument.Parse(line).RootElement.GetProperty("kind").GetString()!;
}
