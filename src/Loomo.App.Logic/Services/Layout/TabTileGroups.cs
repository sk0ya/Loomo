namespace sk0ya.Loomo.App.Services;

/// <summary>タイル表示の組が部屋に頼むこと（実体は ShellWindow）。</summary>
internal interface ITabTileGroupsView
{
    /// <summary>そのペインの区画。組を扱う前に、作らずに置いてある中身（起動時のエディタ）があれば作る。</summary>
    PaneSplitView? Views(PaneKind pane);
    PaneArrangementSnapshot CaptureArrangement();
    void ApplyArrangement(PaneArrangementSnapshot arrangement);
    bool IsShown(PaneKind pane);
    void EnsureShown(PaneKind pane);
    void Hide(PaneKind pane);
    /// <summary>選んでいるタブを、そのペインの選んでいる区画へ合わせる。</summary>
    void SyncActive(PaneKind pane);
    /// <summary>組が畳まれて残ったペインへ、落ち着いてから焦点を移す。</summary>
    void FocusLater(PaneKind pane);
}

/// <summary>
/// 種類を混ぜたタイル表示の組（§24.131）。1 つのペインの中の組は <see cref="PaneSplitView"/> が持つが、種類を混ぜた組は複数のペインにまたがり、
/// ペインの置き方も組のうち。組のタブを選べば全部のペインと置き方がそろって組になり、組の外のタブを選べば、並べる前の置き方に戻る。
/// 映している間に置き方を変えたら、それは組の置き方として覚える。
/// </summary>
internal sealed class TabTileGroups(ITabTileGroupsView view)
{
    private static readonly PaneKind[] TabPanes = [PaneKind.Editor, PaneKind.Terminal, PaneKind.Browser];

    private sealed class Group(IEnumerable<PaneKind> panes, PaneArrangementSnapshot? arrangement)
    {
        public List<PaneKind> Panes { get; } = panes.ToList();
        public PaneArrangementSnapshot? Arrangement { get; set; } = arrangement;
    }

    private readonly Dictionary<Guid, Group> _groups = new();
    private PaneArrangementSnapshot? _outside;
    private bool _busy;

    /// <summary>置き方ごと映している組。</summary>
    public Guid? Shown { get; private set; }

    public void Attach(PaneKind pane, PaneSplitView views)
    {
        views.TileSwitched += (from, to) => OnSwitched(pane, from, to);
        views.SharedTileShrunk += tile => OnShrunk(pane, tile);
    }

    /// <summary>新しい組を並べる直前（ペインを動かす前）に呼ぶ。同じタブの入った前の組は解く。</summary>
    /// <returns>組の ID と、置き方も一緒に切り替わる組か。</returns>
    public (Guid Tile, bool Shared) Begin(IReadOnlyList<PaneKind> panes, IReadOnlyList<(PaneKind Pane, Guid Tab)> tabs) => Exclusively(() =>
    {
        // 混ざった組を映している最中に並べ直したときは、見本どおり今の置き方の上に並べる。外の置き方は最初のものを覚えたまま。
        var shared = panes.Count > 1 || Shown is not null;
        if (Shown is { } leaving)
        {
            _groups[leaving].Arrangement = view.CaptureArrangement();
            foreach (var pane in _groups[leaving].Panes.Except(panes))
            {
                view.Views(pane)?.ShowPlain();
                view.SyncActive(pane);
            }
        }
        else if (shared)
            _outside = view.CaptureArrangement();
        foreach (var old in tabs.Select(tab => view.Views(tab.Pane)?.TileOf(tab.Tab)).OfType<Guid>().Distinct().ToList())
        {
            _groups.Remove(old);
            foreach (var pane in TabPanes)
                view.Views(pane)?.DropTile(old, rebuild: !panes.Contains(pane));
        }
        var tile = Guid.NewGuid();
        if (shared)
        {
            _groups[tile] = new Group(panes, null);
            Shown = tile;
        }
        return (tile, shared);
    });

