using sk0ya.Loomo.App.Layout;
using sk0ya.Loomo.App.Services;

namespace sk0ya.Loomo.Tests;

/// <summary>ドックの手順（<see cref="DockModeController"/>）：状態を変えてから組み直し・焦点・保存の順で画面へ頼む。</summary>
public class DockModeControllerTests
{
    private sealed class FakeView : IDockRoomView
    {
        public List<string> Calls { get; } = [];
        public PaneKind? FocusedPane { get; set; }
        public void BeginLayoutChange() => Calls.Add("begin");
        public void Save() => Calls.Add("save");
        public void Focus(PaneKind kind) { FocusedPane = kind; Calls.Add($"focus:{kind}"); }
        public void ForgetFocus() { FocusedPane = null; Calls.Add("forget"); }
        public void RebuildDock() => Calls.Add("dock");
        public void RebuildTiles() => Calls.Add("tiles");
        public void ShowDockBar(bool shown) => Calls.Add($"bar:{shown}");
        public void ClearDockHosts() => Calls.Add("clear");
        public void CollapseWings() => Calls.Add("wings");
        public void ClearZoom() => Calls.Add("unzoom");
        public void UpdateModeButtons() => Calls.Add("mode");
        public void MarkSeen(PaneKind kind) => Calls.Add($"seen:{kind}");
        public void RefreshEditorSupport() => Calls.Add("support");
        public bool IsApplicable(PaneKind kind) => true;
    }

    private static (DockLayoutCoordinator Dock, FakeView View, DockModeController Sut) Entered()
    {
        var dock = new DockLayoutCoordinator();
        var view = new FakeView();
        var sut = new DockModeController(dock, view);
        sut.Enter();
        view.Calls.Clear();
        return (dock, view, sut);
    }

    [Fact]
    public void ドックにすると帯を出してタイルとドックを組み_中央へ焦点を当てて保存する()
    {
        var dock = new DockLayoutCoordinator();
        var view = new FakeView();
        new DockModeController(dock, view).Enter();
        Assert.True(dock.Active);
        Assert.Equal(["unzoom", "wings", "bar:True", "mode", "tiles", "dock"], view.Calls.Take(6));
        Assert.Equal(dock.CenterPane, view.FocusedPane);
        Assert.Equal("save", view.Calls[^1]);
    }

    [Fact]
    public void 同じ領域の中で並べ替えると面の開閉と焦点は変えずに保存する()
    {
        var (dock, view, sut) = Entered();
        var open = dock.OpenPanes().ToList();

        sut.PlaceBefore(PaneKind.Browser, DockRegion.Center, PaneKind.Editor);

        Assert.Equal([PaneKind.Browser, PaneKind.Editor, PaneKind.Terminal], dock.PanesIn(DockRegion.Center));
        Assert.Equal(open, dock.OpenPanes());
        Assert.Equal(["dock", "save"], view.Calls);

        view.Calls.Clear();
        sut.PlaceBefore(PaneKind.Browser, DockRegion.Center, PaneKind.Editor);   // もうその位置に居る
        Assert.Empty(view.Calls);
    }

    [Fact]
    public void 別の領域へは落とした位置に入る()
    {
        var (dock, _, sut) = Entered();

        sut.PlaceBefore(PaneKind.Editor, DockRegion.Right, PaneKind.Viewer);

        Assert.Equal([PaneKind.EditorSupport, PaneKind.Editor, PaneKind.Viewer, PaneKind.Grabble], dock.PanesIn(DockRegion.Right));
        Assert.True(dock.IsOpen(PaneKind.Editor));
    }

    [Fact]
    public void 二度目のドックにするは何もしない()
    {
        var (_, view, sut) = Entered();
        sut.Enter();
        Assert.Empty(view.Calls);
    }

    [Fact]
    public void 焦点のある面を畳むと見えている別の面へ焦点を渡す()
    {
        var (dock, view, sut) = Entered();
        var center = dock.CenterPane!.Value;
        view.FocusedPane = center;
        Assert.True(sut.TryClose(center));
        Assert.False(dock.IsOpen(center));
        Assert.NotEqual(center, view.FocusedPane);
        Assert.Equal("begin", view.Calls[0]);
        Assert.Equal("save", view.Calls[^1]);
    }

    [Fact]
    public void 帯のアイコンは出ていれば畳み_畳んであれば出して焦点を当てる()
    {
        var (dock, view, sut) = Entered();
        var center = dock.CenterPane!.Value;
        sut.Toggle(center);
        Assert.False(dock.IsOpen(center));
        sut.Toggle(center);
        Assert.True(dock.IsOpen(center));
        Assert.Equal(center, view.FocusedPane);
        Assert.Contains($"seen:{center}", view.Calls);
    }

    [Fact]
    public void 置き場所を変えるとその領域で開いて焦点を当てる()
    {
        var (dock, view, sut) = Entered();
        sut.Place(PaneKind.Terminal, DockRegion.Right);
        Assert.Equal(DockRegion.Right, dock.RegionOf(PaneKind.Terminal));
        Assert.Equal(PaneKind.Terminal, view.FocusedPane);
        Assert.Equal("begin", view.Calls[0]);
    }

    [Fact]
    public void 分割に戻すと器を空けてタイルを組み直す()
    {
        var (dock, view, sut) = Entered();
        sut.Exit();
        Assert.False(dock.Active);
        Assert.Equal(["clear", "mode", "tiles", "save"], view.Calls);
    }
}
