using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using sk0ya.Loomo.App.Layout;
using sk0ya.Loomo.App.Services;

namespace sk0ya.Loomo.Tests;

/// <summary>タイル表示の組（§24.131）：組の外のタブを選べばそのタブだけが映り、組のタブを選べば組ごと戻る。</summary>
public class TabTileGroupsTests
{
    private static readonly TileSpec Pair = TileSpec.Even(SplitKind.Columns, [new TileSpec.Leaf(0), new TileSpec.Leaf(1)]);

    [Fact]
    public void 組の外のタブを選ぶとそれだけが映り_組のどれを選んでも並びが戻る() => OnSta(() =>
    {
        var pane = new Pane(4);
        pane.Views.Activate(pane.Tabs[3]);
        pane.Views.Arrange(Pair, [pane.Tabs[0], pane.Tabs[1]], Guid.NewGuid());
        Assert.Equal([0, 1], pane.Shown);

        pane.Views.Activate(pane.Tabs[2]);
        Assert.Equal([2], pane.Shown);
        Assert.Null(pane.Views.ShownTile);
        pane.Views.Activate(pane.Tabs[3]);
        Assert.Equal([3], pane.Shown);

        pane.Views.Activate(pane.Tabs[1]);
        Assert.Equal([0, 1], pane.Shown);
        Assert.Equal(pane.Tabs[1], pane.Views.FocusedTabId);
    });

    [Fact]
    public void 組はいくつも持て_同じタブで並べ直すと前の組は解ける() => OnSta(() =>
    {
        var pane = new Pane(5);
        pane.Views.Activate(pane.Tabs[4]);
        pane.Views.Arrange(Pair, [pane.Tabs[0], pane.Tabs[1]], Guid.NewGuid());
        pane.Views.Arrange(Pair, [pane.Tabs[2], pane.Tabs[3]], Guid.NewGuid());
        pane.Views.Activate(pane.Tabs[0]);
        Assert.Equal([0, 1], pane.Shown);
        pane.Views.Activate(pane.Tabs[3]);
        Assert.Equal([2, 3], pane.Shown);

        pane.Views.Arrange(Pair, [pane.Tabs[1], pane.Tabs[4]], Guid.NewGuid());
        Assert.Equal([1, 4], pane.Shown);
        pane.Views.Activate(pane.Tabs[0]);
        Assert.Equal([0], pane.Shown);
        pane.Views.Activate(pane.Tabs[2]);
        Assert.Equal([2, 3], pane.Shown);
    });

    [Fact]
    public void 分割は選んでいる区画の中身が替わるままで_組から戻っても残る() => OnSta(() =>
    {
        var pane = new Pane(5);
        pane.Views.Activate(pane.Tabs[0]);
        pane.Views.SplitFocused(SplitKind.Columns, pane.Tabs[1]);
        pane.Views.Activate(pane.Tabs[2]);
        Assert.Equal([0, 2], pane.Shown);

        pane.Views.Arrange(Pair, [pane.Tabs[3], pane.Tabs[4]], Guid.NewGuid());
        pane.Views.Activate(pane.Tabs[1]);
        Assert.Equal([0, 1], pane.Shown);
    });

    [Fact]
    public void 組の一枚を閉じると残りに留まり_一枚になったら組を解く() => OnSta(() =>
    {
        var pane = new Pane(4);
        var three = TileSpec.Even(SplitKind.Columns, [new TileSpec.Leaf(0), new TileSpec.Leaf(1), new TileSpec.Leaf(2)]);
        pane.Views.Activate(pane.Tabs[3]);
        pane.Views.Arrange(three, pane.Tabs.Take(3).ToList(), Guid.NewGuid());

        pane.Close(0);
        Assert.Contains(pane.Views.TakeSuccessor()!.Value, pane.Tabs.Skip(1).Take(2));
        pane.Views.Rebuild();
        Assert.Equal([1, 2], pane.Shown);

        pane.Close(1);
        Assert.Equal(pane.Tabs[2], pane.Views.TakeSuccessor());
        pane.Views.Rebuild();
        Assert.Equal([2], pane.Shown);
        Assert.False(pane.Views.HasTiles);
    });

