using System.Windows;
using sk0ya.Loomo.App.Layout;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.App.ViewModels;

namespace sk0ya.Loomo.Tests;

/// <summary>TABS の行に出す、タイル表示の組の印（§24.131）。</summary>
public sealed class TabTileMarkTests
{
    private static readonly Guid A = Guid.NewGuid(), B = Guid.NewGuid(), C = Guid.NewGuid(), Tile = Guid.NewGuid();

    private static ViewportNodeSnapshot Leaf(Guid tab, double weight = 1) => new() { TabId = tab, Weight = weight };
    private static ViewportNodeSnapshot Split(string orientation, params ViewportNodeSnapshot[] children) => new() { Orientation = orientation, Children = [.. children] };
    private static ViewportNodeSnapshot AsTile(ViewportNodeSnapshot node, bool shown = true, bool shared = false)
    {
        node.TileId = Tile;
        node.IsShownTile = shown;
        node.IsSharedTile = shared;
        return new ViewportNodeSnapshot { Tiles = [node] };
    }

    [Fact]
    public void 一つのペインの組は_中の並びがそのまま絵になる()
    {
        var room = new WorkspaceSnapshot { TerminalViewLayout = AsTile(Split("Columns", Leaf(A, 3), Split("Rows", Leaf(B), Leaf(C)))) };
        var marks = TabTileMark.From(room, _ => true);

        Assert.Equal([0, 1, 2], new[] { A, B, C }.Select(tab => marks[tab].Index));
        var cells = marks[A].Cells;
        Assert.True(cells[0].Width > cells[1].Width && cells[0].Height == TabTileMark.Size.Height);
        Assert.True(cells[1].X > cells[0].Right && cells[2].X == cells[1].X && cells[2].Y > cells[1].Bottom);
        Assert.All(marks.Values, mark => Assert.True(mark.IsShown));
    }

    [Fact]
    public void 映していない組と_しまってあるペインの組は_映していない印になる()
    {
        var room = new WorkspaceSnapshot { BrowserViewLayout = AsTile(Split("Columns", Leaf(A), Leaf(B)), shown: false) };
        Assert.False(TabTileMark.From(room, _ => true)[A].IsShown);
        room.BrowserViewLayout = AsTile(Split("Columns", Leaf(A), Leaf(B)));
        Assert.False(TabTileMark.From(room, _ => false)[A].IsShown);
    }

    [Fact]
    public void ただの分割には印を付けない()
        => Assert.Empty(TabTileMark.From(new WorkspaceSnapshot { EditorViewLayout = Split("Columns", Leaf(A), Leaf(B)) }, _ => true));

    [Fact]
    public void 極端に細い区画も絵の中では潰れない()
    {
        var room = new WorkspaceSnapshot { EditorViewLayout = AsTile(Split("Columns", Leaf(A, 1000), Leaf(B, 10))) };
        Assert.True(TabTileMark.From(room, _ => true)[B].Cells[1].Width >= 3);
    }

    [Theory]
    [InlineData(DisplayMode.Layout, false)]
    [InlineData(DisplayMode.Dock, true)]
    public void 種類を混ぜた組は_ペインの置き方で並ぶ(DisplayMode mode, bool sideBySide)
    {
        // 分割表示では上下（間に組に無いペインが挟まっている）、ドックでは中央と右。
        var tree = new PaneNodeSnapshot { Orientation = "Rows", Children = [new() { Kind = PaneKind.Browser }, new() { Kind = PaneKind.Git }, new() { Kind = PaneKind.Editor }] };
        var dock = new DockSnapshot { Placements = [new() { Kind = PaneKind.Browser, Region = DockRegion.Right }] };
        var room = new WorkspaceSnapshot
        {
            Mode = mode, EditorViewLayout = AsTile(Leaf(A), shared: true), BrowserViewLayout = AsTile(Leaf(B), shared: true),
            TabTiles = new() { Groups = [new() { Id = Tile, Panes = [PaneKind.Editor, PaneKind.Browser], Arrangement = new() { Tree = tree, Dock = dock } }] },
        };
        var marks = TabTileMark.From(room, _ => true);
        Rect a = marks[A].Cells[marks[A].Index], b = marks[B].Cells[marks[B].Index];
        Assert.False(marks[A].IsShown);
        if (sideBySide)
            Assert.True(b.X > a.Right && a.Height == b.Height);
        else
            Assert.True(a.Y > b.Bottom && a.Width == b.Width);
    }

    [Fact]
    public void 行に印が付き_行を足しても残り_カーソルの行と同じ組だけが明るくなる()
    {
        var vm = new TabsViewModel();
        foreach (var tab in new[] { A, B, C })
            vm.AddTerminalTab(tab, "pwsh", isActive: tab == A);
        vm.SetTileMarks(TabTileMark.From(new WorkspaceSnapshot { TerminalViewLayout = AsTile(Split("Columns", Leaf(A), Leaf(B))) }, _ => true));
        vm.AddTerminalTab(Guid.NewGuid(), "pwsh", isActive: false);
        Assert.Equal([true, true, false, false], vm.TerminalTabs.Select(tab => tab.TileMark is not null));

        vm.LightTileOf(vm.TerminalTabs[1]);
        Assert.Equal([true, true, false, false], vm.TerminalTabs.Select(tab => tab.IsTileLit));
        vm.LightTileOf(vm.TerminalTabs[2]);
        Assert.DoesNotContain(vm.TerminalTabs, tab => tab.IsTileLit);

        vm.LightTileOf(vm.TerminalTabs[0]);
        vm.SetTileMarks(new Dictionary<Guid, TabTileMark>());
        Assert.All(vm.TerminalTabs, tab => Assert.True(tab.TileMark is null && !tab.IsTileLit));
    }
}
