using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.Core.Diff;

namespace sk0ya.Loomo.Tests;

/// <summary>章（§15.4.4）の場所の読み取り・割り当て・切り出し。</summary>
public class DiffChapterRowsTests
{
    private static List<DiffRowVm> Rows(params string[] lines)
        => lines.Select(l => new DiffRowVm(SideBySideDiff.ClassifyPatchLine(l).ToString(), l) { Prefixed = true }).ToList();

    [Theory]
    [InlineData("src/a.cs", "src/a.cs", 0, 0)]
    [InlineData("src/a.cs:12", "src/a.cs", 12, 12)]
    [InlineData(@"C:\repo\a.cs:12-40", @"C:\repo\a.cs", 12, 40)]
    [InlineData(@"C:\repo\a.cs", @"C:\repo\a.cs", 0, 0)]
    public void 場所を読む(string text, string path, int start, int end)
        => Assert.Equal(new DiffChapterPlace(path, start, end), DiffChapterPlace.Parse(text));

    [Theory]
    [InlineData("")]
    [InlineData("a.cs:0")]
    [InlineData("a.cs:9-3")]
    public void 読めない場所は断る(string text) => Assert.Null(DiffChapterPlace.Parse(text));

    [Fact]
    public void 一続きの追加を行で分け_ほかの章の行は見せない()
    {
        var rows = Rows("@@ -10,2 +10,6 @@ class C", " a", "+b", "+c", "+d", "+e", " f");
        var changed = DiffChapterRows.ChangedRows(rows);
        Assert.Equal([11, 12, 13, 14], changed.Select(c => c.NewLine));

        var assigned = DiffChapterRows.Assign(changed, [new("x", 11, 12), new("x", 13, 13)]);
        Assert.Equal([[0], [0], [1], []], assigned);

        var second = DiffChapterRows.Cut(rows, new HashSet<int> { 4 });
        Assert.Equal(["@@ -11,0 +13,1 @@ class C", "+d"], second.Select(s => s.Row.Text));
        var first = DiffChapterRows.Cut(rows, new HashSet<int> { 2, 3 });
        Assert.Equal(["@@ -10,1 +10,3 @@ class C", " a", "+b", "+c"], first.Select(s => s.Row.Text));
    }

    [Fact]
    public void 消えた行は置き換えた行と同じ章に入り_丸ごと消えたファイルは行を問わない()
    {
        var replaced = DiffChapterRows.ChangedRows(Rows("@@ -5,1 +5,1 @@", "-old", "+new"));
        Assert.All(DiffChapterRows.Assign(replaced, [new("x", 5, 5)]), hit => Assert.Equal([0], hit));
        // 5 行目の後ろだけが消えた
        var removed = DiffChapterRows.ChangedRows(Rows("@@ -4,3 +4,2 @@", " a", " b", "-gone"));
        Assert.Equal([0], Assert.Single(DiffChapterRows.Assign(removed, [new("x", 4, 5)])));
        var deleted = DiffChapterRows.ChangedRows(Rows("@@ -1,2 +0,0 @@", "-a", "-b"));
        Assert.All(DiffChapterRows.Assign(deleted, [new("x", 1, 1)]), hit => Assert.Equal([0], hit));
    }

    [Fact]
    public void あとから足された行は説明の無い変更になり_残った行は章に付いていく()
    {
        var carried = DiffChapterRows.Carry(["+a", "+b"], [[0], [1]], ["+new", "+a", "+b"]);
        Assert.Equal([[], [0], [1]], carried);
        Assert.Equal([[]], DiffChapterRows.Carry([], [], ["+x"]));
    }
}
