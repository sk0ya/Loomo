using sk0ya.Loomo.App.Services;

namespace sk0ya.Loomo.App.Layout;

/// <summary>ドックの画面の側（実体は ShellWindow）。ドックの手順（<see cref="DockModeController"/>）が画面に頼むことだけ。</summary>
public interface IDockRoomView
{
    /// <summary>配置を変える直前（変える前の配置を軌跡へ残す）。</summary>
    void BeginLayoutChange();
    /// <summary>部屋の状態を保存する。</summary>
    void Save();
    /// <summary>そのペインへ焦点を移す。</summary>
    void Focus(PaneKind kind);
    /// <summary>キーボードの焦点があるペイン。</summary>
    PaneKind? FocusedPane { get; }
    /// <summary>現在地を捨てる（見えている面が 1 つも無いとき）。</summary>
    void ForgetFocus();
    /// <summary>ドックの 3 領域と帯を組み直す。</summary>
    void RebuildDock();
    /// <summary>タイル（中央）を組み直す。</summary>
    void RebuildTiles();
    /// <summary>ドックの帯を出す・しまう。</summary>
    void ShowDockBar(bool shown);
    /// <summary>ドックの器を空にする（割り当てと開いている面は保つ）。</summary>
    void ClearDockHosts();
    /// <summary>袖をしまう（袖とドックの領域は同時に成り立たない・§26.3.1）。</summary>
    void CollapseWings();
    /// <summary>ズームを解く。</summary>
    void ClearZoom();
    /// <summary>モードの切り替えボタンと見出しを今の状態へ。</summary>
    void UpdateModeButtons();
    /// <summary>出した＝目に入ったので、そのペインの未確認の印を流す。</summary>
    void MarkSeen(PaneKind kind);
    /// <summary>EditorSupport を描き直す（出したときに中身を合わせる）。</summary>
    void RefreshEditorSupport();
    /// <summary>このワークスペースで使えるペインか。</summary>
    bool IsApplicable(PaneKind kind);
}

/// <summary>
/// ドック（中央はタイル、道具は下と右の領域へ・§26.3）の手順。モードの出入り・面の開閉・置き場所の変更・ワークスペースの復元を、
/// 状態（<see cref="DockLayoutCoordinator"/>）の変更と画面の組み直し・焦点・保存の順で行う。画面には <see cref="IDockRoomView"/> だけで触れる。
/// </summary>
public sealed class DockModeController(DockLayoutCoordinator dock, IDockRoomView view)
{
    public bool IsActive => dock.Active;

    /// <summary>ドックにする。</summary>
    public void Enter()
    {
        if (!dock.Enter())
            return;
        view.ClearZoom();
        dock.DropInapplicable(view.IsApplicable);
        view.CollapseWings();
        view.ShowDockBar(true);
        view.UpdateModeButtons();
        view.RebuildTiles();      // 中央は1枚に、下／右へ割り当てた面はそれぞれの領域へ
        view.RebuildDock();
        if (dock.CenterPane is { } center)
            view.Focus(center);
        view.Save();
    }

    /// <summary>分割（タイル）に戻す。ドックへ出していたペインがタイルへ戻る。</summary>
    public void Exit()
    {
        if (!dock.Exit())
            return;
        view.ClearDockHosts();
        view.UpdateModeButtons();
        view.RebuildTiles();
        view.Save();
    }

    /// <summary>ワークスペース切替のための後始末（保存も再構築もしない）。</summary>
    public void ClearForWorkspaceSwitch()
    {
        if (!dock.Exit())
            return;
        view.ClearDockHosts();
        view.UpdateModeButtons();
    }

    /// <summary>ワークスペース復元の前半：状態だけ入れて器を出す（中身は <see cref="CompleteRestore"/> で組む）。</summary>
    public void PrepareRestore(bool active, DockSnapshot? snapshot)
    {
        ClearForWorkspaceSwitch();
        dock.Restore(active, snapshot);
        if (!active)
            return;
        dock.DropInapplicable(view.IsApplicable);
        view.CollapseWings();   // 分割の部屋から切り替えたときに袖が残らないように
        view.ShowDockBar(true);
        view.UpdateModeButtons();
    }

    /// <summary>ワークスペース復元の後半：器の中身を組む。</summary>
    public void CompleteRestore()
    {
        if (!dock.Active)
            return;
        view.RebuildDock();
        if (dock.IsOpen(PaneKind.EditorSupport))
            view.RefreshEditorSupport();
    }

