using sk0ya.Loomo.App.Services;

namespace sk0ya.Loomo.App.Layout;

/// <summary>タイル（分割表示）の画面の側（実体は ShellWindow）。タイルの手順（<see cref="TileLayoutController"/>）が画面に頼むことだけ。</summary>
public interface ITileRoomView
{
    /// <summary>配置を変える直前（変える前の配置を軌跡へ残す）。</summary>
    void BeginLayoutChange();
    /// <summary>いまの見た目の幅・高さを木へ書き戻す（変える前に。でないと手で動かした仕切りが戻る）。</summary>
    void CaptureSizes();
    /// <summary>タイルを組み直す。</summary>
    void RebuildTiles();
    /// <summary>部屋の状態を保存する。</summary>
    void Save();
    /// <summary>そのペインへ焦点を移す。</summary>
    void Focus(PaneKind kind);
    /// <summary>キーボードの焦点があるペイン。</summary>
    PaneKind? FocusedPane { get; }
    /// <summary>現在地を捨てる（起点が消えたので、次のナビゲーションは見えているペインから選び直す）。</summary>
    void ForgetFocus();
    /// <summary>ズームを解く。</summary>
    void ClearZoom();
    /// <summary>EditorSupport を描き直す（出したときに中身を合わせる）。</summary>
    void RefreshEditorSupport();
    /// <summary>配置が保存した配置と違うものになった（見出しの「（未保存）」を出す）。</summary>
    void LayoutBecameUnsaved();
    /// <summary>画面の上でいちばん左上に見えているペイン（「メインに出す」の相手）。</summary>
    PaneKind? TopLeftPane();
    /// <summary>ドックの最中か（タイルの木を変えても画面は変わらない）。</summary>
    bool IsDockActive { get; }
}