    [Fact]
    public void 映していない組のタブを閉じても_いまの面は動かない() => OnSta(() =>
    {
        var pane = new Pane(3);
        pane.Views.Activate(pane.Tabs[2]);
        pane.Views.Arrange(Pair, [pane.Tabs[0], pane.Tabs[1]], Guid.NewGuid());
        pane.Views.Activate(pane.Tabs[2]);

        pane.Close(0);
        Assert.Null(pane.Views.TakeSuccessor());
        Assert.Equal([2], pane.Shown);
        Assert.False(pane.Views.HasTiles);
    });

    [Fact]
    public void 組の外を映したまま保存しても_組とその外の両方が戻る() => OnSta(() =>
    {
        var pane = new Pane(3);
        pane.Views.Activate(pane.Tabs[2]);
        pane.Views.Arrange(Pair, [pane.Tabs[0], pane.Tabs[1]], Guid.NewGuid());
        var tiled = pane.Views.Capture();
        pane.Views.Activate(pane.Tabs[2]);
        var plain = pane.Views.Capture();

        pane.Views.Reset();
        Assert.True(pane.Views.Restore(plain, pane.Tabs));
        Assert.Equal([2], pane.Shown);
        pane.Views.Activate(pane.Tabs[0]);
        Assert.Equal([0, 1], pane.Shown);

        pane.Views.Reset();
        Assert.True(pane.Views.Restore(tiled, pane.Tabs));
        Assert.Equal([0, 1], pane.Shown);
        pane.Views.Activate(pane.Tabs[2]);
        Assert.Equal([2], pane.Shown);

        pane.Views.Reset();
        pane.Views.Activate(pane.Tabs[1]);
        pane.Views.Restore(tiled, pane.Tabs.Skip(1));   // 片方が戻らなかった
        Assert.False(pane.Views.HasTiles);
    });

    [Fact]
    public void 組を持たない古い保存の分割は_映していた組として読む() => OnSta(() =>
    {
        var pane = new Pane(3);
        pane.Views.Activate(pane.Tabs[0]);
        pane.Views.SplitFocused(SplitKind.Columns, pane.Tabs[1]);
        var old = pane.Views.Capture()!;

        pane.Views.Reset();
        pane.Views.Restore(old.SplitAsTile(), pane.Tabs);
        Assert.Equal([0, 1], pane.Shown);
        pane.Views.Activate(pane.Tabs[2]);
        Assert.Equal([2], pane.Shown);
    });

    // ===== 種類を混ぜた組 =====

    [Fact]
    public void 混ざった組は_外のタブを選ぶと置き方ごと元に戻り_組のタブを選ぶと置き方ごと並ぶ() => OnSta(() =>
    {
        var room = new Room();
        room.Tile((PaneKind.Editor, 0), (PaneKind.Browser, 0));
        Assert.Equal([PaneKind.Editor, PaneKind.Browser], room.Panes);

        room.Editor.Views.Activate(room.Editor.Tabs[2]);
        Assert.Equal([PaneKind.Editor], room.Panes);
        Assert.Equal([2], room.Editor.Shown);
        Assert.Equal([1], room.Browser.Shown);
        Assert.Null(room.Groups.Shown);

        room.Select(PaneKind.Browser, 0);
        Assert.Equal([PaneKind.Editor, PaneKind.Browser], room.Panes);
        Assert.Equal([0], room.Editor.Shown);
        Assert.Equal([0], room.Browser.Shown);

        room.Select(PaneKind.Terminal, 0);   // しまってあったブラウザは、組と一緒に引っ込む
        Assert.Equal([PaneKind.Editor, PaneKind.Terminal], room.Panes);
    });

