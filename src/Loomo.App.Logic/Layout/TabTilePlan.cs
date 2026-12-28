using System.Windows;
using sk0ya.Loomo.App.Services;

namespace sk0ya.Loomo.App.Layout;

/// <summary>タイル表示（§24.131）で並べるタブ 1 つ。</summary>
public sealed record TabTileTab(Guid Id, PaneKind Pane, string Title);

/// <summary>並び方の木。葉は並べるタブの番号（0 から）。</summary>
public abstract record TileSpec
{
    public sealed record Leaf(int Index) : TileSpec;
    public sealed record Split(SplitKind Orientation, IReadOnlyList<(double Weight, TileSpec Node)> Children) : TileSpec;

    public static TileSpec Columns(params (double, TileSpec)[] children) => new Split(SplitKind.Columns, children);
    public static TileSpec Rows(params (double, TileSpec)[] children) => new Split(SplitKind.Rows, children);

    /// <summary>同じ大きさで並べる（1 つなら葉のまま）。</summary>
    public static TileSpec Even(SplitKind orientation, IEnumerable<TileSpec> nodes)
    {
        var list = nodes.ToList();
        return list.Count == 1 ? list[0] : new Split(orientation, list.Select(node => (1.0, node)).ToList());
    }

    /// <summary>木の葉の番号を、見える順（左上から）で。</summary>
    public IEnumerable<int> Indices() => this switch
    {
        Leaf leaf => [leaf.Index],
        Split split => split.Children.SelectMany(child => child.Node.Indices()),
        _ => [],
    };

    /// <summary><paramref name="area"/> の中での各タブの場所。見本と実際の並びが食い違わないよう、割り方は
    /// <see cref="PaneSplitView"/>（star の割合＋一定幅の仕切り）と同じ。</summary>
    public IEnumerable<(int Index, Rect Rect)> Arrange(Rect area, double gap)
    {
        if (this is Leaf leaf)
            return [(leaf.Index, area)];
        var split = (Split)this;
        var weights = split.Children.Select(child => child.Weight).ToList();
        return split.Children.Zip(TileTracks.Divide(area, split.Orientation, weights, gap))
            .SelectMany(pair => pair.First.Node.Arrange(pair.Second, gap));
    }
}

/// <summary>領域を仕切りを挟んで割る計算。</summary>
public static class TileTracks
{
    public static IEnumerable<Rect> Divide(Rect area, SplitKind orientation, IReadOnlyList<double> weights, double gap)
    {
        var columns = orientation == SplitKind.Columns;
        var free = Math.Max(0, (columns ? area.Width : area.Height) - gap * (weights.Count - 1));
        var total = weights.Sum();
        var at = columns ? area.X : area.Y;
        foreach (var weight in weights)
        {
            var size = total > 0 ? free * weight / total : 0;
            yield return columns ? new Rect(at, area.Y, size, area.Height) : new Rect(area.X, at, area.Width, size);
            at += size + gap;
        }
    }
}

/// <summary>ペイン（種類）1 つと、その中の並び。</summary>
public sealed record TilePaneGroup(PaneKind Pane, TileSpec Inner);

/// <summary>選べる並び方 1 つ。</summary>
/// <param name="Name">並び方の名前（ツールチップと読み上げ）。</param>
/// <param name="Whole">全体の並び（候補の絵に使う）。</param>
/// <param name="Groups">ペインごとの中の並び。種類が 1 つなら 1 件。</param>
/// <param name="PaneAxis">種類が 2 つのとき、ペインどうしを並べる向き。3 つなら「左・右・下」（null）。</param>
public sealed record TabTileChoice(string Name, TileSpec Whole, IReadOnlyList<TilePaneGroup> Groups, SplitKind? PaneAxis);

/// <summary>
/// 選んだタブの並べ方の候補（§24.131）。同じ種類だけならそのペインの中を分け、種類が混ざっていれば、種類ごとのペインを並べて
/// 同じ種類のタブはその中で分ける（1 つのペインは 1 種類のタブしか映せない）。
/// </summary>
public static class TabTilePlan
{
    public const int MinTabs = 2;
    public const int MaxTabs = 4;

