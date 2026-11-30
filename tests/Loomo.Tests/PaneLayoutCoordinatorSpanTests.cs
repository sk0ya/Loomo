using sk0ya.Loomo.App.Layout;
using sk0ya.Loomo.App.Services;

namespace sk0ya.Loomo.Tests;

/// <summary>横並びのモニタへ広げた最中の配置の変更は、広げる前の木（戻すときに載せる）にも当てる。</summary>
public class PaneLayoutCoordinatorSpanTests
{
    private static PaneLeaf Leaf(PaneKind kind, bool hidden = false) => new() { Kind = kind, Hidden = hidden };

    private static PaneSplit Columns(params PaneNode[] children)
    {
        var split = new PaneSplit { Orientation = SplitKind.Columns };
        split.Children.AddRange(children);
        return split;
    }

    private static PaneLayoutCoordinator Spanned() => new()
    {
        Root = Columns(Leaf(PaneKind.Editor), Leaf(PaneKind.Terminal)),
        SpanSavedRoot = Columns(Leaf(PaneKind.Editor), Leaf(PaneKind.Terminal)),
        IsSpanMaximized = true,
    };

    private static List<PaneKind?> Visible(PaneNode? root)
        => PaneLayoutTree.AllLeaves(root).Where(l => !l.Hidden).Select(l => (PaneKind?)l.Kind).ToList();

    [Fact]
    public void 最中にしまったペインは戻した木でもしまってある()
    {
        var layout = Spanned();
        layout.SetVisibleEverywhere(PaneKind.Terminal, false);
        Assert.Equal([PaneKind.Editor], Visible(layout.Root));
        Assert.Equal([PaneKind.Editor], Visible(layout.SpanSavedRoot));
    }

    [Fact]
    public void 最中に出したペインは戻した木にも足される()
    {
        var layout = Spanned();
        layout.SetVisibleEverywhere(PaneKind.Browser, true);
        Assert.Contains(PaneKind.Browser, Visible(layout.Root));
        Assert.Contains(PaneKind.Browser, Visible(layout.SpanSavedRoot));
    }

    [Fact]
    public void 最中に動かしたペインは戻した木でも同じ位置()
    {
        var layout = Spanned();
        layout.MoveEverywhere(PaneKind.Terminal, PaneKind.Editor, DropZone.Left);
        Assert.Equal([PaneKind.Terminal, PaneKind.Editor], Visible(layout.Root));
        Assert.Equal([PaneKind.Terminal, PaneKind.Editor], Visible(layout.SpanSavedRoot));
    }

    [Fact]
    public void 広げていないときは退避した木に触らない()
    {
        var saved = Columns(Leaf(PaneKind.Editor), Leaf(PaneKind.Terminal));
        var layout = new PaneLayoutCoordinator { Root = Columns(Leaf(PaneKind.Editor), Leaf(PaneKind.Terminal)), SpanSavedRoot = saved };
        layout.SetVisibleEverywhere(PaneKind.Terminal, false);
        Assert.Same(saved, layout.SpanSavedRoot);
        Assert.Equal([PaneKind.Editor, PaneKind.Terminal], Visible(saved));
    }

    [Fact]
    public void 退避した木に無いEditorSupportはEditorの右に隠して足す()
    {
        var layout = Spanned();
        layout.EnsureOnSavedBeside(PaneKind.EditorSupport, PaneKind.Editor);
        var kinds = PaneLayoutTree.AllLeaves(layout.SpanSavedRoot).Select(l => l.Kind).ToList();
        Assert.Equal([PaneKind.Editor, PaneKind.EditorSupport, PaneKind.Terminal], kinds);
        Assert.True(PaneLayoutTree.FindLeaf(layout.SpanSavedRoot, PaneKind.EditorSupport)!.Hidden);
    }
}
