namespace sk0ya.Loomo.App.Views;

/// <summary>ShellWindow: ブラウザペイン（§21.5・<see cref="BrowserPaneController"/>）を組み立てる。軌跡と切り離した窓は下の <see cref="IBrowserPaneView"/> の実装。</summary>
public partial class ShellWindow : IBrowserPaneView {
    private BrowserPaneController? _browserRoomFeature;
    private BrowserPaneController BrowserRoom => _browserRoomFeature ??= new BrowserPaneController(this, _browser, _tabIcons, _editor, () => _keyboard, BrowserSupport, BrowserScreen, BrowserImport, BrowserPane, BrowserAddressBox, BrowserSuggestList, BrowserDownloadsPopup, BrowserLibraryPopup, BrowserHistoryPopup, BrowserExtensionsPopup, BrowserPasswordsPopup, BrowserExtensionPopup, BrowserExtensionPopupHost, BrowserFindBox, BrowserContentHost, _tabs, _vm, _settings, this, this, this, this, this);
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
}