    public static IReadOnlyList<TabTileChoice> Choices(IReadOnlyList<TabTileTab> tabs)
    {
        if (tabs.Count is < MinTabs or > MaxTabs)
            return [];
        var groups = tabs.Select((tab, index) => (tab.Pane, index))
            .GroupBy(entry => entry.Pane, entry => entry.index)
            .Select(group => (Pane: group.Key, Tabs: group.Select(index => (TileSpec)new TileSpec.Leaf(index)).ToList()))
            .ToList();
        return groups.Count switch
        {
            1 => SamePane(tabs.Count).Select(choice =>
                new TabTileChoice(choice.Name, choice.Spec, [new TilePaneGroup(groups[0].Pane, choice.Spec)], null)).ToList(),
            2 => [Mixed("左右に並べる", SplitKind.Columns), Mixed("上下に並べる", SplitKind.Rows)],
            _ => [ThreePanes()],
        };

        TabTileChoice Mixed(string name, SplitKind axis)
        {
            // ペインを左右に置いたら中は縦に積む（逆も同じ）。細い列をさらに縦に割らない。
            var inner = axis == SplitKind.Columns ? SplitKind.Rows : SplitKind.Columns;
            var panes = groups.Select(group => new TilePaneGroup(group.Pane, TileSpec.Even(inner, group.Tabs))).ToList();
            return new TabTileChoice(name, TileSpec.Even(axis, panes.Select(pane => pane.Inner)), panes, axis);
        }

        TabTileChoice ThreePanes()
        {
            var panes = groups.Select((group, at) => new TilePaneGroup(group.Pane,
                TileSpec.Even(at < 2 ? SplitKind.Rows : SplitKind.Columns, group.Tabs))).ToList();
            return new TabTileChoice("左・右・下に並べる",
                TileSpec.Rows((1, TileSpec.Columns((1, panes[0].Inner), (1, panes[1].Inner))), (1, panes[2].Inner)), panes, null);
        }
    }

    private static IEnumerable<(string Name, TileSpec Spec)> SamePane(int count)
    {
        TileSpec L(int index) => new TileSpec.Leaf(index);
        var all = Enumerable.Range(0, count).Select(L).ToList();
        switch (count)
        {
            case 2:
                yield return ("左右に並べる", TileSpec.Even(SplitKind.Columns, all));
                yield return ("上下に並べる", TileSpec.Even(SplitKind.Rows, all));
                break;
            case 3:
                yield return ("左を大きく、右に 2 つ", TileSpec.Columns((3, L(0)), (2, TileSpec.Rows((1, L(1)), (1, L(2))))));
                yield return ("横に 3 つ", TileSpec.Even(SplitKind.Columns, all));
                yield return ("上に 1 つ、下に 2 つ", TileSpec.Rows((1, L(0)), (1, TileSpec.Columns((1, L(1)), (1, L(2))))));
                yield return ("縦に 3 つ", TileSpec.Even(SplitKind.Rows, all));
                break;
            case 4:
                yield return ("2 × 2", TileSpec.Rows(
                    (1, TileSpec.Columns((1, L(0)), (1, L(1)))), (1, TileSpec.Columns((1, L(2)), (1, L(3))))));
                yield return ("横に 4 つ", TileSpec.Even(SplitKind.Columns, all));
                yield return ("左を大きく、右に 3 つ", TileSpec.Columns(
                    (3, L(0)), (2, TileSpec.Rows((1, L(1)), (1, L(2)), (1, L(3))))));
                break;
        }
    }
}

/// <summary>種類の混ざった並びで、ペインをどこに置くか。見本（場所の計算）と反映の両方がここを通る。</summary>
public static class TilePanePlacement
{
    /// <summary>分割表示：選んだ種類のペインを木から外し、最初に見えていた 1 枚の場所へ、並べた形でまとめて入れる。
    /// どれも見えていなければ、今の配置の左に置く。元の木には触らない（やめても戻す物が無いように）。</summary>
    public static PaneNode InTree(PaneNode root, TabTileChoice choice)
    {
        var kinds = choice.Groups.Select(group => group.Pane).ToList();
        var anchor = PaneLayoutTree.AllLeaves(root).FirstOrDefault(leaf => !leaf.Hidden && kinds.Contains(leaf.Kind));
        var block = Block(kinds, choice.PaneAxis);
        // 1 種類だけで、しまってあるなら、元の場所へ出す。
        if (kinds.Count == 1 && anchor is null)
            anchor = PaneLayoutTree.AllLeaves(root).FirstOrDefault(leaf => leaf.Kind == kinds[0]);
        var rest = Copy(root);
        if (anchor is null)
        {
            var beside = new PaneSplit { Orientation = SplitKind.Columns };
            beside.Children.Add(block);
            if (rest is not null)
            {
                rest.Weight = 1;
                beside.Children.Add(rest);
            }
            rest = beside;
        }
        return PaneLayoutTree.Normalize(rest)!;

        PaneNode? Copy(PaneNode node)
        {
            if (node is PaneLeaf leaf)
            {
                if (ReferenceEquals(leaf, anchor))
                {
                    block.Weight = leaf.Weight;
                    return block;
                }
                return kinds.Contains(leaf.Kind) ? null : new PaneLeaf { Kind = leaf.Kind, Hidden = leaf.Hidden, Weight = leaf.Weight };
            }
            var split = (PaneSplit)node;
            var copy = new PaneSplit { Orientation = split.Orientation, Weight = split.Weight };
            copy.Children.AddRange(split.Children.Select(Copy).OfType<PaneNode>());
            return copy.Children.Count == 0 ? null : copy;
        }
    }

