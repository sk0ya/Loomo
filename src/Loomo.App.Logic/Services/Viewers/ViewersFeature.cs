using System.IO;
using System.Text.Json.Nodes;
using System.Windows.Media;
using System.Windows.Threading;
using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.App.Views;
using sk0ya.Loomo.Core.Viewers;
using sk0ya.Loomo.Services.Viewers;

namespace sk0ya.Loomo.App.Services;

/// <summary>
/// Viewer（§44.2）の部屋の側の受け口。Viewer のページから届く頼み（<see cref="IViewerRoom"/>）・部屋の出来事を Viewer へ流すこと・
/// パレットの入口・「Viewer を生やす」の下書き。線引き（口は定義が挙げたものだけ・回せるのは書いてあるコマンドだけ・許すのは人間）は
/// <see cref="ViewerRoomApi"/> と <see cref="ViewerTabHost"/> が持つ。ペインと切り離した窓への出し入れは部屋（ShellWindow）。
/// </summary>
/// <param name="extensions">本体の Viewer の口（動き・言いつけ：<c>loomo.motion.*</c>・<c>loomo.orders.*</c>）。</param>
/// <param name="mcpRunning">Claude Code から Viewer を出せる状態か（MCP サーバーが動いているか）。</param>
internal sealed class ViewersFeature(
    IWorkspaceService workspace,
    GitWorkspaceStatus? gitStatus,
    Func<IReadOnlyList<IViewerApiExtension>> extensions,
    Func<bool> mcpRunning,
    TabsViewModel tabs,
    IRoomWindow window,
    IRoomEditors editors,
    IRoomBrowser browser,
    IRoomViewers viewers)
{
    private string? _lastActiveFile;
    private ViewerRoomApi? _api;

    public ViewerStore Store { get; } = new();
    public ViewerRoomState State { get; } = new();

    /// <summary>Viewer のページの頼みを捌く口（初めて要るときに作る）。</summary>
    public ViewerRoomApi Api => _api ??= new ViewerRoomApi(Store, workspace, new Bridge(this), [.. extensions()]);

    public void Start()
    {
        // 本体のViewer（動き・言いつけ）を置く。無いとき・版が古いときだけ（§44.3・§44.4）。
        _ = Task.Run(() => BuiltInViewers.Install(Store));
        // リポジトリの状態が変わった（背景スレッドで鳴る）→ 出ているViewerへ。Viewerを一度も出していなければ何もしない。
        if (gitStatus is { } status)
            status.RepositoryChanged += (_, root) => window.Window.Dispatcher.BeginInvoke(DispatcherPriority.Background,
                () => viewers.Emit("gitChanged", new JsonObject { ["root"] = root }, ViewerApi.Git));
    }

    /// <summary>前に出ているファイルが変わった。</summary>
    public void NotifyActiveFileChanged(string? path)
    {
        if (string.Equals(path, _lastActiveFile, StringComparison.OrdinalIgnoreCase))
            return;
        _lastActiveFile = path;
        viewers.Emit("activeFileChanged", new JsonObject { ["path"] = path }, ViewerApi.Workspace);
    }

    /// <summary>パレットに並べるViewer（置いてあるもの。ファイルごとに作ったものは開くファイルが要るので除く）。</summary>
    public IEnumerable<(string Title, Action Open)> PaletteEntries()
    {
        yield return ("パスを指定して Viewer で開く…", viewers.ShowOpenCard);
        foreach (var viewer in Store.List().Where(viewer => !ViewerPath.IsGenerated(viewer.Id)))
        {
            var id = viewer.Id;
            yield return ($"Viewer を開く：{viewer.Title}", () => viewers.Open(id));
        }
    }

    /// <summary>「Viewerを生やす」：Claude への頼みごとの下書きをクリップボードへ。Loomo はターミナルに打たない。</summary>
    public void CopyGrowPrompt()
    {
        const string prompt = "Loomo に Viewer を生やして：（ここに、ほしい道具を書く。例：いまポートを握っているプロセスの一覧。行を押すとそのプロセスを止められる）";
        try { Clipboard.SetText(prompt); }
        catch { ToastService.Error("クリップボードへコピーできませんでした"); return; }
        ToastService.Info(!mcpRunning()
            ? "頼みごとの下書きをコピーしました（Claude Code から Viewer を出すには、設定の Claude Code 連携と MCP の登録が要ります）"
            : "頼みごとの下書きをコピーしました。ターミナルの Claude Code に貼って、ほしい道具を書いてください");
    }

    /// <summary>Viewer ペインのタブを TABS の「Viewer」へ写す。</summary>
    public void SyncToSidebar(ViewerPaneView view)
        => tabs.SetViewerTabs(view.Tabs.Select(tab => new ViewerTabRow(
            tab.TabId, tab.Title, tab.ToolTip, tab.TargetPath, ReferenceEquals(tab, view.ActiveTab))).ToList());

    /// <summary>タブの見出しの絵（開いているパスの種類）。</summary>
    public static ImageSource? Icon(IViewerTab tab)
        => tab.TargetPath is { } path ? FileIcons.ImageFor(FileIcons.IndexFor(path, Directory.Exists(path))) : null;

    private Dispatcher UiDispatcher => window.Window.Dispatcher;
    private IRoomEditors Editors => editors;
    private IRoomBrowser Browser => browser;
    private IWorkspaceService Workspace => workspace;
    private GitWorkspaceStatus? GitStatus => gitStatus;

    /// <summary>Viewerの口のうち画面が要るもの。Viewerのページから届くので、どれも Dispatcher を通す。</summary>
    private sealed class Bridge(ViewersFeature feature) : IViewerRoom
    {
        private Dispatcher Dispatcher => feature.UiDispatcher;
        private Task<T> OnUi<T>(Func<Task<T>> run) => Dispatcher.InvokeAsync(run).Task.Unwrap();

        public Task<JsonNode?> ActiveFileAsync() => OnUi(() =>
        {
            JsonNode? result = null;
            if (feature.Editors.ActiveTab is { IsRealized: true } tab && tab.Control.FilePath is { Length: > 0 } path)
            {
                var caret = tab.Control.Caret;
                result = new JsonObject { ["path"] = path, ["line"] = caret.Line + 1, ["column"] = caret.Column + 1 };
            }
            return Task.FromResult(result);
        });

        // Viewerを押したのは人間なので、開いた先へフォーカスが移ってよい（Claude が置くとき＝MCP とはここが違う）。
        public Task<bool> OpenFileAsync(string path, int line) => OnUi(async () =>
        {
            if (!feature.Workspace.Contains(path) || !File.Exists(path))
                return false;
            await feature.Editors.OpenAtAsync(path, line, 1);
            return true;
        });

        public Task<bool> OpenUrlAsync(string url) => OnUi(async () =>
        {
            await feature.Browser.OpenInNewTabAsync(url);
            return true;
        });

        public async Task<JsonNode> GitStatusAsync()
        {
            var repositories = new JsonArray();
            if (feature.GitStatus is not { } status)
                return repositories;
            // 読んであるものを引く。まだ読んでいないリポジトリだけ、共有の読み手に頼む（git を別に起こさない・§40）。
            var infos = await Task.Run(() => status.Catalog.Repositories);
            foreach (var info in infos)
            {
                var state = status.Cached(info.Root) ?? await Task.Run(() => status.Load(info.Root, fresh: false, CancellationToken.None));
                var changed = new JsonArray();
                foreach (var (path, kind) in state.FileStatuses.Take(5000))
                    changed.Add(new JsonObject { ["path"] = path, ["kind"] = kind.ToString() });
                repositories.Add(new JsonObject
                {
                    ["root"] = state.Root,
                    ["name"] = info.Name,
                    ["branch"] = state.Branch,
                    ["ahead"] = state.Ahead,
                    ["behind"] = state.Behind,
                    ["changed"] = changed,
                });
            }
            return repositories;
        }

        public void Toast(string text) => Dispatcher.BeginInvoke(() => ToastService.Info(text));
    }
}
