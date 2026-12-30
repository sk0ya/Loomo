namespace sk0ya.Loomo.App.Views;

/// <summary>ShellWindow: ブラウザサポートペイン（§41・<see cref="BrowserSupportFeature"/>）を組み立てる。ペインの DataContext を付けるのはここ。</summary>
public partial class ShellWindow {
    private readonly BrowserSupportViewModel _browserSupport = new();
    private BrowserSupportFeature? _browserSupportFeature;
    private BrowserSupportFeature BrowserSupport => _browserSupportFeature ??= new BrowserSupportFeature(
        _browserSupport, BrowserSupportPane, _vm, _workspace, _git, _terminal, _paneActivity, ClaudeInput, PullRequests,
        TerminalStatus, AzurePullRequests, GitHub, this, this, this, this, this, this);

    private void InitializeBrowserSupport() {
        BrowserSupportPane.DataContext = _browserSupport;
        BrowserSupportPaneHost.DataContext = _browserSupport;
        BrowserSupport.Start();
    }
}
