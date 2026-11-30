namespace sk0ya.Loomo.App.Views;

/// <summary>ShellWindow: 部屋のタブを最近使った順に巡る（Ctrl+Tab・§24.65・<see cref="RoomTabSwitcher"/>）を組み立てる。</summary>
public partial class ShellWindow {
    private RoomTabSwitcher? _tabSwitcher;
    private RoomTabSwitcher TabSwitcher => _tabSwitcher ??= new RoomTabSwitcher(
        _tabs, _vm.Tabs, _workspace, Palette, entry => OnSidebarTabActivated(this, entry), this);

    /// <summary>タブが前に出たときの知らせを受ける機能をつなぐ（<see cref="RoomTabs.TerminalActivated"/> ほか）。</summary>
    private void HookTabActivation() {
        _tabs.TerminalActivated += tab => {
            TabSwitcher.Touch(TabEntryKind.Terminal, tab.Id);   // Ctrl+Tab の並び（§24.65）
            RoomTrail.RecordTrailTerminalTab(tab);
            ClaudeHooks.RefreshContext();
            RequestTerminalSupportRefresh();
        };
        _tabs.EditorActivated += tab => {
            TabSwitcher.Touch(TabEntryKind.Editor, tab.Id);
            TabShelf.ScheduleShelveOverflow();   // 上限を超えたら古いタブを棚へ（§24.29）
        };
        _tabs.BrowserActivated += tab => {
            TabSwitcher.Touch(TabEntryKind.Browser, tab.Id);
            TabShelf.ScheduleShelveOverflow();
        };
    }

    private void OnTabSwitcherKeyUp(object sender, KeyEventArgs e) {
        if (TabSwitcher.OnKeyUp(e))
            e.Handled = true;
    }
}
