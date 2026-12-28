using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using sk0ya.Loomo.App.Layout;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.App.ViewModels;

namespace sk0ya.Loomo.Tests;

/// <summary>タイル表示（§24.131）：並び方の候補・場所の計算・ペインの置き方・手順。</summary>
public sealed class TabTilePlanTests
{
    private static List<TabTileTab> Tabs(params PaneKind[] panes)
        => panes.Select((pane, at) => new TabTileTab(Guid.NewGuid(), pane, $"タブ{at + 1}")).ToList();

    [Theory]
    [InlineData(1, 0)]
    [InlineData(2, 2)]
    [InlineData(3, 4)]
    [InlineData(4, 3)]
    [InlineData(5, 0)]
    public void 枚数ごとの候補はどれも全部のタブを一度ずつ並べ_重ならずに収まる(int count, int choices)
    {
        var plan = TabTilePlan.Choices(Tabs(Enumerable.Repeat(PaneKind.Terminal, count).ToArray()));
        Assert.Equal(choices, plan.Count);
        var area = new Rect(10, 20, 900, 600);
        foreach (var choice in plan)
        {
            var rects = choice.Whole.Arrange(area, 6).ToList();
            Assert.Equal(Enumerable.Range(0, count), rects.Select(r => r.Index).Order());
            foreach (var (_, rect) in rects)
                Assert.True(new Rect(9.9, 19.9, 900.2, 600.2).Contains(rect), choice.Name);
            for (var i = 0; i < rects.Count; i++)
                for (var j = i + 1; j < rects.Count; j++)
                {
                    var overlap = Rect.Intersect(rects[i].Rect, rects[j].Rect);
                    Assert.True(overlap.IsEmpty || overlap.Width * overlap.Height < 0.01, choice.Name);
                }
        }
    }

    [Fact]
    public void 種類が混ざると種類ごとのペインに分け_同じ種類はその中で分ける()
    {
        var plan = TabTilePlan.Choices(Tabs(PaneKind.Terminal, PaneKind.Browser, PaneKind.Terminal));
        Assert.Equal([SplitKind.Columns, SplitKind.Rows], plan.Select(c => c.PaneAxis!.Value));
        Assert.Equal([PaneKind.Terminal, PaneKind.Browser], plan[0].Groups.Select(g => g.Pane));
        Assert.Equal([0, 2], plan[0].Groups[0].Inner.Indices());
        Assert.Equal([1], plan[0].Groups[1].Inner.Indices());
        Assert.Single(TabTilePlan.Choices(Tabs(PaneKind.Editor, PaneKind.Terminal, PaneKind.Browser)));
    }

    private static PaneSplit Columns(params PaneNode[] children)
    {
        var split = new PaneSplit { Orientation = SplitKind.Columns };
        split.Children.AddRange(children);
        return split;
    }

    [Fact]
    public void 分割表示では最初に見えていたペインの場所へまとめて入り_ほかのペインと元の木は変わらない()
    {
        var root = Columns(new PaneLeaf { Kind = PaneKind.Git, Weight = 1 }, new PaneLeaf { Kind = PaneKind.Terminal, Weight = 3 },
            new PaneLeaf { Kind = PaneKind.Browser, Hidden = true });
        var choice = TabTilePlan.Choices(Tabs(PaneKind.Terminal, PaneKind.Browser))[1];

        var placed = TilePanePlacement.InTree(root, choice);
        var rects = TilePanePlacement.RectsInTree(placed, new Rect(0, 0, 808, 608), 8).ToDictionary(r => r.Pane, r => r.Rect);

        Assert.Equal(new Rect(0, 0, 200, 608), rects[PaneKind.Git]);
        Assert.Equal(new Rect(208, 0, 600, 300), rects[PaneKind.Terminal]);
        Assert.Equal(new Rect(208, 308, 600, 300), rects[PaneKind.Browser]);
        Assert.Equal(3, root.Children.Count);
        Assert.True(((PaneLeaf)root.Children[2]).Hidden);
    }

