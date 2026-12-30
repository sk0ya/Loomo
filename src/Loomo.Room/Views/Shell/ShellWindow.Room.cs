using System.Text.Json.Nodes;

namespace sk0ya.Loomo.App.Views;

/// <summary>
/// ShellWindow: 部屋の窓口（<see cref="IRoomEditors"/>・<see cref="IRoomDiff"/>）の実装。機能のクラス（Loomo.App.Logic）は
/// ShellWindow を知らず、ここを通してだけタブや Diff に触れる。中身は既存のメソッドへそのまま渡す。
/// </summary>
public partial class ShellWindow : IRoomEditorViews, IRoomDiff, IRoomViewers, IRoomWindow, IRoomPalette, IRoomStatus, IRoomTerminals, IRoomPanes, IRoomBrowser, IRoomEditorSupport, IRoomWorkspace, IRoomSearch {
    IReadOnlyList<EditorTab> IRoomEditors.Tabs => _editorTabs;
    EditorTab? IRoomEditors.ActiveTab => _activeEditorTab;
    VimEditorControl? IRoomEditors.FocusedControl => FocusedEditorControl();
    EditorTab? IRoomEditors.FindTab(string path) => FindEditorTabByPath(path);
    Task IRoomEditors.OpenFileAsync(string path) => OpenFileInNewEditorTabAsync(path);
    Task IRoomEditors.PreviewAsync(string path) => OpenFileInPreviewTabAsync(path);
    Task IRoomEditors.OpenAtAsync(string path, int line, int column, bool alignTop) => OpenPathInEditorAsync(path, line, column, alignTop);
    void IRoomEditors.Activate(EditorTab tab) => SetActiveEditorTab(tab);
    void IRoomEditors.Show(EditorTab tab) => ActivateEditorTab(tab.Id);
    void IRoomEditors.Close(EditorTab tab) {
        CloseEditorTab(tab.Id);
        SaveActiveWorkspaceSnapshot();
    }
    Task IRoomEditors.OpenNewAsync(string? path) => OpenEditorTabFromEditorAsync(path);
    Task<bool> IRoomEditors.SaveControlAsync(VimEditorControl control) => _editor.SaveFileAsync(control);
    PaneSplitView? IRoomEditorViews.Views => _editorViews;
    void IRoomEditors.CloseView() => CloseEditorView();
    void IRoomEditors.Refresh(EditorTab tab) => UpdateEditorTab(tab);
    void IRoomEditors.OpenExcerpts(string title, IReadOnlyList<ExcerptRequest> requests, string? note) => ExcerptTabs.OpenExcerptTab(title, requests, note);
    EditorTab IRoomEditors.AddPending(EditorTabSnapshot snapshot) {
        var tab = CreatePendingEditorTab(snapshot);
        _editorTabs.Add(tab);
        _vm.Tabs.AddEditorTab(tab.Id, snapshot.FilePath, false, false);
        return tab;
    }
    void IRoomEditors.EnsurePaneFor(string? path) => EnsureEditorPaneForOpenedFile(path);
    void IRoomEditors.OpenUntitled(string text) => OpenTextInNewEditorTab(text);
    async Task IRoomEditors.OpenCopyAsync(string fileName, string content) {
        EnsurePaneVisibleOrSwapTopLeft(PaneKind.Editor);
        await _editor.OpenDocumentAsync(new EditorDocument { FileName = fileName, Content = content, OnSaved = _ => { } });
    }
    Task<bool> IRoomEditors.ReloadFromDiskAsync(IReadOnlyList<string> paths) => ReloadEditorTabsFromDiskAsync(paths);
    Task IRoomEditors.SaveAsync(EditorTab tab) => _editor.SaveFileAsync(tab.Control);
    WorkspaceEditOutcome IRoomEditors.ApplyWorkspaceEdit(
        IReadOnlyDictionary<string, IReadOnlyList<Editor.Core.Lsp.LspTextEdit>> changes,
        IReadOnlyDictionary<string, int?>? documentVersions,
        IReadOnlyList<Editor.Core.Lsp.LspFileOperation>? fileOperations,
        WorkspaceEditCurrentDocument? currentDocument,
        IReadOnlyDictionary<string, string>? expectedTexts)
        => ApplyLspWorkspaceEdit(changes, documentVersions, fileOperations, currentDocument, expectedTexts);

