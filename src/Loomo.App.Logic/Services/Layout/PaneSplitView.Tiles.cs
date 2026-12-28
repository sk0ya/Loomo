using System.Windows.Controls;
using sk0ya.Loomo.App.Layout;

namespace sk0ya.Loomo.App.Services;

/// <summary>
/// タイル表示の組（§24.131）。並べたタブはひとまとまりの「組」で、ふだんの面とは別に持つ。組のタブを選ぶと組ごと映り、
/// 組に入っていないタブを選ぶとふだんの面に戻ってそのタブが映る——並びの 1 区画を差し替えることはしない。
/// Ctrl+W v などの分割はふだんの面の側の話で、選んでいる区画の中身が替わる今までどおりの動き。
/// </summary>
internal sealed partial class PaneSplitView
{
    /// <param name="Shared">ほかのペインにも続きのある組か。そのときは、ここに 1 枚しか無くても組のまま（解くのは部屋・<see cref="TabTileGroups"/>）。</param>
    private sealed record Surface(ViewNode Root, ViewLeaf? Focused, bool Shared = false);

    private Guid? _tile;          // いま映している組。null＝ふだんの面
    private bool _tileShared;
    private Surface? _plain;      // 組を映している間の、ふだんの面
    private readonly Dictionary<Guid, Surface> _tiles = new();   // 映していない組
    private Guid? _successor;

    /// <summary>タブを選んで、映す組が替わった（前の組、次の組。null＝ふだんの面）。組み直した後、焦点を移す前に呼ぶ。</summary>
    public event Action<Guid?, Guid?>? TileSwitched;
    /// <summary>ほかのペインにも続きのある組から、タブが 1 つ抜けた。</summary>
    public event Action<Guid>? SharedTileShrunk;

    public Guid? ShownTile => _tile;
    public bool HasTiles => _tile is not null || _tiles.Count > 0;

    /// <summary>そのタブが入っている組（映していない組も含む）。</summary>
    public Guid? TileOf(Guid tabId)
    {
        if (_tile is { } shown && FindLeafByTab(tabId) is not null)
            return shown;
        foreach (var (id, surface) in _tiles)
            if (ViewportTree.Leaves(surface.Root).Any(leaf => leaf.TabId == tabId))
                return id;
        return null;
    }

    /// <summary>組のうち、このペインにあるタブ。</summary>
    public IReadOnlyList<Guid> TabsOfTile(Guid tile)
        => (_tile == tile ? Leaves() : _tiles.TryGetValue(tile, out var surface) ? ViewportTree.Leaves(surface.Root) : [])
            .Select(leaf => leaf.TabId).ToList();

    /// <summary><paramref name="tabIds"/> を <paramref name="spec"/> の形に並べた組を作って映す。そのタブが入っていた前の組は解く。
    /// 焦点は動かさず、最初の区画を現在地にする。</summary>
    public void Arrange(TileSpec spec, IReadOnlyList<Guid> tabIds, Guid tile, bool shared = false)
    {
        var root = BuildSpec(spec);
        foreach (var old in ViewportTree.Leaves(root).Select(leaf => TileOf(leaf.TabId)).OfType<Guid>().Distinct().ToList())
            DropTile(old, rebuild: false);
        Stash();
        Show(new Surface(root, ViewportTree.Leaves(root).FirstOrDefault(), shared), tile);
        Rebuild();

        ViewNode BuildSpec(TileSpec node)
        {
            if (node is TileSpec.Leaf leaf)
                return new ViewLeaf { TabId = tabIds[leaf.Index] };
            var source = (TileSpec.Split)node;
            var split = new ViewSplit { Orientation = source.Orientation };
            foreach (var (weight, child) in source.Children)
            {
                var built = BuildSpec(child);
                built.Weight = weight;
                split.Children.Add(built);
            }
            return split;
        }
    }

    /// <summary>組を映す（ほかのペインで組のタブが選ばれたとき）。</summary>
    public bool ShowTile(Guid tile)
    {
        if (_tile == tile || !_tiles.TryGetValue(tile, out var surface))
            return false;
        Stash();
        Show(surface, tile);
        Rebuild();
        return true;
    }

    /// <summary>ふだんの面に戻す（ほかのペインで組の外のタブが選ばれたとき）。組は残る。</summary>
    public void ShowPlain()
    {
        if (_tile is null)
            return;
        var fallback = _focused?.TabId;
        Stash();
        ShowPlainSurface(fallback);
        Rebuild();
    }

    /// <summary>組を解く。タブは閉じない。映していた組なら、ふだんの面に戻る。</summary>
    public void DropTile(Guid tile, bool rebuild = true)
    {
        if (_tiles.Remove(tile) || _tile != tile)
            return;
        ShowPlainSurface(_focused?.TabId);
        if (rebuild)
            Rebuild();
    }

    /// <summary>映している並びをやめ、<paramref name="tabId"/> だけをペインいっぱいに映す。組なら解く。</summary>
    public void Untile(Guid tabId)
    {
        _plain = null;
        ShowPlainSurface(tabId);
        Rebuild();
    }

    /// <summary>映している組からタブを 1 つ外す。タブは閉じず、ふだんの面で選べるようになる。残りは詰める。</summary>
    public bool TakeOut(Guid tabId)
    {
        if (_tile is not { } tile || FindLeafByTab(tabId) is not { } leaf)
            return false;
        CaptureSizes();
        var shared = _tileShared;
        RemoveShown(leaf);
        _successor = null;   // 閉じたのではない
        if (_root is null)
            ShowPlainSurface(tabId);
        Rebuild();
        if (shared)
            SharedTileShrunk?.Invoke(tile);
        return true;
    }

