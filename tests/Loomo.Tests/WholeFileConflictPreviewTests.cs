using System.Linq;
using sk0ya.Loomo.App.Services;
using Xunit;

namespace sk0ya.Loomo.Tests;

/// <summary>マーカーの無い衝突で、選ぶ前に見せる差分（§24.124）。</summary>
public class WholeFileConflictPreviewTests
{
    private const string Base = "a\nb\nc\n";

    [Fact]
    public void OursDeleted_ShowsWhatTheirsChangedFromBase()
    {
        var preview = WholeFileConflictPreview.Build(Base, ours: null, theirs: "a\nB\nc\n");

        Assert.Equal("Ours はこのファイルを消し、Theirs は残して直しています。", preview.Summary);
        Assert.Equal("元の版 → Theirs で変わったところ", preview.DiffTitle);
        Assert.Contains(preview.Rows, r => r is { Kind: "Removed", Prefix: "-", Text: "b" });
        Assert.Contains(preview.Rows, r => r is { Kind: "Added", Prefix: "+", Text: "B" });
        Assert.Equal("", preview.Notice);
    }

    [Fact]
    public void TheirsDeleted_ShowsWhatOursChangedFromBase()
    {
        var preview = WholeFileConflictPreview.Build(Base, ours: "a\nb\nc\nd\n", theirs: null);

        Assert.Equal("Theirs はこのファイルを消し、Ours は残して直しています。", preview.Summary);
        Assert.Equal("元の版 → Ours で変わったところ", preview.DiffTitle);
        Assert.Equal(new[] { "d" }, preview.Rows.Where(r => r.Kind == "Added").Select(r => r.Text));
    }

    [Fact]
    public void SurvivingSideUnchanged_SaysSoInsteadOfEmptyList()
    {
        var preview = WholeFileConflictPreview.Build(Base, ours: null, theirs: Base);

        Assert.True(preview.HasDiff);
        Assert.Empty(preview.Rows);
        Assert.Equal("変わったところはありません。", preview.Notice);
    }

    [Fact]
    public void NoBase_CannotShowChangesFromBase()
    {
        var preview = WholeFileConflictPreview.Build(@base: null, ours: null, theirs: "x\n");

        Assert.False(preview.HasDiff);
        Assert.Contains("共通の元の版が無い", preview.Notice);
    }

    [Fact]
    public void BothPresent_ComparesOursWithTheirs()
    {
        var preview = WholeFileConflictPreview.Build(@base: null, ours: "x\n", theirs: "y\n");

        Assert.Equal("Ours と Theirs がそれぞれ別にこのファイルを作りました。", preview.Summary);
        Assert.Equal("Ours → Theirs の違い", preview.DiffTitle);
    }

    [Fact]
    public void BothDeleted_NoDiff()
    {
        var preview = WholeFileConflictPreview.Build(Base, ours: null, theirs: null);

        Assert.False(preview.HasDiff);
        Assert.Contains("消しています", preview.Summary);
    }

    [Fact]
    public void Binary_IsNotShownAsText()
    {
        var preview = WholeFileConflictPreview.Build("a\0b", ours: null, theirs: "a\0c");

        Assert.False(preview.HasDiff);
        Assert.Contains("バイナリ", preview.Notice);
    }

    [Fact]
    public void LongDiff_IsCappedWithNotice()
    {
        var big = string.Concat(Enumerable.Range(0, WholeFileConflictPreview.MaxRows + 10).Select(i => $"line{i}\n"));
        var preview = WholeFileConflictPreview.Build("", ours: null, theirs: big);

        Assert.Equal(WholeFileConflictPreview.MaxRows, preview.Rows.Count);
        Assert.Contains("先頭の", preview.Notice);
    }
}
