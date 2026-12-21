namespace sk0ya.Loomo.App.Views;

/// <summary>
/// ShellWindow: .http のリクエスト（§24.30）の配線。中身は <see cref="HttpRequestsFeature"/>（送受信は <see cref="HttpEditorSupport"/>）。
/// </summary>
public partial class ShellWindow {
    private HttpRequestsFeature? _httpRequests;

    private HttpRequestsFeature HttpRequests => _httpRequests ??= new HttpRequestsFeature(
        _editorSupports.Resolve("request.http") as HttpEditorSupport, this, this, this, this, this);

    private async Task OpenUrlInNewBrowserTabAsync(string url) {
        EnsurePaneVisibleOrSwapTopLeft(PaneKind.Browser);
        var tab = await BrowserRoom.CreateBrowserTabAsync(url);
        BrowserRoom.ActivateBrowserTab(tab.Id);
    }

    /// <summary>本文を名前の無い新しいタブで開く（言語は本文から決まる・§24.28）。</summary>
    private void OpenTextInNewEditorTab(string text) {
        EnsurePaneVisibleOrSwapTopLeft(PaneKind.Editor);
        OnEditorNewTab(this, new RoutedEventArgs());
        _activeEditorTab?.Control.SetText(text);
    }
}