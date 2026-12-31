namespace sk0ya.Loomo.App.Views;

/// <summary>ShellWindow: URL・本文を新しいタブで開く（部屋の窓口 IRoomBrowser・IRoomEditors の実体）。</summary>
public partial class ShellWindow {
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