    private static PaneNode Block(IReadOnlyList<PaneKind> kinds, SplitKind? axis)
    {
        if (kinds.Count == 1)
            return new PaneLeaf { Kind = kinds[0] };
        if (kinds.Count == 2)
            return Pair(axis ?? SplitKind.Columns, new PaneLeaf { Kind = kinds[0] }, new PaneLeaf { Kind = kinds[1] });
        return Pair(SplitKind.Rows,
            Pair(SplitKind.Columns, new PaneLeaf { Kind = kinds[0] }, new PaneLeaf { Kind = kinds[1] }), new PaneLeaf { Kind = kinds[2] });

        static PaneSplit Pair(SplitKind orientation, PaneNode first, PaneNode second)
        {
            var split = new PaneSplit { Orientation = orientation };
            split.Children.Add(first);
            split.Children.Add(second);
            return split;
        }
    }

    /// <summary>分割表示の木を <paramref name="area"/> に描いたときの、見えているペインの場所。</summary>
    public static IEnumerable<(PaneKind Pane, Rect Rect)> RectsInTree(PaneNode node, Rect area, double gap)
    {
        if (node is PaneLeaf leaf)
            return leaf.Hidden ? [] : [(leaf.Kind, area)];
        var split = (PaneSplit)node;
        var shown = split.Children.Where(PaneLayoutTree.IsNodeVisible).ToList();
        return shown.Zip(TileTracks.Divide(area, split.Orientation, shown.Select(child => child.Weight <= 0 ? 1 : child.Weight).ToList(), gap))
            .SelectMany(pair => RectsInTree(pair.First, pair.Second, gap));
    }

    /// <summary>ドック：種類ごとに 1 つの領域。1 つ目は中央、2 つ目は右（上下に並べるなら下）、3 つ目は下。1 種類だけなら今の置き場所のまま。</summary>
    public static IReadOnlyList<(PaneKind Pane, DockRegion Region)> InDock(TabTileChoice choice, Func<PaneKind, DockRegion> regionOf)
        => choice.Groups.Select((group, at) => (group.Pane, at switch
        {
            0 when choice.Groups.Count == 1 => regionOf(group.Pane),
            0 => DockRegion.Center,
            1 when choice.PaneAxis != SplitKind.Rows => DockRegion.Right,
            _ => DockRegion.Bottom,
        })).ToList();

    /// <summary>ドックの 3 領域の場所。並べる領域は半分ずつ、並べない領域は今の大きさ（<paramref name="right"/>・<paramref name="bottom"/>、
    /// 畳んであれば 0）のまま。畳んである面を 1 種類だけ並べるときは、覚えている大きさで開く。下は横幅いっぱい、右はその上で止まる（ShellWindow.xaml の並びと同じ）。</summary>
    public static DockTileRects DockRects(TabTileChoice choice, Func<PaneKind, DockRegion> regionOf, Size area,
        double right, double bottom, double savedRight, double savedBottom, double gap)
    {
        var regions = InDock(choice, regionOf).Select(entry => entry.Region).ToHashSet();
        var single = choice.Groups.Count == 1;
        if (regions.Contains(DockRegion.Bottom))
            bottom = single ? (bottom > 0 ? bottom : savedBottom) : Math.Clamp((area.Height - gap) / 2, DockLayoutCoordinator.MinBottomHeight, DockLayoutCoordinator.MaxBottomHeight);
        if (regions.Contains(DockRegion.Right))
            right = single ? (right > 0 ? right : savedRight) : Math.Clamp((area.Width - gap) / 2, DockLayoutCoordinator.MinRightWidth, DockLayoutCoordinator.MaxRightWidth);
        var top = Math.Max(0, area.Height - (bottom > 0 ? bottom + gap : 0));
        var center = Math.Max(0, area.Width - (right > 0 ? right + gap : 0));
        return new DockTileRects(
            new Rect(0, 0, center, top),
            new Rect(Math.Max(0, area.Width - right), 0, right, top),
            new Rect(0, Math.Max(0, area.Height - bottom), area.Width, bottom));
    }
}

/// <summary>ドックの 3 領域の場所。</summary>
public readonly record struct DockTileRects(Rect Center, Rect Right, Rect Bottom)
{
    public Rect Of(DockRegion region) => region switch
    {
        DockRegion.Right => Right,
        DockRegion.Bottom => Bottom,
        _ => Center,
    };
}
