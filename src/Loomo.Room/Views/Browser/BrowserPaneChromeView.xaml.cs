using System.Windows.Controls.Primitives;

namespace sk0ya.Loomo.App.Views;

/// <summary>ブラウザのペインの上の帯（<see cref="IBrowserPaneChrome"/>）。ペインが初めて見えたときに ShellWindow が作る。
/// 押されたものは <see cref="IBrowserPaneChromeHost"/>（ShellWindow）へそのまま渡す——操作の中身はここに置かない。</summary>
public partial class BrowserPaneChromeView : UserControl, IBrowserPaneChrome
{
    private readonly IBrowserPaneChromeHost _host;

    internal BrowserPaneChromeView(IBrowserPaneChromeHost host)
    {
        _host = host;
        InitializeComponent();
    }

    /// <summary>右側のブラウザサポートの開閉（結ぶのは ShellWindow）。</summary>
    internal ToggleButton SideToggle => BrowserSideToggle;

    TextBox IBrowserPaneChrome.AddressBox => BrowserAddressBox;
    ListBox IBrowserPaneChrome.SuggestList => BrowserSuggestList;
    Popup IBrowserPaneChrome.DownloadsPopup => BrowserDownloadsPopup;
    Popup IBrowserPaneChrome.LibraryPopup => BrowserLibraryPopup;
    Popup IBrowserPaneChrome.HistoryPopup => BrowserHistoryPopup;
    Popup IBrowserPaneChrome.ExtensionsPopup => BrowserExtensionsPopup;
    Popup IBrowserPaneChrome.PasswordsPopup => BrowserPasswordsPopup;
    Popup IBrowserPaneChrome.ExtensionPopup => BrowserExtensionPopup;
    Border IBrowserPaneChrome.ExtensionPopupHost => BrowserExtensionPopupHost;

    /// <summary>幅が足りないときは、ホームと右の 4 つを「⋯」へまとめ、アドレス欄を読める幅に保つ。</summary>
    private void OnToolbarSizeChanged(object sender, SizeChangedEventArgs e)
    {
        var narrow = e.NewSize.Width < (double)FindResource("Fs13") * 30;
        if (narrow == (BrowserMoreButton.Visibility == Visibility.Visible))
            return;
        UIElement[] folded = [BrowserHomeButton, BrowserBookmarksButton, BrowserHistoryButton, BrowserExtensionsButton, BrowserPasswordsButton];
        foreach (var button in folded)
            button.Visibility = narrow ? Visibility.Collapsed : Visibility.Visible;
        BrowserMoreButton.Visibility = narrow ? Visibility.Visible : Visibility.Collapsed;
        // 隠れたボタンの下には出せないので、出す場所も「⋯」へ移す。
        BrowserExtensionsPopup.PlacementTarget = narrow ? BrowserMoreButton : BrowserExtensionsButton;
        BrowserExtensionPopup.PlacementTarget = narrow ? BrowserMoreButton : BrowserExtensionsButton;
        BrowserPasswordsPopup.PlacementTarget = narrow ? BrowserMoreButton : BrowserPasswordsButton;
    }

    private void OnMoreClick(object sender, RoutedEventArgs e)
    {
        var menu = BrowserMoreButton.ContextMenu!;
        menu.PlacementTarget = BrowserMoreButton;
        menu.Placement = PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    private void OnMoreBookmarks(object sender, RoutedEventArgs e) => OpenAfterMenu(BrowserBookmarksButton);
    private void OnMoreHistory(object sender, RoutedEventArgs e) => OpenAfterMenu(BrowserHistoryButton);
    private void OnMoreExtensions(object sender, RoutedEventArgs e) => OpenAfterMenu(BrowserExtensionsButton);
    private void OnMorePasswords(object sender, RoutedEventArgs e) => OpenAfterMenu(BrowserPasswordsButton);

    /// <summary>メニューが閉じてから開く（閉じる途中で開くと、マウスの取り合いですぐ閉じる）。</summary>
    private void OpenAfterMenu(ToggleButton button)
        => Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input, () => button.IsChecked = true);