    [Fact]
    public void 組の外のブラウザのタブを選ぶと_外ではしまってあったペインでも映ったまま() => OnSta(() =>
    {
        var room = new Room();
        room.Tile((PaneKind.Editor, 0), (PaneKind.Browser, 0));
        room.Browser.Views.Activate(room.Browser.Tabs[2]);
        Assert.Contains(PaneKind.Browser, room.Panes);
        Assert.Equal([2], room.Browser.Shown);
        Assert.Null(room.Groups.Shown);
        Assert.Equal([1], room.Editor.Shown);
    });

    [Fact]
    public void 組に無いペインを出すときは_先に組の外へ出る() => OnSta(() =>
    {
        var room = new Room();
        room.Tile((PaneKind.Editor, 0), (PaneKind.Browser, 0));
        room.Reveal(PaneKind.Terminal);
        Assert.Equal([PaneKind.Editor, PaneKind.Terminal], room.Panes);
        Assert.Equal([1], room.Editor.Shown);

        room.Editor.Views.Activate(room.Editor.Tabs[0]);
        Assert.Equal([PaneKind.Editor, PaneKind.Browser], room.Panes);
    });

    [Fact]
    public void 混ざった組の片方を閉じると_残った方だけが元の置き方で映る() => OnSta(() =>
    {
        var room = new Room();
        room.Tile((PaneKind.Editor, 0), (PaneKind.Browser, 0));
        room.Browser.Close(0);
        Assert.Equal([PaneKind.Editor], room.Panes);
        Assert.Equal([0], room.Editor.Shown);
        Assert.False(room.Editor.Views.HasTiles);
        Assert.Null(room.Groups.Capture());
    });

    [Fact]
    public void 三種のうち一種を閉じると_そのペインだけしまう() => OnSta(() =>
    {
        var room = new Room();
        room.Tile((PaneKind.Editor, 0), (PaneKind.Browser, 0), (PaneKind.Terminal, 0));
        room.Terminal.Close(0);
        Assert.Equal([PaneKind.Editor, PaneKind.Browser], room.Panes);
        Assert.NotNull(room.Groups.Shown);
        room.Editor.Views.Activate(room.Editor.Tabs[1]);
        Assert.Equal([PaneKind.Editor], room.Panes);
    });

    [Fact]
    public void やめると選んだタブだけが元の置き方で映り_映していない組は画面を変えずに解く() => OnSta(() =>
    {
        var room = new Room();
        room.Tile((PaneKind.Editor, 0), (PaneKind.Browser, 0));
        Assert.True(room.Groups.Untile(PaneKind.Editor, room.Editor.Tabs[0]));
        Assert.Equal([PaneKind.Editor], room.Panes);
        Assert.Equal([0], room.Editor.Shown);

        room.Tile((PaneKind.Editor, 1), (PaneKind.Browser, 0));
        room.Editor.Views.Activate(room.Editor.Tabs[2]);
        Assert.False(room.Groups.Untile(PaneKind.Browser, room.Browser.Tabs[0]));
        Assert.Equal([2], room.Editor.Shown);
        Assert.Null(room.Groups.Capture());
        Assert.False(room.Editor.Views.HasTiles);
    });

    [Fact]
    public void 組から一枚外すと_残りは並んだままで_外したタブは組の外で選べる() => OnSta(() =>
    {
        var pane = new Pane(4);
        var three = TileSpec.Even(SplitKind.Columns, [new TileSpec.Leaf(0), new TileSpec.Leaf(1), new TileSpec.Leaf(2)]);
        pane.Views.Activate(pane.Tabs[3]);
        pane.Views.Arrange(three, pane.Tabs.Take(3).ToList(), Guid.NewGuid());

        Assert.True(pane.Views.TakeOut(pane.Tabs[1]));
        Assert.Equal([0, 2], pane.Shown);
        Assert.Null(pane.Views.TakeSuccessor());
        pane.Views.Activate(pane.Tabs[1]);
        Assert.Equal([1], pane.Shown);
        pane.Views.Activate(pane.Tabs[0]);
        Assert.Equal([0, 2], pane.Shown);
    });

