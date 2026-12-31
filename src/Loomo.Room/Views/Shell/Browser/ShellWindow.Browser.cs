namespace sk0ya.Loomo.App.Views;

/// <summary>ShellWindow: ブラウザペイン（§21.5・<see cref="BrowserPaneController"/>）を組み立てる。軌跡と切り離した窓は下の <see cref="IBrowserPaneView"/> の実装。</summary>
public partial class ShellWindow : IBrowserPaneView, IBrowserPaneChromeHost {
    private BrowserPaneController? _browserRoomFeature;
    private BrowserPaneController BrowserRoom => _browserRoomFeature ??= CreateBrowserRoom();
    private BrowserPaneController CreateBrowserRoom() {
        var browser = new BrowserPaneController(this, _browser, _tabIcons, _editor, () => _keyboard, TerminalStatus, this, BrowserSupport, BrowserScreen, BrowserImport, BrowserPane, () => PaneContent<BrowserPaneChromeView>(BrowserChromeHost), BrowserFindBox, BrowserContentHost, _tabs, _vm, _settings, this, this, this, this, this);
        // 新しいタブの一覧は、初めて出すときに作ってページの上へ重ねる。
        LocalServerListView? list = null;
        var model = browser.StartPage.Model;
        model.PropertyChanged += (_, _) => {
            if (list is null) {
                if (!model.IsShown)
                    return;
                BrowserSideGrid.Children.Add(list = new LocalServerListView(model));
            }
            list.Visibility = model.IsShown ? Visibility.Visible : Visibility.Collapsed;
        };
        return browser;
    }
    private void OnBrowserBack(object sender, RoutedEventArgs e) => BrowserRoom.OnBrowserBack(sender, e);
    private void OnBrowserForward(object sender, RoutedEventArgs e) => BrowserRoom.OnBrowserForward(sender, e);
    private void OnBrowserReload(object sender, RoutedEventArgs e) => BrowserRoom.OnBrowserReload(sender, e);
    private void OnBrowserNewTab(object sender, RoutedEventArgs e) => BrowserRoom.OnBrowserNewTab(sender, e);
    private void OnBrowserPageErrorsClick(object sender, RoutedEventArgs e) => BrowserRoom.OnBrowserPageErrorsClick(sender, e);
    private void OnBrowserDownloadsToggle(object sender, MouseButtonEventArgs e) => BrowserRoom.OnBrowserDownloadsToggle(sender, e);
    private void OnBrowserLibraryToggle(object sender, MouseButtonEventArgs e) => BrowserRoom.OnBrowserLibraryToggle(sender, e);
    private void OnBrowserHistoryToggle(object sender, MouseButtonEventArgs e) => BrowserRoom.OnBrowserHistoryToggle(sender, e);
    private void OnBrowserExtensionsToggle(object sender, MouseButtonEventArgs e) => BrowserRoom.OnBrowserExtensionsToggle(sender, e);
    private void OnBrowserPasswordsToggle(object sender, MouseButtonEventArgs e) => BrowserRoom.OnBrowserPasswordsToggle(sender, e);
    private void OnBrowserBookmarkBarOverflow(object sender, RoutedEventArgs e) => BrowserRoom.OnBrowserBookmarkBarOverflow(sender, e);
    private void OnBrowserBookmarkMenuItemEnter(object sender, MouseEventArgs e) => BrowserRoom.OnBrowserBookmarkMenuItemEnter(sender, e);
    private void OnBrowserBookmarkMenuItemClick(object sender, RoutedEventArgs e) => BrowserRoom.OnBrowserBookmarkMenuItemClick(sender, e);
    private void OnBrowserImportOpen(object sender, RoutedEventArgs e) => BrowserRoom.OnBrowserImportOpen(sender, e);
    private void OnBrowserAddressTextChanged(object sender, TextChangedEventArgs e) => BrowserRoom.OnBrowserAddressTextChanged(sender, e);
    private void OnBrowserAddressKeyDown(object sender, KeyEventArgs e) => BrowserRoom.OnBrowserAddressKeyDown(sender, e);
    private void OnBrowserAddressLostFocus(object sender, RoutedEventArgs e) => BrowserRoom.OnBrowserAddressLostFocus(sender, e);
    private void OnBrowserHome(object sender, RoutedEventArgs e) => BrowserRoom.OnBrowserHome(sender, e);
    private void OnBrowserZoomReset(object sender, RoutedEventArgs e) => BrowserRoom.OnBrowserZoomReset(sender, e);
    private void OnBrowserFindClose(object sender, RoutedEventArgs e) => BrowserRoom.OnBrowserFindClose(sender, e);
    private void OnBrowserFindKeyDown(object sender, KeyEventArgs e) => BrowserRoom.OnBrowserFindKeyDown(sender, e);

