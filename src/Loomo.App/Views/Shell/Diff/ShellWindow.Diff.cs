namespace sk0ya.Loomo.App.Views;

/// <summary>
/// ShellWindow: 差分の<b>行き先</b>を決める一箇所（設計書 §24.5.2）。「Diff へ送る」「差分を開く」
/// の入口は Git・エディタ・ターミナル・エクスプローラーと部屋のあちこちにあるが、送られてきた
/// <see cref="DiffOpenTarget"/> をどこへ出すかの判断はここだけが持つ。
///
/// <para>Diff ペインが出ていればそのペインへ。<b>隠れているときは別ウィンドウで開く</b>——差分を
/// 見たいだけの一瞬のために、そこに置いてあったペイン（ターミナルやエディタ）を追い出して部屋の
/// 配置を崩すのは対価が大きい。窓なら見終わって閉じれば元の配置がそのまま残る。
/// <b>ドックでは Diff をペインに置かず、常に別ウィンドウ</b>——ドックの中央は1枚なので、差分を
/// 出すと書いていたエディタが押し出される（<see cref="DockLayoutCoordinator.DockOrder"/> にも居ない）。</para>
/// </summary>
public partial class ShellWindow {
    /// <summary>ドック中に比較基準の差分を出した窓のタブ（次の比較基準はこれと差し替える）。</summary>
    private DetachedItem? _compareBaseDiffItem;

    /// <summary>直前に Claude が章つき（§15.4.4）で出した窓のタブと、その範囲。</summary>
    private (DetachedItem Item, DiffOpenTarget.CommitScope Target)? _chapteredDiff;

    /// <summary>差分を見せる。ペインが出ていなければ別ウィンドウで開く（このクラスの主役）。
    /// <paramref name="takeFocus"/> が false なら焦点は動かさない（Claude が MCP で置くとき・§43.6 D）。窓は見える所へ出すが
    /// アクティブにしない。ペインへ出すときも Diff へ焦点を移さない。</summary>
    private void ShowDiff(DiffOpenTarget target, bool takeFocus = true) {
        // 比較基準の差分だけは<b>別ウィンドウに逃がさない</b>。基準は Git パネル・Diff ペインと共有する
        // 1つの状態（GitCompareBaseViewModel）なので、窓のタブとして何枚も開くと、新しく開いた比較が
        // 前のタブの中身まで書き換え、タブ名だけが古い相手のまま残る。出し先を1つにすれば食い違わない。
        // ただしドックでは Diff ペインを出せない（DockOrder に居ない）ので、ペインへ送ると何も見えないまま
        // 終わる。そこで窓へ出すが、<b>比較基準のタブは1枚だけ</b>にして前のタブと差し替える。
        if (target is DiffOpenTarget.CompareBase && _dockActive) {
            var item = CreateDiffSpinoffItem(target);
            Detached.Replace(_compareBaseDiffItem, item, takeFocus);
            _compareBaseDiffItem = item;
            return;
        }
        if (target is DiffOpenTarget.CompareBase) {
            _ = _vm.DiffSession.ShowAsync(target);
            EnsurePaneVisibleOrSwapTopLeft(PaneKind.Diff);
            if (takeFocus)
                FocusPane(PaneKind.Diff);
            return;
        }
        // 窓へ逃がすのは、ドック中か、分割でペインが配置から消えているとき
        // （出ていれば EnsurePaneVisibleOrSwapTopLeft がそのまま前に出す）。
        if (!_dockActive && IsPaneMaterialized(PaneKind.Diff)) {
            _ = _vm.DiffSession.ShowAsync(target);
            EnsurePaneVisibleOrSwapTopLeft(PaneKind.Diff);
            if (takeFocus)
                FocusPane(PaneKind.Diff);
            return;
        }
        // Claude が同じ範囲の章を付け直した（漏れを入れ直した）ら、前のタブと差し替える——古い章のタブを残さない。
        if (target is DiffOpenTarget.CommitScope { Chapters.Count: > 0 } chaptered) {
            var item = CreateDiffSpinoffItem(target);
            Detached.Replace(_chapteredDiff is { } last && last.Target.IsSameRangeAs(chaptered) ? last.Item : null, item, takeFocus);
            _chapteredDiff = (item, chaptered);
            return;
        }
        Detached.Detach(CreateDiffSpinoffItem(target), takeFocus);
    }

    /// <summary>差分をペイン外の窓で開く。行き先は他の切り離しと同じ <see cref="DetachedWindowManager.Detach"/>
    /// ——切り離しウィンドウが既に出ていればそこのタブとして足す。差分は溜めて見比べる物なので前のを
    /// 上書きはしないが、送るたびに窓が増えると画面が埋まる。</summary>
    private void ShowDiffInDetachedWindow(DiffOpenTarget target)
        => Detached.Detach(CreateDiffSpinoffItem(target));

    /// <summary>切り離した窓の VM へ差分を出す。作業ツリーの差分だけは<b>追従させる</b>
    /// （ペインと同じで、ステージや編集のたびに窓の中身が古くなるため）。コミットの差分は動かない。</summary>
    private static Task ShowDiffInWindowAsync(DiffSessionViewModel vm, DiffOpenTarget target) {
        if (target is DiffOpenTarget.WorkingTreeFile or DiffOpenTarget.CompareBase)
            vm.StartLiveTracking();
        return vm.ShowAsync(target);
    }
}
