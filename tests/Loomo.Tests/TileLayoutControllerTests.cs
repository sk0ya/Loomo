using sk0ya.Loomo.App.Layout;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.Core.Models;
using sk0ya.Loomo.Core.Settings;

namespace sk0ya.Loomo.Tests;

/// <summary>タイル（分割表示）の手順（<see cref="TileLayoutController"/>）：木を変えてから組み直し・焦点・保存の順で画面へ頼む。</summary>
public class TileLayoutControllerTests
{
    private sealed class FakeView : ITileRoomView
    {
        public List<string> Calls { get; } = [];
        public PaneKind? FocusedPane { get; set; }
        public PaneKind? TopLeft { get; set; }
        public bool IsDockActive { get; set; }
        public void BeginLayoutChange() => Calls.Add("begin");
        public void CaptureSizes() => Calls.Add("capture");
        public void RebuildTiles() => Calls.Add("tiles");
        public void Save() => Calls.Add("save");
        public void Focus(PaneKind kind) { FocusedPane = kind; Calls.Add($"focus:{kind}"); }
        public void ForgetFocus() { FocusedPane = null; Calls.Add("forget"); }
        public void ClearZoom() => Calls.Add("unzoom");
        public void RefreshEditorSupport() => Calls.Add("support");
        public void LayoutBecameUnsaved() => Calls.Add("unsaved");
        public PaneKind? TopLeftPane() => TopLeft;
    }

    private static PaneSplit Columns(params PaneNode[] children)
    {
        var split = new PaneSplit { Orientation = SplitKind.Columns };
        split.Children.AddRange(children);
        return split;
    }

    private static (PaneLayoutCoordinator Layout, HashSet<PaneKind> Enabled, FakeView View, TileLayoutController Sut) Create(
        LoomoSettings? settings = null)
    {
        var layout = new PaneLayoutCoordinator { Root = Columns(new PaneLeaf { Kind = PaneKind.Editor }, new PaneLeaf { Kind = PaneKind.Terminal }) };
        var saved = new SavedLayoutSet();
        saved.Load([], null, -1, dirty: false);
        var enabled = new HashSet<PaneKind>();
        var view = new FakeView { TopLeft = PaneKind.Editor };
        return (layout, enabled, view, new TileLayoutController(layout, saved, () => enabled, settings ?? new LoomoSettings(), view));
    }

    [Fact]
    public void 出すと有効にし_未保存の印を出して組み直し保存する()
    {
        var (layout, enabled, view, sut) = Create();
        sut.SetVisible(PaneKind.Git, true);
        Assert.True(sut.IsVisible(PaneKind.Git));
        Assert.Contains(PaneKind.Git, enabled);
        Assert.Equal(["capture", "unzoom", "unsaved", "tiles", "save"], view.Calls);
        Assert.NotNull(layout.Find(PaneKind.Git));
    }

    [Fact]
    public void 最後の1枚はしまわない()
    {
        var (_, _, view, sut) = Create();
        sut.SetVisible(PaneKind.Terminal, false);
        view.Calls.Clear();
        sut.SetVisible(PaneKind.Editor, false);
        Assert.True(sut.IsVisible(PaneKind.Editor));
        Assert.Empty(view.Calls);
    }

    [Fact]
    public void 焦点のあるペインをしまうと現在地を捨てる()
    {
        var (_, _, view, sut) = Create();
        view.FocusedPane = PaneKind.Terminal;
        sut.SetVisible(PaneKind.Terminal, false);
        Assert.Null(view.FocusedPane);
        Assert.Contains("forget", view.Calls);
    }

    [Fact]
    public void 未保存の印は一度だけ出す()
    {
        var (_, _, view, sut) = Create();
        sut.MarkDirty();
        sut.MarkDirty();
        Assert.Single(view.Calls, c => c == "unsaved");
    }

    [Fact]
    public void ドックの最中は配置全体の変換をしない()
    {
        var (_, _, view, sut) = Create();
        view.IsDockActive = true;
        Assert.False(sut.Transform(PaneLayoutTransforms.FlipLeftRight));
        Assert.Empty(view.Calls);
    }

    [Fact]
    public void 置くとそのペインに焦点を当て_有効にする()
    {
        var (_, enabled, view, sut) = Create();
        sut.Place(PaneKind.Browser, PaneKind.Terminal, center: false, DropZone.Right);
        Assert.True(sut.IsVisible(PaneKind.Browser));
        Assert.Contains(PaneKind.Browser, enabled);
        Assert.Equal(PaneKind.Browser, view.FocusedPane);
        Assert.Equal("begin", view.Calls[0]);
    }

    [Fact]
    public void メインに出す設定では左上のペインと入れ替えて出す()
    {
        var (_, _, view, sut) = Create(new LoomoSettings { PaneOpenBehavior = PaneOpenBehavior.Main });
        sut.PlaceByBehavior(PaneKind.Browser);
        Assert.True(sut.IsVisible(PaneKind.Browser));
        Assert.Contains("focus:Browser", view.Calls);
    }
}