    void IRoomDiff.Show(DiffOpenTarget target, bool takeFocus) => ShowDiff(target, takeFocus);
    void IRoomDiff.CompareFiles(FileCompareRequest request) => SelectionActions.CompareFilesInDiff(request);

    void IRoomViewers.Emit(string name, JsonNode? data, string requiredApi) => EmitToViewers(name, data, requiredApi);
    Task<ViewerTabHost?> IRoomViewers.ShowAsync(string id) => PaneContent<ViewerPaneView>(ViewerPaneHost).ShowViewerAsync(id);
    void IRoomViewers.Open(string id) => OpenViewer(id);
    void IRoomViewers.ShowOpenCard() => ShowViewerOpenCard();

    Window IRoomWindow.Window => this;
    bool IRoomWindow.IsActive => IsActive;
    void IRoomWindow.FlashUntilForeground() => FlashTaskbarUntilForeground();

    void IRoomPalette.ShowList(IReadOnlyList<PaletteCommand> items) => OpenCommandPalette(PaletteMode.Command, items);
    void IRoomPalette.ShowChoice(IReadOnlyList<PaletteCommand> items, Action onDismissed) => Palette.ShowChoice(items, onDismissed);
    bool IRoomPalette.IsShowing(IReadOnlyList<PaletteCommand> items) => Palette.IsShowing(items);

    void IRoomStatus.Show(string message) => ShowRefactorStatus(message);

    IReadOnlyList<TerminalTab> IRoomTerminals.Tabs => _terminalTabs;
    IEnumerable<TerminalTab> IRoomTerminals.AllTabs => CurrentTerminalWorkspace.AllTabs;
    bool IRoomTerminals.IsDetached(Guid tabId) => DetachedTerminalItem(tabId) is not null;
    bool IRoomTerminals.IsDetachedShown(Guid tabId, bool windowActive) => IsDetachedTerminalShown(tabId, windowActive);
    TerminalTab? IRoomTerminals.ActiveTab => _activeTerminalTab;
    bool IRoomTerminals.IsShown(Guid tabId) => _terminalViews?.IsShown(tabId) == true;
    void IRoomTerminals.NewTab() => OnTerminalNewTab(this, new RoutedEventArgs());
    void IRoomTerminals.Activate(Guid tabId, bool focus) => ActivateTerminalTab(tabId, focusView: focus);
    Task IRoomTerminals.CloseAsync(Guid tabId) => CloseTerminalTabAsync(tabId);
    void IRoomTerminals.GoTo(Guid tabId) => GoToTerminalTab(tabId);
    void IRoomTerminals.SendToPrompt(string command) => TerminalRecentCommands.SendRecentCommandToTerminal(command);
    TerminalTab IRoomTerminals.OpenAt(string directory, string? name, string? header) {
        // ドックでは SetPaneVisible だけでは前に出ない（見た目の木に入らないとシェルが起きず、打ち込みを待つ側が時間切れになる）。
        if (_dockActive)
            EnsureDockPaneShown(PaneKind.Terminal);
        else
            SetPaneVisible(PaneKind.Terminal, true);
        var tab = CreateTerminalTab(directory, focusOnStart: true);
        tab.CustomName = name;
        _terminalTabs.Add(tab);
        _vm.Tabs.AddTerminalTab(tab.Id, header ?? tab.View.HeaderTitle, false, tab.CustomName);
        ActivateTerminalTab(tab.Id);
        SaveActiveWorkspaceSnapshot();
        return tab;
    }
    TerminalTab IRoomTerminals.OpenInBackground(string directory, string? name) {
        var created = CreateTerminalTab(directory, focusOnStart: false);
        created.CustomName = name;
        _terminalTabs.Add(created);
        _vm.Tabs.AddTerminalTab(created.Id, created.View.HeaderTitle, false, created.CustomName);
        if (_terminalViews?.FocusedTabId is null)
            ActivateTerminalTab(created.Id, focusView: false);
        else
            _terminalViews.Rebuild();   // 前に出さずに置き場へ入れる（ここに入らないとシェルが起きない）
        SaveActiveWorkspaceSnapshot();
        return created;
    }
    IEnumerable<Guid> IRoomTerminals.ShellTabIds => TerminalSessions.ShellTabIds;
    int? IRoomTerminals.ShellProcessId(Guid tabId) => TerminalSessions.TerminalShellProcessId(tabId);
    void IRoomTerminals.SetLocation(TerminalSetRequest request) => OnSetInTerminalRequested(this, request);