    [Fact]
    public void 一種類だけで見えていないペインは_元の場所へ出す()
    {
        var root = Columns(new PaneLeaf { Kind = PaneKind.Git }, new PaneLeaf { Kind = PaneKind.Editor, Hidden = true });
        var placed = TilePanePlacement.InTree(root, TabTilePlan.Choices(Tabs(PaneKind.Editor, PaneKind.Editor))[0]);
        Assert.Equal([PaneKind.Git, PaneKind.Editor],
            TilePanePlacement.RectsInTree(placed, new Rect(0, 0, 800, 600), 8).Select(r => r.Pane));
    }

    [Fact]
    public void どのペインも木に無ければ今の配置の左に置く()
    {
        var choice = TabTilePlan.Choices(Tabs(PaneKind.Editor, PaneKind.Browser))[0];
        var placed = TilePanePlacement.InTree(new PaneLeaf { Kind = PaneKind.Git, Weight = 5 }, choice);
        Assert.Equal([PaneKind.Editor, PaneKind.Browser, PaneKind.Git],
            TilePanePlacement.RectsInTree(placed, new Rect(0, 0, 900, 600), 0).OrderBy(r => r.Rect.X).Select(r => r.Pane));
    }

    [Fact]
    public void ドックでは中央と右または下へ半分ずつ置き_一種類なら今の領域のまま()
    {
        static DockRegion Region(PaneKind kind) => kind == PaneKind.Terminal ? DockRegion.Bottom : DockRegion.Center;
        var area = new Size(1008, 808);
        var side = TabTilePlan.Choices(Tabs(PaneKind.Terminal, PaneKind.Browser))[0];
        Assert.Equal([DockRegion.Center, DockRegion.Right], TilePanePlacement.InDock(side, Region).Select(p => p.Region));
        var rects = TilePanePlacement.DockRects(side, Region, area, 0, 200, 320, 260, 8);
        Assert.Equal(new Rect(0, 0, 500, 600), rects.Center);
        Assert.Equal(new Rect(508, 0, 500, 600), rects.Right);

        var single = TabTilePlan.Choices(Tabs(PaneKind.Terminal, PaneKind.Terminal))[0];
        Assert.Equal([DockRegion.Bottom], TilePanePlacement.InDock(single, Region).Select(p => p.Region));
        Assert.Equal(new Rect(0, 548, 1008, 260), TilePanePlacement.DockRects(single, Region, area, 0, 0, 320, 260, 8).Bottom);
    }

    // ===== 手順 =====

    private sealed class Room : ITabTileRoomView
    {
        public Rect Area = new(0, 0, 900, 600);
        public bool Alive = true;
        public int Applied, Restored;
        public string? WhyUnavailable() => null;
        public IReadOnlyDictionary<PaneKind, Rect> ContentRects(TabTileChoice choice) => choice.Groups.ToDictionary(g => g.Pane, _ => Area);
        public bool Exists(TabTileTab tab) => Alive;
        public void Apply(TabTileChoice choice, IReadOnlyList<TabTileTab> tabs) => Applied++;
        public void RestoreFocus() => Restored++;
    }

    private sealed class View : ITabTilePreviewView
    {
        public TabTilePreview? Preview;
        public void Open(TabTilePreview preview) => Preview = preview;
        public void Close() => Preview = null;
        public bool IsOpen => Preview is not null;
        public event Action<TabTileChoice>? Confirmed;
        public event Action<bool>? Canceled;
        public void Confirm() => Confirmed!(Preview!.Choices[0]);
        public void Cancel(bool restore) => Canceled!(restore);
    }

    [Fact]
    public void 確定で並べ_やめると部屋には触らず焦点だけ戻す()
    {
        var (room, view, done) = (new Room(), new View(), 0);
        var feature = new TabTileFeature(room, view, () => done++);
        feature.Start(Tabs(PaneKind.Terminal, PaneKind.Terminal));
        view.Cancel(restore: true);
        Assert.Equal((0, 1, 0, false), (room.Applied, room.Restored, done, view.IsOpen));

        feature.Start(Tabs(PaneKind.Terminal, PaneKind.Terminal));
        view.Cancel(restore: false);
        Assert.Equal(1, room.Restored);

        feature.Start(Tabs(PaneKind.Terminal, PaneKind.Terminal));
        view.Confirm();
        Assert.Equal((1, 1, false), (room.Applied, done, view.IsOpen));

        feature.Start(Tabs(PaneKind.Terminal, PaneKind.Terminal));
        room.Alive = false;   // 見本を出している間に閉じられた
        view.Confirm();
        Assert.Equal(1, room.Applied);
    }

