using System.Text.Json.Nodes;
using sk0ya.Loomo.Core.Viewers;
using sk0ya.Loomo.Services.ClaudeCode;
using sk0ya.Loomo.Services.Viewers;

namespace sk0ya.Loomo.App.Views;
/// <summary>
/// ShellWindow: Viewer（§44.2）。パスを渡すと Loomo が見せ方を決めて「Viewer」ペインに出す（HTML の頁・EditorSupport と同じ表示・
/// プログラムの窓・Claude Code が作った Viewer）。頼むと Claude が小さな HTML の道具を書いて出すこともできる。Loomo は再ビルドしない。
/// 受け口（ページから届く頼み・出来事・パレットの入口）は <see cref="ViewersFeature"/>。ここはペインと切り離した窓への出し入れだけ。
/// </summary>
public partial class ShellWindow {
    private GitWorkspaceStatus? _viewerGitStatus;
    private IEditorSupportViewFactory? _viewerViewFactory;
    private ViewerTabFactory? _viewerTabFactory;

    private ViewersFeature? _viewers;
    /// <summary>Viewer の部屋の側の受け口（<see cref="ViewersFeature"/>）。</summary>
    private ViewersFeature Viewers => _viewers ??= new ViewersFeature(
        _workspace, _viewerGitStatus, () => MotionOrders.ViewerApis, () => _loomoMcp?.IsRunning == true, _vm.Tabs,
        this, this, this, this);
    private void InitializeViewers(IEditorSupportViewFactory viewFactory) {
        MotionOrders.Start();
        _viewerViewFactory = viewFactory;
        Viewers.Start();
        DeferPaneContent(ViewerPaneHost, () => {
            var view = new ViewerPaneView();
            view.Configure(ViewerTabs);
            view.GrowRequested += (_, _) => Viewers.CopyGrowPrompt();
            view.TabsChanged += (_, _) => Viewers.SyncToSidebar(view);
            view.DetachRequested += (_, tab) => DetachViewerTab(view, tab);
            Viewers.SyncToSidebar(view);
            return view;
        });
    }

    /// <summary>Viewer のタブを作る係（ペインと切り離した窓で共有）。EditorSupport の部品が揃ってから作る。</summary>
    private ViewerTabFactory ViewerTabs => _viewerTabFactory ??= new ViewerTabFactory(
        Viewers.Store, Viewers.State, Viewers.Api, _viewerViewFactory!, _editorSupportResolver, _editorSupport.Pipeline,
        _settings, _workspace, url => OpenUrlInNewBrowserTabAsync(url),
        (href, source) => HandleEditorSupportLinkClickedAsync(href, source), Dispatcher,
        createEditor: () => {
            var editor = CreateDiffEditorControl();   // LSP なし・構文の色分けと見た目はエディタペインと同じ
            ApplyDiffEditorAppearance(editor);
            return editor;
        },
        openInEditor: path => { _ = OpenPathInEditorAsync(path, 0, 0); FocusPane(PaneKind.Editor); },
        createBrowserView: () => BrowserRoom.CreateBrowserView());

    /// <summary>部屋の出来事を、出ている Viewer へ流す——ペインのタブにも、別ウィンドウへ切り出したタブにも。
    /// ペインを作っていなければ作らない（出来事を流すためだけに作らない）。</summary>
    private void EmitToViewers(string name, JsonNode? data, string requiredApi) {
        RealizedViewerPane()?.Emit(name, data, requiredApi);
        if (_detached is null)
            return;
        foreach (var item in _detached.AllItems)
            if (item.Content is ViewerFrame { Tab: ViewerTabHost viewer })
                viewer.Emit(name, data?.DeepClone(), requiredApi);
    }

    /// <summary>作ってあれば「Viewer」ペインの中身（作っていなければ null——出来事を流すためだけに作らない）。</summary>
    private ViewerPaneView? RealizedViewerPane() => ViewerPaneHost.Content as ViewerPaneView;