    void IBrowserPaneView.RecordTrail(string? url, string? title, string? redirectFrom) => RoomTrail.RecordTrailBrowser(url, title, redirectFrom);
    void IBrowserPaneView.OpenUrlInDetachedWindow(string url) => OpenUrlInDetachedWindow(url);
    // ── 上の帯（BrowserPaneChromeView）から渡ってくる操作。中身は ShellWindow.xaml にあった頃と同じハンドラ ──
    void IBrowserPaneChromeHost.OnPaneHeaderTabDragOver(object sender, DragEventArgs e) => OnPaneHeaderTabDragOver(sender, e);
    void IBrowserPaneChromeHost.OnPaneHeaderTabDrop(object sender, DragEventArgs e) => OnPaneHeaderTabDrop(sender, e);
    void IBrowserPaneChromeHost.OnPaneTitleMouseDown(object sender, MouseButtonEventArgs e) => OnPaneTitleMouseDown(sender, e);
    void IBrowserPaneChromeHost.OnPaneTitleMouseMove(object sender, MouseEventArgs e) => OnPaneTitleMouseMove(sender, e);
    void IBrowserPaneChromeHost.OnHidePane(object sender, RoutedEventArgs e) => OnHidePane(sender, e);
    void IBrowserPaneChromeHost.OnDetachBrowserPane(object sender, RoutedEventArgs e) => OnDetachBrowserPane(sender, e);
    void IBrowserPaneChromeHost.OnTabOverflowClick(object sender, RoutedEventArgs e) => OnTabOverflowClick(sender, e);
    void IBrowserPaneChromeHost.OnPaneHeaderTitleMouseDown(object sender, MouseButtonEventArgs e) => OnPaneHeaderTitleMouseDown(sender, e);
    void IBrowserPaneChromeHost.OnPaneHeaderTitleRightClick(object sender, MouseButtonEventArgs e) => OnPaneHeaderTitleRightClick(sender, e);
    void IBrowserPaneChromeHost.OnPaneHeaderCloseTab(object sender, RoutedEventArgs e) => OnPaneHeaderCloseTab(sender, e);
    void IBrowserPaneChromeHost.OnBrowserNewTab(object sender, RoutedEventArgs e) => OnBrowserNewTab(sender, e);
    void IBrowserPaneChromeHost.OnBrowserPageErrorsClick(object sender, RoutedEventArgs e) => OnBrowserPageErrorsClick(sender, e);
    void IBrowserPaneChromeHost.OnBrowserBack(object sender, RoutedEventArgs e) => OnBrowserBack(sender, e);
    void IBrowserPaneChromeHost.OnBrowserForward(object sender, RoutedEventArgs e) => OnBrowserForward(sender, e);
    void IBrowserPaneChromeHost.OnBrowserReload(object sender, RoutedEventArgs e) => OnBrowserReload(sender, e);
    void IBrowserPaneChromeHost.OnBrowserHome(object sender, RoutedEventArgs e) => OnBrowserHome(sender, e);
    void IBrowserPaneChromeHost.OnBrowserAddressKeyDown(object sender, KeyEventArgs e) => OnBrowserAddressKeyDown(sender, e);
    void IBrowserPaneChromeHost.OnBrowserAddressTextChanged(object sender, TextChangedEventArgs e) => OnBrowserAddressTextChanged(sender, e);
    void IBrowserPaneChromeHost.OnBrowserAddressLostFocus(object sender, RoutedEventArgs e) => OnBrowserAddressLostFocus(sender, e);
    void IBrowserPaneChromeHost.OnBrowserZoomReset(object sender, RoutedEventArgs e) => OnBrowserZoomReset(sender, e);
    void IBrowserPaneChromeHost.OnBrowserDownloadsToggle(object sender, MouseButtonEventArgs e) => OnBrowserDownloadsToggle(sender, e);
    void IBrowserPaneChromeHost.OnBrowserLibraryToggle(object sender, MouseButtonEventArgs e) => OnBrowserLibraryToggle(sender, e);
    void IBrowserPaneChromeHost.OnBrowserHistoryToggle(object sender, MouseButtonEventArgs e) => OnBrowserHistoryToggle(sender, e);
    void IBrowserPaneChromeHost.OnBrowserExtensionsToggle(object sender, MouseButtonEventArgs e) => OnBrowserExtensionsToggle(sender, e);
    void IBrowserPaneChromeHost.OnBrowserPasswordsToggle(object sender, MouseButtonEventArgs e) => OnBrowserPasswordsToggle(sender, e);
    void IBrowserPaneChromeHost.OnBrowserImportOpen(object sender, RoutedEventArgs e) => OnBrowserImportOpen(sender, e);
    void IBrowserPaneChromeHost.OnBrowserBookmarkBarOverflow(object sender, RoutedEventArgs e) => OnBrowserBookmarkBarOverflow(sender, e);
    void IBrowserPaneChromeHost.OnBrowserBookmarkMenuItemEnter(object sender, MouseEventArgs e) => OnBrowserBookmarkMenuItemEnter(sender, e);
    void IBrowserPaneChromeHost.OnBrowserBookmarkMenuItemClick(object sender, RoutedEventArgs e) => OnBrowserBookmarkMenuItemClick(sender, e);
}
