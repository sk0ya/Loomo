using sk0ya.Loomo.Core.Diff;

namespace sk0ya.Loomo.Tests;

/// <summary>改行コードだけの変更の読み取り（§24.137）。</summary>
public class PatchLineEndingsTests
{
    private const string Head = "diff --git a/a.txt b/a.txt\n--- a/a.txt\n+++ b/a.txt\n@@ -1,2 +1,2 @@\n";

    [Fact]
    public void 改行コードだけの変更を向きつきで言う()
    {
        Assert.Equal(new PatchLineEndings(2, 0, false), PatchLineEndings.Read(Head + "-a\n-b\n+a\r\n+b\r\n"));
        Assert.Equal("CRLF → LF", PatchLineEndings.Read(Head + "-a\r\n+a\n").Direction);
    }

    [Fact]
    public void ほかの変更が混じれば分ける()
    {
        Assert.Equal(new PatchLineEndings(1, 0, true), PatchLineEndings.Read(Head + "-a\n-b\n+a\r\n+c\r\n"));
        Assert.Equal(new PatchLineEndings(0, 0, true), PatchLineEndings.Read(Head + " x\r\n-a\r\n+b\r\n"));
        Assert.False(PatchLineEndings.Read(Head + "+a\r\n").Any);
        Assert.Equal(default, PatchLineEndings.Read(""));
    }
}
