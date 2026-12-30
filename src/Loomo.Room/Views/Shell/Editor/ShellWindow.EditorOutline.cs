namespace sk0ya.Loomo.App.Views;

/// <summary>ShellWindow: <see cref="EditorOutlineFeature"/> を組み立てる。</summary>
public partial class ShellWindow {
    private EditorOutlineFeature? _editorOutlineFeature;
    private EditorOutlineFeature EditorOutline => _editorOutlineFeature ??= new EditorOutlineFeature(EditorOutlineToggle, EditorOutlineHost, EditorOutlineEmpty, EditorOutlineList, _tabs, _vm, _settings, this);
    private void OnToggleEditorOutline(object sender, RoutedEventArgs e) => EditorOutline.OnToggleEditorOutline(sender, e);
    private void OnEditorOutlineClick(object sender, MouseButtonEventArgs e) => EditorOutline.OnEditorOutlineClick(sender, e);
}