    [Fact]
    public void 混ざった組から一枚外すと_そのペインはしまわれ_外したタブを選べば組の外に映る() => OnSta(() =>
    {
        var room = new Room();
        room.Tile((PaneKind.Browser, 0), (PaneKind.Editor, 0), (PaneKind.Terminal, 0));
        Assert.Equal([(PaneKind.Browser, room.Browser.Tabs[0]), (PaneKind.Editor, room.Editor.Tabs[0]), (PaneKind.Terminal, room.Terminal.Tabs[0])],
            room.Groups.MembersWith(PaneKind.Editor, room.Editor.Tabs[0]));
        Assert.Empty(room.Groups.MembersWith(PaneKind.Editor, room.Editor.Tabs[1]));

        room.Groups.TakeOut(PaneKind.Terminal, room.Terminal.Tabs[0]);
        Assert.Equal([PaneKind.Browser, PaneKind.Editor], room.Panes);
        Assert.Equal(2, room.Groups.MembersWith(PaneKind.Editor, room.Editor.Tabs[0]).Count);

        room.Select(PaneKind.Terminal, 0);
        Assert.Null(room.Groups.Shown);
        Assert.Equal([0], room.Terminal.Shown);
        room.Select(PaneKind.Editor, 0);
        Assert.Equal([PaneKind.Browser, PaneKind.Editor], room.Panes);
    });

    [Fact]
    public void 混ざった組を映したまま並べ直しても_外へ出れば最初の置き方に戻る() => OnSta(() =>
    {
        var room = new Room();
        room.Tile((PaneKind.Editor, 0), (PaneKind.Browser, 0));
        room.Tile((PaneKind.Editor, 0), (PaneKind.Terminal, 0));
        Assert.Equal([0], room.Terminal.Shown);
        room.Editor.Views.Activate(room.Editor.Tabs[2]);
        Assert.Equal([PaneKind.Editor], room.Panes);
        room.Reveal(PaneKind.Browser);
        room.Browser.Views.Activate(room.Browser.Tabs[0]);   // 前の組は解けている
        Assert.Null(room.Groups.Shown);
    });

    [Fact]
    public void 保存して戻すと_組も外の置き方も続きから使え_戻らなかったタブの組は解ける() => OnSta(() =>
    {
        var room = new Room();
        room.Tile((PaneKind.Editor, 0), (PaneKind.Browser, 0));
        var groups = room.Groups.Capture();
        var layouts = room.All.Select(pane => pane.Views.Capture()).ToList();

        room.Restore(groups, layouts);
        room.Groups.Settle();
        Assert.NotNull(room.Groups.Shown);
        room.Editor.Views.Activate(room.Editor.Tabs[2]);
        Assert.Equal([PaneKind.Editor], room.Panes);

        room.Restore(groups, layouts, without: room.Browser.Tabs[0]);
        room.Groups.Settle();
        Assert.Null(room.Groups.Shown);
        Assert.Equal([0], room.Editor.Shown);
        Assert.False(room.Editor.Views.HasTiles);
    });

    private static void OnSta(Action body) => TestDispatcher.Run(() => { body(); return Task.CompletedTask; });

    private sealed class Pane
    {
        private readonly List<Border> _controls;
        private readonly HashSet<int> _closed = [];
        public List<Guid> Tabs { get; }
        public PaneSplitView Views { get; }

        public Pane(int count)
        {
            Tabs = Enumerable.Range(0, count).Select(_ => Guid.NewGuid()).ToList();
            _controls = Tabs.Select(_ => new Border()).ToList();
            Views = new PaneSplitView(new Grid(),
                id => Tabs.IndexOf(id) is var at and >= 0 && !_closed.Contains(at) ? _controls[at] : null,
                () => _controls.Where((_, at) => !_closed.Contains(at)),
                () => Brushes.Gray, () => Brushes.Blue, _ => { }, () => { });
        }

