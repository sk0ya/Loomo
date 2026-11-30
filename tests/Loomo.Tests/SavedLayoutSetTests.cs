using sk0ya.Loomo.App.Layout;
using sk0ya.Loomo.App.Services;

namespace sk0ya.Loomo.Tests;

public class SavedLayoutSetTests
{
    private static PaneNodeSnapshot Leaf(PaneKind kind) => new() { Kind = kind };

    [Fact]
    public void 保存が無ければ既定の配置を置き_未保存の名前を出す()
    {
        var set = new SavedLayoutSet();
        set.Load([], scratch: null, activeIndex: -1, dirty: false);
        Assert.NotEmpty(set.Layouts);
        Assert.Equal(SavedLayoutSet.UnsavedLabel, set.CurrentLabel());
    }

    [Fact]
    public void 名前を付けて保存すると選ばれ_手で変えると未保存に戻る()
    {
        var set = new SavedLayoutSet();
        set.Load([], null, -1, false);
        set.Save("作業", Leaf(PaneKind.Editor));
        Assert.Equal("作業", set.CurrentLabel());
        Assert.True(set.MarkDirty());
        Assert.False(set.MarkDirty());   // 二度目は変わらない（見出しを描き直さない）
        Assert.Equal(SavedLayoutSet.UnsavedLabel, set.CurrentLabel());
    }

    [Fact]
    public void 選ぶとその配置を返し_未保存の印を外す()
    {
        var set = new SavedLayoutSet();
        set.Load([], null, -1, true);
        set.Save("A", Leaf(PaneKind.Terminal));
        var index = set.ActiveIndex;
        set.MarkDirty();
        var tree = set.Select(index);
        Assert.Equal(PaneKind.Terminal, tree?.Kind);
        Assert.False(set.IsDirty);
    }

    [Fact]
    public void 消すと選んでいた番号を詰める()
    {
        var set = new SavedLayoutSet();
        set.Load([], null, -1, false);
        var before = set.Layouts.Count;
        set.Save("消す", Leaf(PaneKind.Editor));
        Assert.True(set.Delete(set.ActiveIndex));
        Assert.Equal(before, set.Layouts.Count);
        Assert.DoesNotContain(set.Layouts, l => l.Name == "消す");
    }
}
