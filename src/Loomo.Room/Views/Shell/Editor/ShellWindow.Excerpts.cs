namespace sk0ya.Loomo.App.Views;

/// <summary>ShellWindow: <see cref="ExcerptTabs"/> を組み立てる。</summary>
public partial class ShellWindow {
    private ExcerptTabs? _excerptTabsFeature;
    private ExcerptTabs ExcerptTabs => _excerptTabsFeature ??= new ExcerptTabs(this, _editor, tab => RoomTrail.RecordTrailEditorTab(tab), () => CreateEditorTab(), tab => BuildEditorControl(tab), _tabs, _vm, _workspace, _editorDocumentEvents, this, this, this);
}