    /// <summary>人間がViewerを開く（パレット・キー）。ペインを出して前へ。</summary>
    private void OpenViewer(string id) {
        EnsurePaneVisibleOrSwapTopLeft(PaneKind.Viewer);
        _ = PaneContent<ViewerPaneView>(ViewerPaneHost).ShowViewerAsync(id);
        FocusPane(PaneKind.Viewer);
    }

    /// <summary>パスを Viewer で開く（右クリックの「Viewer で開く」・ドロップ）。見せ方は Loomo が決める。</summary>
    internal void OpenPathInViewer(string path) {
        EnsurePaneVisibleOrSwapTopLeft(PaneKind.Viewer);
        PaneContent<ViewerPaneView>(ViewerPaneHost).OpenPath(path);
        FocusPane(PaneKind.Viewer);
    }

    /// <summary>「パスを指定して開く」のカードを出す（TABS の「＋」・パレット）。</summary>
    private void ShowViewerOpenCard() {
        EnsurePaneVisibleOrSwapTopLeft(PaneKind.Viewer);
        var view = PaneContent<ViewerPaneView>(ViewerPaneHost);
        FocusPane(PaneKind.Viewer);
        view.ShowOpenCard();
    }

    /// <summary>TABS の行から Viewer のタブを前へ。</summary>
    private void ActivateViewerTab(Guid tabId) {
        EnsurePaneVisibleOrSwapTopLeft(PaneKind.Viewer);
        PaneContent<ViewerPaneView>(ViewerPaneHost).ActivateTab(tabId);
    }

    private Task CloseViewerTabAsync(Guid tabId) {
        RealizedViewerPane()?.CloseTab(tabId);
        return Task.CompletedTask;
    }

    /// <summary>Viewer のタブを別ウィンドウへ移す（ペインからは外す。戻すとペインの並びへ戻る）。</summary>
    private void DetachViewerTab(ViewerPaneView view, IViewerTab tab) {
        if (view.Take(tab.TabId) is { } taken)
            Detached.Detach(CreateViewerDetachedItem(taken));
    }

    /// <summary>Viewer のタブ 1 つを、切り離した窓のタブとして作る。WebView2 は窓をまたぐと空表示になるので、
    /// 移るたびに中身を作り直す（<see cref="ViewerFrame.Rebuild"/>）。</summary>
    private DetachedItem CreateViewerDetachedItem(IViewerTab tab) {
        var frame = new ViewerFrame(tab, ViewerTabs);
        DetachedItem? item = null;
        item = new DetachedItem(DetachKind.ViewerMove, tab.Title, frame, ViewersFeature.Icon(tab), dispose: frame.Dispose) {
            Return = new DetachReturn(TabEntryKind.Viewer, () => {
                if (frame.Release() is { } released) {
                    EnsurePaneVisibleOrSwapTopLeft(PaneKind.Viewer);
                    PaneContent<ViewerPaneView>(ViewerPaneHost).Adopt(released);
                    FocusPane(PaneKind.Viewer);
                }
            }),
        };
        frame.TitleChanged += (_, _) => {
            if (frame.Tab is { } current) {
                item.Title = current.Title;
                item.Icon = ViewersFeature.Icon(current);
            }
        };
        frame.CloseRequested += (_, _) => Detached.Windows.FirstOrDefault(window => window.Items.Contains(item))?.RemoveItem(item, dispose: true);
        ReparentRebuild.Watch(frame, frame.Rebuild);
        return item;
    }

    /// <summary>復元：保存した鍵から切り離した窓のタブを作り直す（プログラムは起動しない）。</summary>
    private DetachedItem? CreateRestoredViewerItem(string? key) {
        if (string.IsNullOrEmpty(key) || ViewerTabs.ForKey(key, new Grid()) is not { } tab)
            return null;
        return CreateViewerDetachedItem(tab);
    }
}
