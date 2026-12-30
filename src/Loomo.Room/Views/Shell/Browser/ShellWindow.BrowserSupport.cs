namespace sk0ya.Loomo.App.Views;

/// <summary>ShellWindow: Browser ペインの右側に出すブラウザサポート（§41.1.1・<see cref="BrowserSupportFeature"/>）を組み立てる。
/// 開閉と幅は <see cref="PaneSideLayout"/>。</summary>
public partial class ShellWindow {
    private readonly BrowserSupportViewModel _browserSupport = new();
    private BrowserSupportFeature? _browserSupportFeature;
    private BrowserSupportFeature BrowserSupport => _browserSupportFeature ??= new BrowserSupportFeature(
        _browserSupport, BrowserSide, _vm, _workspace, _git, _terminal, _paneActivity, ClaudeInput, PullRequests,
        TerminalStatus, AzurePullRequests, GitHub, this, this, this, this, this, this);

    private readonly PaneSideViewModel _browserSideModel = new();

    private PaneSide CreateBrowserSide() => new(
        PaneFocusTarget.Viewport(PaneKind.Browser, new Guid("b8c3f0de-41a2-4f6b-8e35-96d7a1c25e14")),
        _browserSideModel, BrowserContentHost, BrowserSide,
        () => PaneFocusElementResolver.FocusFirstFocusable(BrowserSide));

    private void InitializeBrowserSupport() {
        BrowserSide.DataContext = _browserSupport;
        WirePaneSide(SideOf(PaneKind.Browser)!, BrowserSideGrid, BrowserSideSplitter);
        BrowserSupport.Start();
    }
}
