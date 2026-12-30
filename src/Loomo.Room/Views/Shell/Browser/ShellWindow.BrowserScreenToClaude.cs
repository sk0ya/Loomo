namespace sk0ya.Loomo.App.Views;

/// <summary>ShellWindow: <see cref="BrowserScreenFeature"/> を組み立てる。</summary>
public partial class ShellWindow {
    private BrowserScreenFeature? _browserScreenFeature;
    private BrowserScreenFeature BrowserScreen => _browserScreenFeature ??= new BrowserScreenFeature((screen, hand) => {
        var markup = new ScreenMarkupWindow(screen, hand);
        markup.FitTo(this);
        markup.ShowDialog();
    }, this, ClaudeInput, _browserSupport, this);
}