    /// <summary>並んでいるタブの「タイル表示をやめる」。映していればそのタブだけを映し、映していなければ組を解くだけ。</summary>
    /// <returns>画面が変わったか。</returns>
    public bool Untile(PaneKind pane, Guid tab) => Exclusively(() =>
    {
        if (view.Views(pane) is not { } views)
            return false;
        var tile = views.TileOf(tab);
        if (tile is { } hidden && hidden != views.ShownTile)
        {
            Forget(hidden);
            return false;
        }
        if (tile is null && !(views.LeafCount > 1 && views.IsShown(tab)))
            return false;
        views.Untile(tab);
        if (tile is { } shown && _groups.ContainsKey(shown))
        {
            Forget(shown);
            if (Shown == shown)
                ReturnOutside(pane);
        }
        view.SyncActive(pane);
        return true;
    });

    /// <summary>そのタブの入っている組のタブ全部（ほかのペインのぶんも。並べたときのペインの順）。組に入っていなければ空。</summary>
    public IReadOnlyList<(PaneKind Pane, Guid Tab)> MembersWith(PaneKind pane, Guid tab)
    {
        if (view.Views(pane)?.TileOf(tab) is not { } tile)
            return [];
        IEnumerable<PaneKind> panes = _groups.TryGetValue(tile, out var group) ? group.Panes : [pane];
        return panes.SelectMany(member => (view.Views(member)?.TabsOfTile(tile) ?? []).Select(id => (member, id))).ToList();
    }

    /// <summary>映している組からこのタブだけを外す。残りは並んだまま。</summary>
    public void TakeOut(PaneKind pane, Guid tab)
    {
        if (view.Views(pane)?.TakeOut(tab) == true)
            view.SyncActive(pane);
    }

    /// <summary>組に無いペインを出す直前に呼ぶ。組を映している最中なら先に組の外へ出る（そのペインで並びを押しのけない）。</summary>
    public void LeaveFor(PaneKind pane)
    {
        if (_busy || Shown is not { } shown || !TabPanes.Contains(pane) || _groups[shown].Panes.Contains(pane) || view.IsShown(pane))
            return;
        Exclusively(() => { MoveTo(null, null); return true; });
    }

    /// <summary>タブを選んでペインを出す直前に呼ぶ。置き方の付いた組のタブなら、先に組へ切り替える
    /// （後にすると、そのペインを出した後の姿を「組の外の置き方」として覚えてしまう）。組のタブでなければ <see cref="LeaveFor"/> と同じ。</summary>
    public void PrepareFor(PaneKind pane, Guid tab)
    {
        if (_busy)
            return;
        if (view.Views(pane)?.TileOf(tab) is { } tile && _groups.ContainsKey(tile))
        {
            if (tile != Shown)
                Exclusively(() => { MoveTo(null, tile); return true; });
        }
        else
            LeaveFor(pane);
    }

    /// <summary>人が配置そのものを選び直した：組を離れても、並べる前の置き方には戻さない。</summary>
    public void ForgetOutside() => _outside = null;

    private void OnSwitched(PaneKind pane, Guid? from, Guid? to)
    {
        if (_busy)
            return;
        Guid? target = to is { } tile && _groups.ContainsKey(tile) ? tile : null;
        if (target is null && (Shown is null || from != Shown))
            return;   // 置き方の付かない切り替え
        Exclusively(() => { MoveTo(pane, target); return true; });
    }

    /// <param name="initiator">タブが選ばれたペイン（もう切り替わっている）。</param>
    private void MoveTo(PaneKind? initiator, Guid? target)
    {
        var wasShown = initiator is { } asked && view.IsShown(asked);
        var touched = new List<PaneKind>();
        if (Shown is { } leaving)
        {
            _groups[leaving].Arrangement = view.CaptureArrangement();
            foreach (var pane in _groups[leaving].Panes.Where(pane => pane != initiator))
            {
                if (view.Views(pane) is not { } views || views.ShownTile != leaving)
                    continue;
                views.ShowPlain();
                touched.Add(pane);
            }
        }
        else
            _outside = view.CaptureArrangement();

        Shown = target;
        if (target is { } entering)
        {
            var group = _groups[entering];
            foreach (var pane in group.Panes.Where(pane => pane != initiator))
            {
                view.Views(pane)?.ShowTile(entering);
                touched.Add(pane);
            }
            if (group.Arrangement is { } arrangement)
                view.ApplyArrangement(arrangement);
            foreach (var pane in group.Panes.Where(pane => !view.IsShown(pane)).ToList())
                view.EnsureShown(pane);
        }
        else
            ApplyOutside();
        if (wasShown && !view.IsShown(initiator!.Value))
            view.EnsureShown(initiator.Value);
        foreach (var pane in touched.Distinct())
            view.SyncActive(pane);
    }