    private void OnPaneHeaderTabDragOver(object sender, DragEventArgs e) => _host.OnPaneHeaderTabDragOver(sender, e);
    private void OnPaneHeaderTabDrop(object sender, DragEventArgs e) => _host.OnPaneHeaderTabDrop(sender, e);
    private void OnPaneTitleMouseDown(object sender, MouseButtonEventArgs e) => _host.OnPaneTitleMouseDown(sender, e);
    private void OnPaneTitleMouseMove(object sender, MouseEventArgs e) => _host.OnPaneTitleMouseMove(sender, e);
    private void OnHidePane(object sender, RoutedEventArgs e) => _host.OnHidePane(sender, e);
    private void OnDetachBrowserPane(object sender, RoutedEventArgs e) => _host.OnDetachBrowserPane(sender, e);
    private void OnTabOverflowClick(object sender, RoutedEventArgs e) => _host.OnTabOverflowClick(sender, e);
    private void OnPaneHeaderTitleMouseDown(object sender, MouseButtonEventArgs e) => _host.OnPaneHeaderTitleMouseDown(sender, e);
    private void OnPaneHeaderTitleRightClick(object sender, MouseButtonEventArgs e) => _host.OnPaneHeaderTitleRightClick(sender, e);
    private void OnPaneHeaderCloseTab(object sender, RoutedEventArgs e) => _host.OnPaneHeaderCloseTab(sender, e);
    private void OnBrowserNewTab(object sender, RoutedEventArgs e) => _host.OnBrowserNewTab(sender, e);
    private void OnBrowserPageErrorsClick(object sender, RoutedEventArgs e) => _host.OnBrowserPageErrorsClick(sender, e);
    private void OnBrowserBack(object sender, RoutedEventArgs e) => _host.OnBrowserBack(sender, e);
    private void OnBrowserForward(object sender, RoutedEventArgs e) => _host.OnBrowserForward(sender, e);
    private void OnBrowserReload(object sender, RoutedEventArgs e) => _host.OnBrowserReload(sender, e);
    private void OnBrowserHome(object sender, RoutedEventArgs e) => _host.OnBrowserHome(sender, e);
    private void OnBrowserAddressKeyDown(object sender, KeyEventArgs e) => _host.OnBrowserAddressKeyDown(sender, e);
    private void OnBrowserAddressTextChanged(object sender, TextChangedEventArgs e) => _host.OnBrowserAddressTextChanged(sender, e);
    private void OnBrowserAddressLostFocus(object sender, RoutedEventArgs e) => _host.OnBrowserAddressLostFocus(sender, e);
    private void OnBrowserZoomReset(object sender, RoutedEventArgs e) => _host.OnBrowserZoomReset(sender, e);
    private void OnBrowserDownloadsToggle(object sender, MouseButtonEventArgs e) => _host.OnBrowserDownloadsToggle(sender, e);
    private void OnBrowserLibraryToggle(object sender, MouseButtonEventArgs e) => _host.OnBrowserLibraryToggle(sender, e);
    private void OnBrowserHistoryToggle(object sender, MouseButtonEventArgs e) => _host.OnBrowserHistoryToggle(sender, e);
    private void OnBrowserExtensionsToggle(object sender, MouseButtonEventArgs e) => _host.OnBrowserExtensionsToggle(sender, e);
    private void OnBrowserPasswordsToggle(object sender, MouseButtonEventArgs e) => _host.OnBrowserPasswordsToggle(sender, e);
    private void OnBrowserImportOpen(object sender, RoutedEventArgs e) => _host.OnBrowserImportOpen(sender, e);
    private void OnBrowserBookmarkBarOverflow(object sender, RoutedEventArgs e) => _host.OnBrowserBookmarkBarOverflow(sender, e);
    private void OnBrowserBookmarkMenuItemEnter(object sender, MouseEventArgs e) => _host.OnBrowserBookmarkMenuItemEnter(sender, e);
    private void OnBrowserBookmarkMenuItemClick(object sender, RoutedEventArgs e) => _host.OnBrowserBookmarkMenuItemClick(sender, e);
}
