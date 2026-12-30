namespace sk0ya.Loomo.App.Views;

/// <summary>ShellWindow: <see cref="EmmetFeature"/> を組み立てる。</summary>
public partial class ShellWindow {
    private EmmetFeature? _emmetEditing;
    private EmmetFeature EmmetEditing => _emmetEditing ??= new EmmetFeature(_tabs, _keybindings, this, this, this);
}
