using System.Windows;
using sk0ya.Loomo.App.Services;

namespace sk0ya.Loomo.App.Layout;

/// <summary>TABS の行に出す、タイル表示の組の印（§24.131）。組の並びの縮図と、その中での自分の場所。</summary>
/// <param name="Tile">組の ID（同じ組の行を見分ける）。</param>
/// <param name="Cells">並びの中の各タブの場所（<see cref="Size"/> の中・px）。</param>
/// <param name="Index">自分は何番目の場所か。</param>
/// <param name="IsShown">いま画面に映している組か。</param>
public sealed record TabTileMark(Guid Tile, IReadOnlyList<Rect> Cells, int Index, bool IsShown)
{
    public static Size Size { get; } = new(17, 11);

    /// <summary>細い区画も絵の中で潰れないよう、いちばん大きい区画に対する割合の下限。</summary>
    private const double SmallestShare = 0.4;

    // 並びが同じなら同じ印とみなす（保存のたびに作り直しても、行を描き直さない）。
    public bool Equals(TabTileMark? other)
        => other is not null && Tile == other.Tile && Index == other.Index && IsShown == other.IsShown && Cells.SequenceEqual(other.Cells);
    public override int GetHashCode() => HashCode.Combine(Tile, Index, IsShown, Cells.Count);

    /// <summary>部屋の状態から、組に入っているタブの印を作る。<c>Ctrl+W</c> の分割は組ではないので印を付けない。</summary>
    /// <param name="isPaneShown">そのペインがいま画面に出ているか（しまってあるペインの組は、映していない扱い）。</param>
    public static IReadOnlyDictionary<Guid, TabTileMark> From(WorkspaceSnapshot room, Func<PaneKind, bool> isPaneShown)
    {
        var marks = new Dictionary<Guid, TabTileMark>();
        var parts = new[]
            {
                (Pane: PaneKind.Editor, Layout: room.EditorViewLayout), (Pane: PaneKind.Terminal, Layout: room.TerminalViewLayout), (Pane: PaneKind.Browser, Layout: room.BrowserViewLayout),
            }
            .SelectMany(entry => (entry.Layout?.Tiles ?? []).Select(node => (entry.Pane, Node: node)))
            .Where(part => part.Node.TileId is not null)
            .GroupBy(part => part.Node.TileId!.Value);
        foreach (var part in parts)
        {
            var tabs = new List<Guid>();
            var inner = part.ToDictionary(entry => entry.Pane, entry => FromViewport(entry.Node, tabs));
            var group = room.TabTiles?.Groups.FirstOrDefault(group => group.Id == part.Key);
            var shown = group is null
                ? part.Any(entry => entry.Node.IsShownTile && isPaneShown(entry.Pane))
                : room.TabTiles!.Shown == group.Id;
            var spec = inner.Count == 1 ? inner.Values.First() : JoinPanes(room, group, shown, inner);
            if (spec is null || tabs.Count < 2)
                continue;
            var cells = spec.Arrange(new Rect(Size), 1).OrderBy(cell => cell.Index).Select(cell => Snap(cell.Rect)).ToList();
            for (var at = 0; at < tabs.Count; at++)
                marks[tabs[at]] = new TabTileMark(part.Key, cells, at, shown);
        }
        return marks;
    }

    private static TileSpec? FromViewport(ViewportNodeSnapshot node, List<Guid> tabs)
    {
        if (node.TabId is { } tab)
        {
            tabs.Add(tab);
            return new TileSpec.Leaf(tabs.Count - 1);
        }
        return Join(OrientationOf(node.Orientation), node.Children.Select(child => (child.Weight, FromViewport(child, tabs))));
    }

    /// <summary>種類を混ぜた組：ペインの置き方のうち、組のペインだけを残した形に、中の並びをはめる。</summary>
    private static TileSpec? JoinPanes(WorkspaceSnapshot room, TabTileGroupSnapshot? group, bool shown, Dictionary<PaneKind, TileSpec?> inner)
    {
        var (tree, dock) = shown || group?.Arrangement is not { } kept ? (room.PaneLayout, room.Dock) : (kept.Tree, kept.Dock);
        var placed = room.Mode == DisplayMode.Dock ? InDock(dock, inner) : tree is null ? null : InTree(tree, inner);
        // 置き方に出てこないペインがあれば（保存の食い違い）、横に並べて全部のタブを絵に入れる。
        return placed is not null && placed.Indices().Count() == inner.Values.Sum(spec => spec?.Indices().Count() ?? 0)
            ? placed
            : Join(SplitKind.Columns, inner.Values.Select(spec => (1.0, spec)));
    }

    private static TileSpec? InTree(PaneNodeSnapshot node, Dictionary<PaneKind, TileSpec?> inner)
        => node.Kind is { } kind
            ? inner.GetValueOrDefault(kind)
            : Join(OrientationOf(node.Orientation), node.Children.Select(child => (child.Weight, InTree(child, inner))));

    /// <summary>ドック：中央と右を左右に、下はその下（<see cref="TilePanePlacement.DockRects"/> と同じ並び）。</summary>
    private static TileSpec? InDock(DockSnapshot? dock, Dictionary<PaneKind, TileSpec?> inner)
    {
        TileSpec? In(DockRegion region) => Join(SplitKind.Columns, inner.Where(entry => RegionOf(entry.Key) == region).Select(entry => (1.0, entry.Value)));
        return Join(SplitKind.Rows, [(1, Join(SplitKind.Columns, [(1, In(DockRegion.Center)), (1, In(DockRegion.Right))])), (1, In(DockRegion.Bottom))]);

        DockRegion RegionOf(PaneKind pane)
            => dock?.Placements?.FirstOrDefault(placement => placement.Kind == pane)?.Region
               ?? DockLayoutCoordinator.DefaultRegions.GetValueOrDefault(pane, DockRegion.Center);
    }

    private static SplitKind OrientationOf(string? orientation) => orientation == nameof(SplitKind.Rows) ? SplitKind.Rows : SplitKind.Columns;

    private static TileSpec? Join(SplitKind orientation, IEnumerable<(double Weight, TileSpec? Node)> children)
    {
        var present = children.Where(child => child.Node is not null).Select(child => (Weight: child.Weight > 0 ? child.Weight : 1, Node: child.Node!)).ToList();
        if (present.Count < 2)
            return present.FirstOrDefault().Node;
        var floor = present.Max(child => child.Weight) * SmallestShare;
        return new TileSpec.Split(orientation, present.Select(child => (Math.Max(child.Weight, floor), child.Node)).ToList());
    }

    private static Rect Snap(Rect rect)
    {
        double left = Math.Round(rect.Left), top = Math.Round(rect.Top);
        return new Rect(left, top, Math.Max(1, Math.Round(rect.Right) - left), Math.Max(1, Math.Round(rect.Bottom) - top));
    }
}
