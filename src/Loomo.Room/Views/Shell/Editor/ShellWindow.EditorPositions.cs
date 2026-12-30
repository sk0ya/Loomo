namespace sk0ya.Loomo.App.Views;

/// <summary>ShellWindow: <see cref="EditorPositionsFeature"/> を組み立てる。</summary>
public partial class ShellWindow {
    private EditorPositionsFeature? _editorPositionsFeature;
    private EditorPositionsFeature EditorPositions => _editorPositionsFeature ??= new EditorPositionsFeature(_tabs, EditWait);
}
