using System.Text.Json.Nodes;

namespace sk0ya.Loomo.App.Views;

/// <summary>
/// ShellWindow: 部屋の窓口（<see cref="IRoomEditors"/>・<see cref="IRoomDiff"/>）の実装。機能のクラス（Loomo.App.Logic）は
/// ShellWindow を知らず、ここを通してだけタブや Diff に触れる。中身は既存のメソッドへそのまま渡す。
/// </summary>
public partial class ShellWindow : IRoomEditors, IRoomDiff, IRoomViewers, IRoomWindow, IRoomPalette, IRoomStatus, IRoomTerminals, IRoomPanes, IRoomBrowser, IRoomEditorSupport {
    IReadOnlyList<EditorTab> IRoomEditors.Tabs => _editorTabs;
    EditorTab? IRoomEditors.ActiveTab => _activeEditorTab;
    EditorTab? IRoomEditors.FindTab(string path) => FindEditorTabByPath(path);
    Task IRoomEditors.OpenFileAsync(string path) => OpenFileInNewEditorTabAsync(path);
    Task IRoomEditors.OpenAtAsync(string path, int line, int column, bool alignTop) => OpenPathInEditorAsync(path, line, column, alignTop);
    void IRoomEditors.Activate(EditorTab tab) => SetActiveEditorTab(tab);
    void IRoomEditors.OpenUntitled(string text) => OpenTextInNewEditorTab(text);
    async Task IRoomEditors.OpenCopyAsync(string fileName, string content) {
        EnsurePaneVisibleOrSwapTopLeft(PaneKind.Editor);
        await _editor.OpenDocumentAsync(new EditorDocument { FileName = fileName, Content = content, OnSaved = _ => { } });
    }
    Task<bool> IRoomEditors.ReloadFromDiskAsync(IReadOnlyList<string> paths) => ReloadEditorTabsFromDiskAsync(paths);
    Task IRoomEditors.SaveAsync(EditorTab tab) => _editor.SaveFileAsync(tab.Control);

    void IRoomDiff.Show(DiffOpenTarget target, bool takeFocus) => ShowDiff(target, takeFocus);

    void IRoomViewers.Emit(string name, JsonNode? data, string requiredApi) => EmitToViewers(name, data, requiredApi);

    Window IRoomWindow.Window => this;
    bool IRoomWindow.IsActive => IsActive;
    void IRoomWindow.FlashUntilForeground() => FlashTaskbarUntilForeground();

    void IRoomPalette.ShowList(IReadOnlyList<PaletteCommand> items) => OpenCommandPalette(PaletteMode.Command, items);
    bool IRoomPalette.IsShowing(IReadOnlyList<PaletteCommand> items) => IsPaletteOpen && ReferenceEquals(_paletteCommands, items);

    void IRoomStatus.Show(string message) => ShowRefactorStatus(message);

    IReadOnlyList<TerminalTab> IRoomTerminals.Tabs => _terminalTabs;
    TerminalTab? IRoomTerminals.ActiveTab => _activeTerminalTab;
    void IRoomTerminals.NewTab() => OnTerminalNewTab(this, new RoutedEventArgs());
    void IRoomTerminals.Activate(Guid tabId) => ActivateTerminalTab(tabId);

    void IRoomPanes.Focus(PaneKind kind) => FocusPane(kind);
    void IRoomPanes.EnsureVisible(PaneKind kind) => EnsurePaneVisibleOrSwapTopLeft(kind);
    Task<T> IRoomPanes.KeepFocusAsync<T>(Func<Task<T>> act) => WithoutStealingFocusAsync(act);

    Task IRoomBrowser.OpenUrlAsync(string url, string? title) => OpenUrlInBrowserAsync(url, title);
    Task IRoomBrowser.OpenInNewTabAsync(string url) => OpenUrlInNewBrowserTabAsync(url);

    void IRoomEditorSupport.ShowFor(EditorTab tab) {
        if (!ReferenceEquals(_editorSupport.Source, tab) || !CanRenderEditorSupport())
            OpenEditorSupport(tab);
    }

    /// <summary><paramref name="path"/> を開いているタブ（実体化はしない）。</summary>
    private EditorTab? FindEditorTabByPath(string path)
        => _editorTabs.FirstOrDefault(tab => tab.PeekFilePath is { Length: > 0 } open && FilePathRelations.AreEqual(open, path));
}