    /// <summary>帯のアイコン。出ていれば畳み、そうでなければ出して前面へ。3領域とも同じで、開閉のどちらも
    /// <see cref="TryClose"/>／<see cref="Open"/> に通す——閉じる側をここで直接書くと、焦点の受け渡しがこの1経路だけ抜ける。</summary>
    public void Toggle(PaneKind kind)
    {
        if (!dock.Active || TryClose(kind))
            return;
        view.BeginLayoutChange();
        Open(kind, focus: true);
    }

    /// <summary>ドックの領域にその1枚を立てる。<paramref name="focus"/> は焦点を移す側から呼ばれる場合は false
    /// ——向こうがこの後焦点を当てるので、ここで当てると同じ経路を二度回る。</summary>
    public bool Open(PaneKind kind, bool focus)
    {
        if (!dock.Active || !dock.Open(kind))
            return false;
        view.RebuildDock();
        view.MarkSeen(kind);
        if (kind == PaneKind.EditorSupport)
            view.RefreshEditorSupport();
        if (focus)
            view.Focus(kind);
        view.Save();
        return true;
    }

    /// <summary>ペインヘッダーの「—」等からの非表示要求をドックの畳みに読み替える。受けたら true。3領域とも同じで、閉じたぶんは
    /// その場が空くだけ（中央を次の面へ差し替えると、閉じる操作が切り替える操作になり、押した面はいつまでも消えない）。</summary>
    public bool TryClose(PaneKind kind)
    {
        if (!dock.Active || !dock.IsOpen(kind))
            return false;
        view.BeginLayoutChange();
        var wasFocused = view.FocusedPane == kind;
        dock.Close(dock.RegionOf(kind));
        view.RebuildDock();
        if (wasFocused)
            HandOffFocus();
        view.Save();
        return true;
    }

    /// <summary>畳んだ面に「現在地」を残さない。残すと「元居た場所へ戻す」が畳んだはずの面を開き直し、全画面は画面に居ない要素を
    /// 全画面にしようとして落ちる。渡す先は残って見えている面（中央→下→右）で、1つも無ければ現在地ごと捨てる。</summary>
    private void HandOffFocus()
    {
        if (dock.ResolveShownPane(preferred: null) is { } next)
            view.Focus(next);
        else
            view.ForgetFocus();
    }

    /// <summary>ドックでの Ctrl+T 相当：中央に立てる面を順に切り替える（中央を畳んであるなら、まず中央の先頭の面を立て直す）。</summary>
    public void CycleCenter(int direction)
    {
        if (dock.NextInRegion(DockRegion.Center, dock.CenterPane, direction, view.IsApplicable) is { } target)
            Toggle(target);   // 出す側に回るので、焦点もそこで当たる
    }

    /// <summary>選んだタブを並べる（§24.131）：渡した面をそれぞれの領域に立て、右と下の大きさを決める。焦点は動かさない。</summary>
    public void Arrange(IReadOnlyList<(PaneKind Pane, DockRegion Region)> panes, double? rightWidth, double? bottomHeight)
    {
        if (!dock.Active)
            return;
        view.BeginLayoutChange();
        foreach (var (pane, region) in panes)
            if (!dock.Place(pane, region))
                dock.Open(pane);
        if (rightWidth is { } width)
            dock.SetRightWidth(width);
        if (bottomHeight is { } height)
            dock.SetBottomHeight(height);
        view.RebuildDock();
        foreach (var (pane, _) in panes)
            view.MarkSeen(pane);
        view.Save();
    }

    /// <summary>ペインの住む領域を変える（帯とビュー・スイッチャーの右クリックから）。</summary>
    public void Place(PaneKind kind, DockRegion region)
    {
        if (!dock.Active || dock.RegionOf(kind) == region)
            return;
        MoveToRegion(kind, region, reorder: false, before: null);
    }

    /// <summary>帯のアイコンを落とした位置へ：その領域の <paramref name="before"/> の前（null なら末尾）に入れる。
    /// 同じ領域の中なら並べ替えるだけで、面の開閉も焦点も変えない。</summary>
    public void PlaceBefore(PaneKind kind, DockRegion region, PaneKind? before)
    {
        if (!dock.Active)
            return;
        if (dock.RegionOf(kind) != region)
        {
            MoveToRegion(kind, region, reorder: true, before);
            return;
        }
        if (!dock.MoveBefore(kind, before))
            return;
        view.RebuildDock();
        view.Save();
    }

    private void MoveToRegion(PaneKind kind, DockRegion region, bool reorder, PaneKind? before)
    {
        view.BeginLayoutChange();   // 変える *前* の配置キーを捕まえないと軌跡に点が残らない
        dock.Place(kind, region);
        if (reorder)
            dock.MoveBefore(kind, before);
        dock.EnsureCenterPane(view.IsApplicable);   // 中央から出て行ったら次の面を立てる
        view.RebuildDock();
        view.Focus(kind);
        view.Save();
    }
}