    [Fact]
    public void 狭くて切れる並び方は候補に出さない()
    {
        var view = new View();
        var feature = new TabTileFeature(new Room { Area = new Rect(0, 0, 500, 600) }, view, () => { });
        feature.Start(Tabs(Enumerable.Repeat(PaneKind.Terminal, 4).ToArray()));
        Assert.DoesNotContain(view.Preview!.Choices, c => c.Name == "横に 4 つ");
        Assert.Contains(view.Preview!.Choices, c => c.Name == "2 × 2");
    }

    // ===== ペインの中の分け方 =====

    [Fact]
    public void 並べると見本どおりの木になり_映っているタブは組み直さずに現在地にできる() => RunSta(() =>
    {
        var ids = Enumerable.Range(0, 4).Select(_ => Guid.NewGuid()).ToArray();
        var controls = ids.ToDictionary(id => id, _ => (FrameworkElement)new Border());
        var rebuilt = 0;
        var host = new Grid();
        var views = new PaneSplitView(host, id => controls.GetValueOrDefault(id), () => controls.Values,
            () => Brushes.Gray, () => Brushes.Blue, _ => { }, () => { });
        views.Rebuilt += () => rebuilt++;
        views.Activate(ids[3], focusControl: false);

        views.Arrange(TabTilePlan.Choices(Tabs(PaneKind.Browser, PaneKind.Browser, PaneKind.Browser))[0].Whole, ids[..3], Guid.NewGuid());
        Assert.Equal((3, ids[0]), (views.LeafCount, views.FocusedTabId));
        Assert.False(views.IsShown(ids[3]));
        var saved = Assert.Single(views.Capture()!.Tiles!);
        Assert.Equal("Columns", saved.Orientation);
        Assert.Equal("Rows", saved.Children[1].Orientation);

        var before = rebuilt;
        Assert.True(views.MarkFocused(ids[2]));
        Assert.False(views.MarkFocused(ids[3]));
        Assert.Equal((before, ids[2]), (rebuilt, views.FocusedTabId));

        // 作り直したコントロール（眠らせた・描画が落ちた WebView2）は、同じ場所へ入る
        var fresh = new Border();
        Assert.True(ViewportTree.Replace(controls[ids[1]], fresh));
        controls[ids[1]] = fresh;
        Assert.True(views.MarkFocused(ids[1]));
        Assert.Equal(3, views.LeafCount);
    });

    [Fact]
    public void TABSの項目は枚数とViewerで押せるかが決まり_理由が名前に出る()
    {
        var vm = new TabsViewModel();
        for (var i = 0; i < 5; i++)
            vm.AddTerminalTab(Guid.NewGuid(), $"t{i}", isActive: i == 0);
        IReadOnlyList<TabEntryViewModel>? asked = null;
        vm.TabTileRequested += (_, tabs) => asked = tabs;

        vm.ToggleSelection(vm.TerminalTabs[0]);
        vm.ToggleSelection(vm.TerminalTabs[2]);
        Assert.True(vm.TileSelectedTabsCommand.CanExecute(null));
        Assert.Equal("タイル表示…", vm.TileSelectedHeader);
        vm.TileSelectedTabsCommand.Execute(null);
        Assert.Equal([vm.TerminalTabs[0], vm.TerminalTabs[2]], asked);

        foreach (var at in new[] { 1, 3, 4 })
            vm.ToggleSelection(vm.TerminalTabs[at]);
        Assert.False(vm.TileSelectedTabsCommand.CanExecute(null));
        Assert.Equal("タイル表示（4 個まで）", vm.TileSelectedHeader);
    }

    private static void RunSta(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() => { try { action(); } catch (Exception ex) { failure = ex; } });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure is not null)
            throw failure;
    }
}