    /// <summary>閉じたタブが映している並びの 1 枚だったとき、次に選ぶタブ（1 度だけ返す）。</summary>
    public Guid? TakeSuccessor()
    {
        var next = _successor;
        _successor = null;
        return next;
    }

    /// <summary>そのタブを映すべき面（入っている組か、ふだんの面）へ切り替える。替わったら前の組を返す。</summary>
    private bool SwitchSurfaceFor(Guid tabId, out Guid? from)
    {
        from = _tile;
        var to = TileOf(tabId);
        if (to == _tile)
            return false;
        Stash();
        if (to is { } tile)
            Show(_tiles[tile], tile);
        else
            ShowPlainSurface(null);
        return true;
    }

    /// <summary>映している面をしまう（比率も覚える）。</summary>
    private void Stash()
    {
        CaptureSizes();
        var surface = _root is null ? null : new Surface(_root, _focused, _tileShared);
        if (_tile is not { } tile)
            _plain = surface;
        else if (surface is not null)
            _tiles[tile] = surface;
    }

    private void Show(Surface surface, Guid? tile)
    {
        if (tile is { } id)
            _tiles.Remove(id);
        else
            _plain = null;
        _tile = tile;
        _tileShared = surface.Shared;
        _root = surface.Root;
        _focusedLeaf = surface.Focused;
        _previousLeaf = null;
        _treeChanged = true;
    }

    /// <summary>しまってあるふだんの面を出す。無ければ <paramref name="fallback"/> の 1 枚（それも無ければ空）。</summary>
    private void ShowPlainSurface(Guid? fallback)
    {
        if (_plain is { } plain)
        {
            Show(plain, null);
            return;
        }
        _tile = null;
        _tileShared = false;
        _root = _focusedLeaf = fallback is { } id ? new ViewLeaf { TabId = id } : null;
        _previousLeaf = null;
        _treeChanged = true;
    }

    /// <summary>映している組が 1 枚だけになったら組を解き、残った 1 枚をふだんの面に映す。</summary>
    private void DissolveIfLone()
    {
        if (_tile is null || _tileShared || LeafCount > 1)
            return;
        var last = Leaves().FirstOrDefault()?.TabId;
        ShowPlainSurface(last);
        if (last is not { } tab)
            return;
        _focused = FindLeafByTab(tab) ?? _focused ?? Leaves().First();
        _focused!.TabId = tab;
    }

    /// <summary>しまってある面からも、閉じたタブを抜く。</summary>
    private void RemoveFromStashed(Guid tabId)
    {
        if (_plain is { } plain)
            _plain = Without(plain, tabId);
        foreach (var (id, surface) in _tiles.ToList())
        {
            if (Without(surface, tabId) is { } rest && (rest.Shared || ViewportTree.Leaves(rest.Root).Count() > 1))
                _tiles[id] = rest;
            else
                _tiles.Remove(id);
        }

        static Surface? Without(Surface surface, Guid tabId)
        {
            var root = surface.Root;
            foreach (var leaf in ViewportTree.Leaves(root).Where(leaf => leaf.TabId == tabId).ToList())
            {
                if (ViewportTree.Normalize(ViewportTree.Remove(root, leaf)) is not { } rest)
                    return null;
                root = rest;
            }
            var focused = ViewportTree.Leaves(root).Contains(surface.Focused) ? surface.Focused : ViewportTree.Leaves(root).FirstOrDefault();
            return surface with { Root = root, Focused = focused };
        }
    }

    // ===== 保存と復元 =====

    private void CaptureTiles(ViewportNodeSnapshot into)
    {
        var tiles = _tiles.Select(pair => CaptureTile(pair.Key, pair.Value, shown: false)).ToList();
        if (_tile is { } tile && _root is { } root)
            tiles.Add(CaptureTile(tile, new Surface(root, _focused, _tileShared), shown: true));
        if (tiles.Count > 0)
            into.Tiles = tiles;
    }

    private static ViewportNodeSnapshot CaptureTile(Guid id, Surface surface, bool shown)
    {
        var node = CaptureNode(surface.Root, surface.Focused)!;
        node.TileId = id;
        node.IsSharedTile = surface.Shared;
        node.IsShownTile = shown;
        return node;
    }

    private bool RestoreTiles(ViewportNodeSnapshot? snapshot, HashSet<Guid> valid)
    {
        _tiles.Clear();
        (Guid Id, Surface Surface)? shown = null;
        foreach (var node in snapshot?.Tiles ?? [])
        {
            if (node.TileId is not { } id || RestoreSurface(node, valid) is not { } surface
                || (!node.IsSharedTile && ViewportTree.Leaves(surface.Root).Count() < 2))
                continue;
            surface = surface with { Shared = node.IsSharedTile };
            if (node.IsShownTile && shown is null)
                shown = (id, surface);
            else
                _tiles[id] = surface;
        }
        if (shown is { } tile)
        {
            Stash();
            Show(tile.Surface, tile.Id);
        }
        return shown is not null || _tiles.Count > 0;
    }

    private static Surface? RestoreSurface(ViewportNodeSnapshot? snapshot, HashSet<Guid> valid)
    {
        if (ViewportTree.Normalize(RestoreNode(snapshot, valid)) is not { } root)
            return null;
        var leaves = ViewportTree.Leaves(root).ToList();
        return new Surface(root, leaves.FirstOrDefault(leaf => leaf.RestoreFocused) ?? leaves.FirstOrDefault());
    }
}