    private void OnShrunk(PaneKind pane, Guid tile)
    {
        if (_busy || !_groups.TryGetValue(tile, out var group))
            return;
        Exclusively(() =>
        {
            var left = group.Panes.SelectMany(member => (view.Views(member)?.TabsOfTile(tile) ?? []).Select(tab => (Pane: member, Tab: tab))).ToList();
            var shown = Shown == tile;
            if (left.Count > 1)
            {
                if (left.All(entry => entry.Pane != pane))
                {
                    group.Panes.Remove(pane);
                    if (shown && view.IsShown(pane))
                        view.Hide(pane);
                    if (shown)
                        view.FocusLater(left[0].Pane);
                }
                return true;
            }
            if (shown && left.Count == 1)
                view.Views(left[0].Pane)?.Untile(left[0].Tab);
            Forget(tile);
            if (shown)
            {
                ReturnOutside(left.Count == 1 ? left[0].Pane : null);
                if (left.Count == 1)
                {
                    view.SyncActive(left[0].Pane);
                    view.FocusLater(left[0].Pane);
                }
            }
            return true;
        });
    }

    /// <summary>組を解いたあと、並べる前の置き方へ戻す。<paramref name="keep"/> のペインは必ず出しておく。</summary>
    private void ReturnOutside(PaneKind? keep)
    {
        Shown = null;
        ApplyOutside();
        if (keep is { } pane && !view.IsShown(pane))
            view.EnsureShown(pane);
    }

    private void ApplyOutside()
    {
        if (_outside is { } outside)
            view.ApplyArrangement(outside);
        _outside = null;
    }

    private void Forget(Guid tile)
    {
        _groups.Remove(tile);
        foreach (var pane in TabPanes)
        {
            if (view.Views(pane) is not { } views)
                continue;
            var wasShown = views.ShownTile == tile;
            views.DropTile(tile);
            if (wasShown)
                view.SyncActive(pane);
        }
    }

    // ===== 保存と復元 =====

    public TabTileGroupsSnapshot? Capture() => _groups.Count == 0 ? null : new TabTileGroupsSnapshot
    {
        Shown = Shown,
        Outside = _outside,
        Groups = _groups.Select(pair => new TabTileGroupSnapshot {
            Id = pair.Key, Panes = pair.Value.Panes.ToList(), Arrangement = pair.Value.Arrangement
        }).ToList(),
    };

    /// <summary>ワークスペースの組に入れ替える（区画の中身はまだ戻っていない。戻ったら <see cref="Settle"/>）。</summary>
    public void Load(TabTileGroupsSnapshot? snapshot)
    {
        _groups.Clear();
        foreach (var group in snapshot?.Groups ?? [])
            _groups[group.Id] = new Group(group.Panes, group.Arrangement);
        Shown = snapshot?.Shown is { } shown && _groups.ContainsKey(shown) ? shown : null;
        _outside = Shown is null ? null : snapshot?.Outside;
    }

    /// <summary>復元の最後：戻らなかったタブ（閉じたシェルなど）のぶん組を詰め、映している組と区画の食い違いを直す。</summary>
    public void Settle()
    {
        if (_groups.Count == 0)
            return;
        foreach (var (tile, group) in _groups.ToList())
            foreach (var pane in group.Panes.ToList())
                if (view.Views(pane)?.TabsOfTile(tile) is not { Count: > 0 })
                    OnShrunk(pane, tile);
        Exclusively(() =>
        {
            foreach (var pane in TabPanes)
                if (view.Views(pane) is { ShownTile: { } tile } views && _groups.ContainsKey(tile) && tile != Shown)
                {
                    views.ShowPlain();
                    view.SyncActive(pane);
                }
            return true;
        });
    }

    private T Exclusively<T>(Func<T> body)
    {
        var outer = _busy;
        _busy = true;
        try { return body(); }
        finally { _busy = outer; }
    }
}