        /// <summary>実際に区画に載っているタブ。</summary>
        public List<int> Shown => Enumerable.Range(0, Tabs.Count)
            .Where(at => _controls[at] is { Parent: Border { Parent: not null }, Visibility: Visibility.Visible }).ToList();

        public void Close(int at)
        {
            ViewportTree.Detach(_controls[at]);
            _closed.Add(at);
            Views.RemoveTab(Tabs[at]);
        }
    }

    /// <summary>置き方は「出ているペインの並び」だけの部屋。はじめはエディタだけが出ていて、どのペインも 1 番のタブを映している。</summary>
    private sealed class Room : ITabTileGroupsView
    {
        public Pane Editor { get; } = new(3);
        public Pane Terminal { get; } = new(3);
        public Pane Browser { get; } = new(3);
        public List<PaneKind> Panes { get; private set; } = [PaneKind.Editor];
        public TabTileGroups Groups { get; }
        public IEnumerable<Pane> All => [Editor, Terminal, Browser];

        public Room()
        {
            Groups = new TabTileGroups(this);
            foreach (var kind in new[] { PaneKind.Editor, PaneKind.Terminal, PaneKind.Browser })
            {
                Groups.Attach(kind, Of(kind).Views);
                Of(kind).Views.Activate(Of(kind).Tabs[1]);
            }
        }

        private Pane Of(PaneKind kind) => kind switch { PaneKind.Editor => Editor, PaneKind.Terminal => Terminal, _ => Browser };

        public void Tile(params (PaneKind Pane, int Tab)[] tabs)
        {
            var panes = tabs.Select(tab => tab.Pane).Distinct().ToList();
            var (tile, shared) = Groups.Begin(panes, tabs.Select(tab => (tab.Pane, Of(tab.Pane).Tabs[tab.Tab])).ToList());
            Panes = panes;
            foreach (var pane in panes)
                Of(pane).Views.Arrange(new TileSpec.Leaf(0), [Of(pane).Tabs[tabs.First(tab => tab.Pane == pane).Tab]], tile, shared);
        }

        /// <summary>TABS で選んだときと同じ順（用意 → ペインを出す → 選ぶ）。</summary>
        public void Select(PaneKind pane, int tab)
        {
            Groups.PrepareFor(pane, Of(pane).Tabs[tab]);
            Reveal(pane);
            Of(pane).Views.Activate(Of(pane).Tabs[tab]);
        }

        public void Reveal(PaneKind pane)
        {
            Groups.LeaveFor(pane);
            EnsureShown(pane);
        }

        public void Restore(TabTileGroupsSnapshot? groups, IReadOnlyList<ViewportNodeSnapshot?> layouts, Guid without = default)
        {
            Panes = [PaneKind.Editor, PaneKind.Browser];
            Groups.Load(groups);
            foreach (var (pane, layout) in All.Zip(layouts))
            {
                pane.Views.Reset();
                pane.Views.Restore(layout, pane.Tabs.Where(id => id != without));
            }
        }

        public void EnsureShown(PaneKind pane) { if (!Panes.Contains(pane)) Panes = [.. Panes, pane]; }
        PaneSplitView? ITabTileGroupsView.Views(PaneKind pane) => Of(pane).Views;
        PaneArrangementSnapshot ITabTileGroupsView.CaptureArrangement() => new()
        {
            Tree = new PaneNodeSnapshot { Children = Panes.Select(pane => new PaneNodeSnapshot { Kind = pane }).ToList() }
        };
        void ITabTileGroupsView.ApplyArrangement(PaneArrangementSnapshot arrangement)
            => Panes = arrangement.Tree!.Children.Select(child => child.Kind!.Value).ToList();
        bool ITabTileGroupsView.IsShown(PaneKind pane) => Panes.Contains(pane);
        void ITabTileGroupsView.Hide(PaneKind pane) => Panes = Panes.Where(shown => shown != pane).ToList();
        void ITabTileGroupsView.SyncActive(PaneKind pane) { }
        void ITabTileGroupsView.FocusLater(PaneKind pane) { }
    }
}
