namespace sk0ya.Loomo.App.Views;

/// <summary>ShellWindow: <see cref="SemanticSelectionFeature"/> を組み立てる。</summary>
public partial class ShellWindow {
    private SemanticSelectionFeature? _semanticSelection;
    private SemanticSelectionFeature SemanticSelection => _semanticSelection ??= new SemanticSelectionFeature(_tabs, _keybindings, this, this, this);
}
