using sk0ya.Loomo.Services;
using Xunit;

namespace sk0ya.Loomo.Tests;

public class GitLineOriginTests
{
    [Fact]
    public void ParsePorcelain_ReadsHashLineAndFileNameAtThatCommit()
    {
        // 名前を変える前のコミット：filename は当時の名前（a.txt）。previous 行の名前と取り違えない。
        var origin = GitLineOrigin.ParsePorcelain(
            "1007ab2b5f8fc2cfd895b6308345a42466c601c4 2 5 1\n"
            + "author someone\nsummary B を変える\n"
            + "previous e8d547f0020062737dd264280a3f68121ccb7604 old.txt\n"
            + "filename a.txt\n"
            + "\tline B (変えた)\n");

        Assert.NotNull(origin);
        Assert.Equal("1007ab2b5f8fc2cfd895b6308345a42466c601c4", origin!.Hash);
        Assert.Equal(2, origin.Line);
        Assert.Equal("a.txt", origin.Path);
    }

    [Fact]
    public void ParsePorcelain_ReadsCrLfAndSha256()
    {
        var hash = new string('a', 64);
        var origin = GitLineOrigin.ParsePorcelain($"{hash} 7 7 1\r\nfilename dir/b.txt\r\n\tx\r\n");

        Assert.Equal(hash, origin?.Hash);
        Assert.Equal("dir/b.txt", origin?.Path);
    }

    [Theory]
    [InlineData("")]
    [InlineData("fatal: no such path")]
    [InlineData("1007ab2b5f8fc2cfd895b6308345a42466c601c4 2 2 1\n\tline without header\n")]
    public void ParsePorcelain_ReturnsNull_WhenNotBlameOutput(string output)
        => Assert.Null(GitLineOrigin.ParsePorcelain(output));
}
