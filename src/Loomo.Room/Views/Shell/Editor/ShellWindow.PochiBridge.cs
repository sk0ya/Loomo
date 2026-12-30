namespace sk0ya.Loomo.App.Views;

/// <summary>ShellWindow: <see cref="PochiBridgeFeature"/> を組み立てる。</summary>
public partial class ShellWindow {
    private PochiBridgeFeature? _pochiBridgeFeature;
    private PochiBridgeFeature PochiBridge => _pochiBridgeFeature ??= new PochiBridgeFeature(_editorSupport, _editorSupports);
}
