using System.Windows.Controls.Primitives;

namespace sk0ya.Loomo.App.Views;

/// <summary>
/// ブラウザのペインの上の帯（見出し・ツールバー・アドレス欄・ドロップダウン・ブックマークバー）のうち、
/// <see cref="Services.BrowserPaneController"/> が直に触る部品。帯はペインが初めて見えたときに作る（§31.3.1）
/// ——起動の部屋でブラウザが見えていないなら、ShellWindow の <c>InitializeComponent</c> で組み立てずに済む。
/// タブの WebView2 を載せる <c>BrowserContentHost</c> とページ内検索の欄は、見えていなくても復元で使うので帯に含めない。
/// </summary>
internal interface IBrowserPaneChrome
{
    TextBox AddressBox { get; }
    ListBox SuggestList { get; }
    Popup DownloadsPopup { get; }
    Popup LibraryPopup { get; }
    Popup HistoryPopup { get; }
    Popup ExtensionsPopup { get; }
    Popup PasswordsPopup { get; }
    Popup ExtensionPopup { get; }
    Border ExtensionPopupHost { get; }
}

/// <summary>帯の上の操作の受け口（ShellWindow が持つ。帯の View は押されたものをここへ渡すだけ）。
/// 名前と引数は ShellWindow.xaml にあった頃のハンドラのまま。</summary>
internal interface IBrowserPaneChromeHost
{
    // ペインの見出し（どのペインでも同じ扱い）
    void OnPaneHeaderTabDragOver(object sender, DragEventArgs e);
    void OnPaneHeaderTabDrop(object sender, DragEventArgs e);
    void OnPaneTitleMouseDown(object sender, MouseButtonEventArgs e);
    void OnPaneTitleMouseMove(object sender, MouseEventArgs e);
    void OnHidePane(object sender, RoutedEventArgs e);
    void OnDetachBrowserPane(object sender, RoutedEventArgs e);
    void OnTabOverflowClick(object sender, RoutedEventArgs e);
    void OnPaneHeaderTitleMouseDown(object sender, MouseButtonEventArgs e);
    void OnPaneHeaderTitleRightClick(object sender, MouseButtonEventArgs e);
    void OnPaneHeaderCloseTab(object sender, RoutedEventArgs e);
    // ブラウザの操作
    void OnBrowserNewTab(object sender, RoutedEventArgs e);
    void OnBrowserPageErrorsClick(object sender, RoutedEventArgs e);
    void OnBrowserBack(object sender, RoutedEventArgs e);
    void OnBrowserForward(object sender, RoutedEventArgs e);
    void OnBrowserReload(object sender, RoutedEventArgs e);
    void OnBrowserHome(object sender, RoutedEventArgs e);
    void OnBrowserAddressKeyDown(object sender, KeyEventArgs e);
    void OnBrowserAddressTextChanged(object sender, TextChangedEventArgs e);
    void OnBrowserAddressLostFocus(object sender, RoutedEventArgs e);
    void OnBrowserZoomReset(object sender, RoutedEventArgs e);
    void OnBrowserDownloadsToggle(object sender, MouseButtonEventArgs e);
    void OnBrowserLibraryToggle(object sender, MouseButtonEventArgs e);
    void OnBrowserHistoryToggle(object sender, MouseButtonEventArgs e);
    void OnBrowserExtensionsToggle(object sender, MouseButtonEventArgs e);
    void OnBrowserPasswordsToggle(object sender, MouseButtonEventArgs e);
    void OnBrowserImportOpen(object sender, RoutedEventArgs e);
    void OnBrowserBookmarkBarOverflow(object sender, RoutedEventArgs e);
    void OnBrowserBookmarkMenuItemEnter(object sender, MouseEventArgs e);
    void OnBrowserBookmarkMenuItemClick(object sender, RoutedEventArgs e);
}
