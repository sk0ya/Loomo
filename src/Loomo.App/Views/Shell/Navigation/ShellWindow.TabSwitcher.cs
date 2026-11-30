namespace sk0ya.Loomo.App.Views;

/// <summary>ShellWindow: 部屋のタブを最近使った順に巡る（Ctrl+Tab・§24.65・<see cref="RoomTabSwitcher"/>）を組み立てる。</summary>
public partial class ShellWindow {
    private RoomTabSwitcher? _tabSwitcher;
    private RoomTabSwitcher TabSwitcher => _tabSwitcher ??= new RoomTabSwitcher(
        _tabs, _vm.Tabs, _workspace, Palette, entry => OnSidebarTabActivated(this, entry), this);

    private void OnTabSwitcherKeyUp(object sender, KeyEventArgs e) {
        if (TabSwitcher.OnKeyUp(e))
            e.Handled = true;
    }
}
