namespace sk0ya.Loomo.App.Views;

/// <summary>ShellWindow: <see cref="BrowserImportFeature"/> を組み立てる。</summary>
public partial class ShellWindow {
    private BrowserImportFeature? _browserImportFeature;
    private BrowserImportFeature BrowserImport => _browserImportFeature ??= new BrowserImportFeature(_vm, this);
}
