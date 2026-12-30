namespace sk0ya.Loomo.App.Views;

/// <summary>ShellWindow: 外で書き換わったファイル（§24.57・<see cref="ExternalFileChangesFeature"/>）を組み立てる。</summary>
public partial class ShellWindow {
    private ExternalFileChangesFeature? _externalFileChanges;
    private ExternalFileChangesFeature ExternalFileChanges => _externalFileChanges ??= new ExternalFileChangesFeature(
        _vm, _editorDocumentEvents, () => _detached, this, this, this, this, this);
}
