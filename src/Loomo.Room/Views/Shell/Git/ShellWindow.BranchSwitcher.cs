namespace sk0ya.Loomo.App.Views;
/// <summary>ブランチ切替ポップアップの開閉。中身（同期帯・絞り込み・一覧・右クリックメニュー）は <see cref="BranchSwitcherView"/> が持つ。
/// 入口は左端の Git パネルのブランチ名（<see cref="GitPanelView.BranchMenuRequestedEvent"/>）と、リポジトリの印の「ブランチを切り替え」。
/// タイトルバーには置かない（2026-12-30）。Git ペインにも置かない——あちらはブランチ一覧が常に見えていて（<see cref="GitSessionView"/> の
/// BranchPanel）、切替も同期もその場でできる。</summary>
public partial class ShellWindow {
    private void HookBranchSwitchers() {
        TrackPopupClose(BranchPopup);
        AddHandler(GitPanelView.BranchMenuRequestedEvent, new RoutedEventHandler((_, e) => ToggleBranchMenu(e.OriginalSource as UIElement)));
    }

    /// <param name="under">この下に開く。無ければ部屋の左上。</param>
    private void ToggleBranchMenu(UIElement? under) {
        (BranchPopup.PlacementTarget, BranchPopup.Placement) = under is null
            ? (this, System.Windows.Controls.Primitives.PlacementMode.Relative) : (under, System.Windows.Controls.Primitives.PlacementMode.Bottom);
        (BranchPopup.HorizontalOffset, BranchPopup.VerticalOffset) = under is null ? (60, 40) : (0, 0);
        TogglePopup(BranchPopup, () => {
            _vm.GitSession.EnsureLoaded();
            BranchSwitcher.PrepareForOpen();
        });
    }

    private BranchSwitcherView? _branchSwitcher;
    /// <summary>ポップアップの中身。閉じたポップアップの中身も起動で組み立てられてしまう（~30ms）ので、初めて開くときに作る。</summary>
    private BranchSwitcherView BranchSwitcher {
        get {
            if (_branchSwitcher is null) {
                _branchSwitcher = new BranchSwitcherView();
                _branchSwitcher.SetBinding(DataContextProperty, new System.Windows.Data.Binding(nameof(ShellViewModel.GitSession)));
                _branchSwitcher.CloseRequested += (_, _) => BranchPopup.IsOpen = false;
                BranchPopup.Child = _branchSwitcher;
            }
            return _branchSwitcher;
        }
    }
}
