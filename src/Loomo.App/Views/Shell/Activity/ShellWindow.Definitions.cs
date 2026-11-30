namespace sk0ya.Loomo.App.Views;

/// <summary>ShellWindow: <see cref="DefinitionsFeature"/> を組み立てる。</summary>
public partial class ShellWindow {
    private DefinitionsFeature? _definitionsFeature;
    private DefinitionsFeature Definitions => _definitionsFeature ??= new DefinitionsFeature(this);
}