    void IRoomSearch.Show() => SearchScreen.Show();
    void IRoomSearch.Hide() => _search?.Close(refocusPane: true);
    void IRoomPanes.Focus(PaneKind kind) => FocusPane(kind);
    PaneKind? IRoomPanes.Focused => _focusedRegion?.Pane;
    void IRoomPanes.NoteFocus(PaneKind kind) => _focusedRegion = PaneFocusTarget.Of(kind);
    bool IRoomPanes.IsShown(PaneKind kind) => IsPaneMaterialized(kind);
    void IRoomPanes.EnsureVisible(PaneKind kind) => EnsurePaneVisibleOrSwapTopLeft(kind);
    void IRoomPanes.Show(PaneKind kind) => SetPaneVisible(kind, true);
    void IRoomPanes.Hide(PaneKind kind) => SetPaneVisible(kind, false);
    void IRoomPanes.FocusToward(DropZone direction) => FocusPaneInDirection(direction);
    Task<T> IRoomPanes.KeepFocusAsync<T>(Func<Task<T>> act) => WithoutStealingFocusAsync(act);

    Task IRoomBrowser.OpenUrlAsync(string url, string? title) => OpenUrlInBrowserAsync(url, title);
    Task IRoomBrowser.OpenInNewTabAsync(string url) => OpenUrlInNewBrowserTabAsync(url);
    async Task IRoomBrowser.OpenInBackgroundTabAsync(string url) {
        await BrowserRoom.CreateBrowserTabAsync(url);
        SaveActiveWorkspaceSnapshot();
    }
    Microsoft.Web.WebView2.Core.CoreWebView2? IRoomBrowser.ActivePage => BrowserRoom.ActiveBrowserView.TryCore();
    BrowserTab? IRoomBrowser.ActiveTab => _activeBrowserTab;
    Task<Microsoft.Web.WebView2.Core.CoreWebView2Profile?> IRoomBrowser.EnsureProfileAsync() => BrowserRoom.EnsureBrowserProfileAsync();
    IReadOnlyList<BrowserTab> IRoomBrowser.Tabs => _browserTabs;
    Task IRoomBrowser.CloseAsync(Guid tabId) => BrowserRoom.CloseBrowserTabAsync(tabId);

    WorkspaceSnapshot? IRoomWorkspace.Active => _activeWorkspace;
    WorkspaceTransitionGate IRoomWorkspace.Transition => _workspaceTransition;
    void IRoomWorkspace.Save(bool immediate) => SaveActiveWorkspaceSnapshot(immediate);

    Task IRoomEditorSupport.OpenLinkAsync(string href, string? sourcePath) => HandleEditorSupportLinkClickedAsync(href, sourcePath);
    void IRoomEditorSupport.Refresh(EditorTab tab) {
        if (ReferenceEquals(_editorSupport.Source, tab))
            SupportPane.InvalidateEditorSupport();
    }
    EditorTab? IRoomEditorSupport.Source => _editorSupport.Source;
    void IRoomEditorSupport.ShowFor(EditorTab tab) {
        if (!ReferenceEquals(_editorSupport.Source, tab) || !SupportPane.CanRenderEditorSupport())
            SupportPane.OpenEditorSupport(tab);
    }

    /// <summary>フォーカス要素から対象のEditor controlを得る。分割ビューではフォーカス中のタブを優先する。</summary>
    private VimEditorControl? FocusedEditorControl()
    {
        for (var node = Keyboard.FocusedElement as DependencyObject; node is not null; node = AnyParent(node))
            if (node is VimEditorControl focused) return focused;

        if (_focusedRegion is not { Pane: PaneKind.Editor }) return null;
        if (_editorViews?.FocusedTabId is { } id
            && _editorTabs.FirstOrDefault(t => t.Id == id) is { IsRealized: true } tab)
            return tab.Control;
        return _activeEditorTab is { IsRealized: true } active ? active.Control : null;

        static DependencyObject? AnyParent(DependencyObject d)
            => d is Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(d)
                : LogicalTreeHelper.GetParent(d);
    }

    /// <summary><paramref name="path"/> を開いているタブ（実体化はしない）。</summary>
    private EditorTab? FindEditorTabByPath(string path) => _tabs.FindEditorByPath(path);
}
