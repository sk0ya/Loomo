namespace sk0ya.Loomo.App.Views;

/// <summary>ShellWindow: エディタの場所の履歴（<see cref="EditorLocationHistoryFeature"/>）を組み立てる。</summary>
public partial class ShellWindow {
    private sk0ya.Loomo.Core.Abstractions.IWorkspaceSearchService? _workspaceSearch;
    private EditorLocationHistoryFeature? _locations;
    private EditorLocationHistoryFeature Locations => _locations ??= new EditorLocationHistoryFeature(
        _vm, _workspace, _workspaceSearch, Palette, this, this, this, this);
}