/// <summary>
/// タイル（分割表示）の手順。ペインを出す・しまう・動かす・置く・配置全体を変える（§24.84）を、状態（<see cref="PaneLayoutCoordinator"/>・
/// <see cref="SavedLayoutSet"/>）の変更と画面の組み直し・焦点・保存の順で行う。どこへ出すかの判断は <see cref="PanePlacementPolicy"/>。
/// 画面には <see cref="ITileRoomView"/> だけで触れる。
/// </summary>
/// <param name="enabledSessions">有効なペイン（袖に並ぶもの・タイルに出たものは有効になる）。</param>
public sealed class TileLayoutController(
    PaneLayoutCoordinator layout,
    SavedLayoutSet savedLayouts,
    Func<ISet<PaneKind>> enabledSessions,
    LoomoSettings settings,
    ITileRoomView view)
{
    public bool IsVisible(PaneKind kind) => layout.Find(kind) is { Hidden: false };

    public int VisibleCount => layout.Leaves().Count(l => !l.Hidden);

    /// <summary>「サブ」を並べる向き（設定）。</summary>
    public SplitKind SubAxis
        => settings.PaneSubDirection == PaneSubDirection.Vertical ? SplitKind.Rows : SplitKind.Columns;

    /// <summary>メイン（左上の可視ペイン）と、設定の並べ方に沿ったサブ。サブがまだ無ければ <c>Sub</c> は null。</summary>
    public (PaneKind? Main, PaneKind? Sub) MainAndSub()
    {
        var (main, sub) = PaneLayoutTree.MainAndSub(layout.Root, SubAxis);
        return (main?.Kind ?? layout.Leaves().FirstOrDefault(l => !l.Hidden)?.Kind, sub?.Kind);
    }

    /// <summary>手で配置を変えた（保存した配置と違うものになった）。</summary>
    public void MarkDirty()
    {
        if (savedLayouts.MarkDirty())
            view.LayoutBecameUnsaved();
    }

    /// <summary>ペインを出す・しまう。出すペインは有効にする。最後の 1 枚はしまわない。</summary>
    public void SetVisible(PaneKind kind, bool visible)
    {
        var currentlyVisible = IsVisible(kind);
        if (visible)
            enabledSessions().Add(kind);
        if (currentlyVisible == visible)
            return;
        if (!visible && VisibleCount <= 1)
            return;
        view.CaptureSizes();
        layout.SetVisibleEverywhere(kind, visible);
        if (!visible && view.FocusedPane == kind)
            view.ForgetFocus();
        if (kind == PaneKind.EditorSupport && visible)
            view.RefreshEditorSupport();
        view.ClearZoom();   // 表示構成が変わるのでズームは解除する
        MarkDirty();
        view.RebuildTiles();
        view.Save();
    }

    /// <summary>ペインを別のペインの隣（上下左右）へ動かす。</summary>
    public void Move(PaneKind source, PaneKind target, DropZone zone, bool span = false)
    {
        if (source == target || layout.Find(source) is null || layout.Find(target) is null)
            return;
        view.BeginLayoutChange();
        view.CaptureSizes();
        layout.MoveEverywhere(source, target, zone, span);
        MarkDirty();
        view.RebuildTiles();
        view.Save();
    }

    /// <summary>ペインの配置全体を回す・裏返す・縦横を入れ替える・中身を巡回させる（§24.84）。分割表示のときだけ効く——ドックでは
    /// 木を変えても画面は変わらない（黙って木だけ変えると、分割へ戻したときに知らない配置が出てくる）。変えたら true。</summary>
    public bool Transform(Func<PaneNode, PaneNode> transform)
    {
        if (view.IsDockActive || layout.Root is null)
            return false;
        view.BeginLayoutChange();
        view.CaptureSizes();
        layout.TransformEverywhere(transform);
        MarkDirty();
        view.RebuildTiles();
        view.Save();
        return true;
    }

    /// <summary>袖（またはどこか）のペインを、<paramref name="target"/> の位置（中央＝入れ替え）か隣へ置き、焦点を当てる。</summary>
    public void Place(PaneKind dragged, PaneKind target, bool center, DropZone? zone, bool span = false)
    {
        if (dragged == target || layout.Find(target) is null)
            return;
        view.BeginLayoutChange();
        view.CaptureSizes();
        enabledSessions().Add(dragged);   // タイルに出る＝有効
        layout.PlaceEverywhere(dragged, target, center, zone, span);
        MarkDirty();
        view.RebuildTiles();
        view.Focus(dragged);
        view.Save();
    }

    /// <summary>設定の開き方（メインに出す・サブに出す・巡回）に沿って、ペインを出す。</summary>
    public void PlaceByBehavior(PaneKind target)
    {
        var behavior = settings.PaneOpenBehavior;
        var targetVisible = IsVisible(target);
        var topLeft = behavior is PaneOpenBehavior.Sub or PaneOpenBehavior.Loop ? null : view.TopLeftPane();
        PaneKind? main = null, sub = null;
        if (behavior is PaneOpenBehavior.Sub or PaneOpenBehavior.Loop && !targetVisible)
            (main, sub) = MainAndSub();
        Apply(PanePlacementPolicy.Resolve(behavior, target, targetVisible, topLeft, main, sub, view.FocusedPane, SubAxis));
    }

    /// <summary>左上（メイン）のペインと入れ替えて出す。</summary>
    public void SwapIntoTopLeft(PaneKind target)
        => Apply(PanePlacementPolicy.Resolve(
            PaneOpenBehavior.Main, target, IsVisible(target), view.TopLeftPane(), null, null, view.FocusedPane, SubAxis));

    private void Apply(IReadOnlyList<PanePlacementStep> plan)
    {
        foreach (var step in plan)
        {
            if (step.MakesVisible)
                SetVisible(step.Pane, true);
            else if (step.RelativeTo is { } relativeTo)
                Place(step.Pane, relativeTo, step.Center, step.Zone);
        }
    }
}
