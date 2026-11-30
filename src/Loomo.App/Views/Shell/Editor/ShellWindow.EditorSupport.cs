using sk0ya.Loomo.Core.Files;
namespace sk0ya.Loomo.App.Views;

/// <summary>ShellWindow: EditorSupport ペイン（<see cref="EditorSupportPane"/>）を組み立てる。ペインの出し場所・複製・軌跡など部屋の側は
/// 下の <see cref="IEditorSupportPaneView"/> の実装、マウスの戻る／進むは部屋全体で受けるのでここ。</summary>
public partial class ShellWindow : IEditorSupportPaneView {
    private EditorSupportPane? _editorSupportPaneFeature;
    private EditorSupportPane SupportPane => _editorSupportPaneFeature ??= new EditorSupportPane(this, _editorSupportResolver, _editorSupportNavigation, _codeSupport, PochiBridge, EditorSupportPinToggle, EditorSupportOutlineToggle, EditorSupportSlideToggle, EditorSupportEditButton, EditorSupportOpenInBrowserButton, EditorSupportExportButton, ExportMarkdownMenuItem, EditorSupportSettingsButton, EditorSupportBackButton, EditorSupportTitle, EditorSupportContentHost, _tabs, _vm, _settings, _workspace, _lspWorkspace, _editorSupport, _editorSupports, Locations, _lspManagement, _editorLspNotices, this, this, this, this, this, this);
    private void OnEditorSupportBack(object sender, RoutedEventArgs e) => SupportPane.OnEditorSupportBack(sender, e);
    private void OnToggleEditorSupportPin(object sender, RoutedEventArgs e) => SupportPane.OnToggleEditorSupportPin(sender, e);
    private void OnToggleEditorSupportSlideMode(object sender, RoutedEventArgs e) => SupportPane.OnToggleEditorSupportSlideMode(sender, e);
    private void OnToggleEditorSupportOutline(object sender, RoutedEventArgs e) => SupportPane.OnToggleEditorSupportOutline(sender, e);
    private void OnOpenEditorSupportInBrowser(object sender, RoutedEventArgs e) => SupportPane.OnOpenEditorSupportInBrowser(sender, e);
    private void OnEditorSupportSettingsClick(object sender, RoutedEventArgs e) => SupportPane.OnEditorSupportSettingsClick(sender, e);
    private void OnRebuildEditorSupport(object sender, RoutedEventArgs e) => SupportPane.OnRebuildEditorSupport(sender, e);
    private void OnToggleEditorSupportEdit(object sender, RoutedEventArgs e) => SupportPane.OnToggleEditorSupportEdit(sender, e);
    private void OnExportEditorSupportClick(object sender, RoutedEventArgs e) => SupportPane.OnExportEditorSupportClick(sender, e);
    private void OnExportEditorSupportHtml(object sender, RoutedEventArgs e) => SupportPane.OnExportEditorSupportHtml(sender, e);
    private void OnExportEditorSupportPdf(object sender, RoutedEventArgs e) => SupportPane.OnExportEditorSupportPdf(sender, e);
    private void OnExportEditorSupportMarkdown(object sender, RoutedEventArgs e) => SupportPane.OnExportEditorSupportMarkdown(sender, e);

    // ===== マウスの戻る／進む（ポインタ下のペインへ配る・判定は MouseNavigationPolicy） =====

    private MouseNavigationController? _mouseNavigation;
    private MouseNavigationController MouseNavigation
        => _mouseNavigation ??= new MouseNavigationController(
            _paneElements, BrowserRoom.BrowserNavigateHistory,
            (source, back) => PaneContent<FilesPaneView>(FilesPaneHost).NavigateHistory(source, back),
            back => { _ = SupportPane.EditorSupportNavigateHistoryAsync(back); },
            back => { _ = Locations.NavigateEditorLocationAsync(back); });
    private void OnShellPreviewMouseNavigate(object sender, MouseButtonEventArgs e) => MouseNavigation.Handle(e);

    // ===== EditorSupport ペインの部屋の側（IEditorSupportPaneView） =====

    bool IEditorSupportPaneView.IsPaneShown
        => _dockActive ? IsDockPaneShown(PaneKind.EditorSupport) : IsPaneVisible(PaneKind.EditorSupport);
    bool IEditorSupportPaneView.IsInThumbnail
        => EditorSupportRenderPolicy.IsInThumbnail(_dockActive, IsSessionEnabled(PaneKind.EditorSupport), IsShownInMain(PaneKind.EditorSupport));
    void IEditorSupportPaneView.ShowPane() {
        if (_dockActive && _dockMode.IsDocked(PaneKind.EditorSupport)) {
            EnsureDockPaneShown(PaneKind.EditorSupport);   // ドックはその領域へ出す
            return;
        }
        if (IsPaneVisible(PaneKind.EditorSupport))
            return;
        // タイルは Editor の右隣へ開く（広げる前の木にも同じ位置を用意しておく）。
        _paneLayout.EnsureOnSavedBeside(PaneKind.EditorSupport, PaneKind.Editor);
        if (FindLeaf(PaneKind.EditorSupport) is null && FindLeaf(PaneKind.Editor) is { } editorLeaf) {
            CaptureLayoutSizes();
            _root = PaneLayoutTree.InsertRelative(_root, new PaneLeaf { Kind = PaneKind.EditorSupport, Hidden = true }, editorLeaf, DropZone.Right);
        }
        SetPaneVisible(PaneKind.EditorSupport, true);
    }
    void IEditorSupportPaneView.ShowEditorPane() {
        if (_dockActive)
            EnsureDockPaneShown(PaneKind.Editor);
    }
    IEnumerable<DetachedEditorSupportView> IEditorSupportPaneView.Mirrors
        => Detached.AllItems.Select(i => i.Content).OfType<DetachedEditorSupportView>();
    void IEditorSupportPaneView.RecordTrailPreview(EditorTab tab) => RoomTrail.RecordTrailPreview(tab);
    Task IEditorSupportPaneView.CaptureThumbnailAsync() => CaptureWebThumbnailAsync(PaneKind.EditorSupport);
    ICodeOutlineView IEditorSupportPaneView.CreateOutlineView() => new CodeOutlineView();
    async Task IEditorSupportPaneView.OpenPageInBrowserAsync(string pageUrl, string title, Action<CoreWebView2> configure) {
        EnsurePaneVisibleOrSwapTopLeft(PaneKind.Browser);
        var tab = BrowserRoom.CreateBrowserTab("about:blank", requestedTitle: title);
        await BrowserRoom.EnsureBrowserRealizedAsync(tab);
        if (tab.View.TryCore() is not { } core)
            return;
        configure(core);
        core.Navigate(pageUrl);
        BrowserRoom.UpdateBrowserTab(tab);
        SaveActiveWorkspaceSnapshot();
    }
    void IEditorSupportPaneView.OpenLinkInDetachedWindow(LinkOpenTarget target) => OpenLinkTargetInDetachedWindow(target);
}
