using sk0ya.Loomo.Services;

namespace sk0ya.Loomo.Tests;

/// <summary>競合の片側の行の出どころ（§24.125）の純粋な部分。</summary>
public class GitConflictSideOriginsTests
{
    [Theory]
    [InlineData(GitStoppedOperation.Merge, GitConflictSide.Ours, "HEAD")]
    [InlineData(GitStoppedOperation.Merge, GitConflictSide.Theirs, "MERGE_HEAD")]
    [InlineData(GitStoppedOperation.Rebase, GitConflictSide.Theirs, "REBASE_HEAD")]
    [InlineData(GitStoppedOperation.CherryPick, GitConflictSide.Theirs, "CHERRY_PICK_HEAD")]
    [InlineData(GitStoppedOperation.Revert, GitConflictSide.Theirs, "REVERT_HEAD^")]
    [InlineData(GitStoppedOperation.None, GitConflictSide.Theirs, null)]
    [InlineData(GitStoppedOperation.SquashMerge, GitConflictSide.Theirs, null)]
    public void RevisionFor_PicksTheSidesVersion(GitStoppedOperation operation, GitConflictSide side, string? expected)
        => Assert.Equal(expected, GitConflictSideOrigins.RevisionFor(operation, side));

    [Fact]
    public void Locate_FindsTheBlockByContent_IgnoringCrAndEdgeBlanks()
    {
        var file = "a\r\nb\r\n  c  \r\nd\r\n";
        var found = GitConflictSideOrigins.Locate(file, new[] { "", "b", "c", "" });
        Assert.Equal((2, 2), found);
    }

    [Fact]
    public void Locate_PrefersTheOccurrenceNearestTheHint()
    {
        var file = "x\ny\nz\nx\ny\n";
        Assert.Equal((4, 2), GitConflictSideOrigins.Locate(file, new[] { "x", "y" }, nearLine: 5));
        Assert.Equal((1, 2), GitConflictSideOrigins.Locate(file, new[] { "x", "y" }, nearLine: 1));
    }

    [Fact]
    public void Locate_ReturnsNull_WhenAbsentOrOnlyBlank()
    {
        Assert.Null(GitConflictSideOrigins.Locate("a\nb\n", new[] { "q" }));
        Assert.Null(GitConflictSideOrigins.Locate("a\n\nb\n", new[] { "", " " }));
    }

    [Fact]
    public void CountByCommit_CountsLinesPerCommit_MostFirst()
    {
        var a = new string('a', 40);
        var b = new string('b', 40);
        var porcelain = string.Join('\n',
            $"{a} 1 1 1", "author X", "summary 最初のコミット", "filename f.txt", "\tline1",
            $"{b} 2 2 2", "author Y", "summary 直した", "filename f.txt", "\tline2",
            $"{b} 3 3", "\tline3",
            "");
        var authors = GitConflictSideOrigins.CountByCommit(porcelain);
        Assert.Equal(2, authors.Count);
        Assert.Equal(new GitConflictLineAuthor(b, "直した", 2), authors[0]);
        Assert.Equal(new GitConflictLineAuthor(a, "最初のコミット", 1), authors[1]);
    }
}
