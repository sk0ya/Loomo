using sk0ya.Loomo.App.Views;
using sk0ya.Loomo.App.Services.Browser;
using System.IO;
using sk0ya.Loomo.App.ViewModels;

namespace sk0ya.Loomo.App.Services;

/// <summary>
/// ブラウザペイン（§21.5）。タブを作る・実体化する・前に出す・閉じる、ツールバー・アドレス欄・検索・ダウンロード・拡張機能・マウスの身振り。
/// </summary>
internal sealed partial class BrowserPaneController
{
    private readonly DockPanel BrowserPane;
    /// <summary>上の帯を作らせる（ペインが見える前に触る必要が出たときだけ。作ると <see cref="AttachChrome"/> が呼ばれる）。</summary>
    private readonly Func<IBrowserPaneChrome> _realizeChrome;
    /// <summary>上の帯（見えたときに作る）。まだ無ければ null。</summary>
    private IBrowserPaneChrome? _chrome;
    private IBrowserPaneChrome Chrome => _chrome ?? _realizeChrome();
    private Popup BrowserDownloadsPopup => Chrome.DownloadsPopup;
    private Popup BrowserLibraryPopup => Chrome.LibraryPopup;
    private Popup BrowserHistoryPopup => Chrome.HistoryPopup;
    private Popup BrowserExtensionsPopup => Chrome.ExtensionsPopup;
    private Popup BrowserPasswordsPopup => Chrome.PasswordsPopup;
    private readonly TextBox BrowserFindBox;
    /// <summary>ペインの中の分け方（§24.131）。タブの WebView2 はどれもこの中に居る（映っていないものは退避）。</summary>
    public PaneSplitView Views { get; }
    private readonly RoomTabs _tabs;
    private readonly ShellViewModel _vm;
    private readonly LoomoSettings _settings;
    private readonly IRoomBrowser browser;
    private readonly IRoomEditors editors;
    private readonly IRoomPanes panes;
    private readonly IRoomWorkspace room;
    private readonly IRoomWindow window;

    /// <summary>新しいタブ・ホームの既定のページ。</summary>
    public const string DefaultBrowserUrl = "https://www.google.com/";

    /// <summary>部屋に初めてブラウザのタブを置くときのページ（まだ何も選んでいない）。空白にしてアドレス欄の案内を見せる——
    /// 既定のページ（<see cref="DefaultBrowserUrl"/>）だと、初回は検索サイトの勧誘が大きく出て何の画面か分からない。</summary>
    public const string StartPageUrl = "about:blank";

    /// <summary>新しく置いたブラウザのタブの見出し（<see cref="StartPageUrl"/> のあいだ）。</summary>
    public const string StartPageTitle = "新しいタブ";

    private readonly IBrowserPaneView view;
    private readonly BrowserService _browser;
    private readonly TabIconService _tabIcons;
    private readonly EditorService _editor;
    private readonly Func<KeyboardDispatcher?> keyboard;
    private readonly BrowserSupportFeature BrowserSupport;
    private readonly BrowserScreenFeature BrowserScreen;
    private readonly BrowserImportFeature BrowserImport;

    /// <param name="keyboard">キーの振り分け（ブラウザで押したキーを部屋のコマンドへ渡す）。</param>
    public BrowserPaneController(IBrowserPaneView view, BrowserService browserService, TabIconService tabIcons, EditorService editorService,
        Func<KeyboardDispatcher?> keyboard, TerminalStatusBoard terminalStatus, IRoomTerminals terminals, BrowserSupportFeature browserSupport, BrowserScreenFeature browserScreen, BrowserImportFeature browserImport,
        DockPanel browserPane, Func<IBrowserPaneChrome> realizeChrome, TextBox browserFindBox, Grid browserContentHost, RoomTabs tabs, ShellViewModel vm, LoomoSettings settings, IRoomBrowser browser, IRoomEditors editors, IRoomPanes panes, IRoomWorkspace room, IRoomWindow window)
    {
        this.view = view;
        _browser = browserService;
        _tabIcons = tabIcons;
        _editor = editorService;
        this.keyboard = keyboard;
        BrowserSupport = browserSupport;
        BrowserScreen = browserScreen;
        BrowserImport = browserImport;
        BrowserPane = browserPane;
        _realizeChrome = realizeChrome;
        BrowserFindBox = browserFindBox;
        Views = new PaneSplitView(browserContentHost,
            id => _browserTabs.FirstOrDefault(t => t.Id == id)?.View,
            () => _browserTabs.Select(t => (FrameworkElement)t.View),
            () => (Brush)browserContentHost.FindResource("Border"), () => (Brush)browserContentHost.FindResource("Accent"),
            el => el.Focus(), () => SaveActiveWorkspaceSnapshot());
        _tabs = tabs;
        _vm = vm;
        _settings = settings;
        this.browser = browser;
        this.editors = editors;
        this.panes = panes;
        this.room = room;
        this.window = window;
        StartPage = new BrowserStartPage(vm.Browser, terminalStatus, terminals, browserPane, () => _activeBrowserTab, () => Views.LeafCount > 1);
        StartPage.Model.OpenRequested += NavigateBrowser;
    }

    /// <summary>新しいタブに並べる、動いているローカルのサーバー（§41.15）。</summary>
    public BrowserStartPage StartPage { get; }

    private System.Windows.Threading.Dispatcher Dispatcher => window.Window.Dispatcher;
    private List<BrowserTab> _browserTabs => _tabs.Browsers;
    private Dictionary<Guid, BrowserWorkspaceTabs> _browserWorkspaces => _tabs.BrowserWorkspaces;
    private PaneKind? FocusedPane => panes.Focused;
    private static CoreWebView2CreationProperties CreateWebViewCreationProperties() => WebViewEnvironment.CreateProperties();
    private static string WebViewUserDataFolder => WebViewProfile.UserDataFolder;
    private static void TrackPopupClose(Popup popup) => PopupReopenGuard.Track(popup);
    private static void SuppressPopupReopen(object sender, MouseButtonEventArgs e, Popup popup) => PopupReopenGuard.SuppressReopen(sender, e, popup);
    private void RecordTrailBrowser(string? url, string? title, string? redirectFrom = null) => view.RecordTrail(url, title, redirectFrom);
    private void OpenUrlInDetachedWindow(string url) => view.OpenUrlInDetachedWindow(url);
    private BrowserTab? _activeBrowserTab => _tabs.ActiveBrowser;
    private void SaveActiveWorkspaceSnapshot(bool immediate = false) => room.Save(immediate);
    private Task OpenFileInNewEditorTabAsync(string path) => editors.OpenFileAsync(path);
    private void EnsurePaneVisibleOrSwapTopLeft(PaneKind kind) => panes.EnsureVisible(kind);
    private void FocusPane(PaneKind kind) => panes.Focus(kind);
    private bool IsPaneMaterialized(PaneKind kind) => panes.IsShown(kind);
    private Microsoft.Web.WebView2.Core.CoreWebView2? ActiveBrowserCore => browser.ActivePage;

    /// <summary>ブラウザペイン（タブ管理・ナビゲーション・WebView2 遅延実体化）。
    /// ツールバーの状態・ブックマーク・ページ内検索・ダウンロード・右クリックは
    /// <see cref="ShellWindow"/> の BrowserChrome 側に分けてある。</summary>
    private BrowserTabRealizationController? _browserTabRealization;
    private BrowserTabRealizationController BrowserTabRealization
        => _browserTabRealization ??= new BrowserTabRealizationController(
            Dispatcher, CreateWebViewCreationProperties, RebuildBrowserViewAsync);
    private BrowserNewWindowController? _browserNewWindowController;
    private BrowserNewWindowController BrowserNewWindowController
        => _browserNewWindowController ??= new BrowserNewWindowController(
            url => CreateBrowserTab(url, navigateSelf: false), EnsureBrowserRealizedAsync, CloseBrowserTabAsync);
    /// <summary>そのタブが今いる URL。まだ何も無ければ開こうとしている URL へ落とす。</summary>
    public static string? BrowserUrlOf(BrowserTab? tab)
        => tab is null ? null : BrowserDisplayMapper.CurrentUrl(tab.View.TryUrl(), tab.PendingUrl);

    public void OnBrowserBack(object sender, RoutedEventArgs e) => BrowserNavigateHistory(back: true);
    public void OnBrowserForward(object sender, RoutedEventArgs e) => BrowserNavigateHistory(back: false);
    /// <summary>アクティブタブの履歴を1つ進退する。ツールバーのボタンと
    /// マウスの戻る/進むボタン（<see cref="OnShellPreviewMouseNavigate"/>）の共通の口。</summary>
    public void BrowserNavigateHistory(bool back)
        => BrowserNavigationCommand.NavigateHistory(ActiveBrowserCore, back);
    /// <summary>更新／停止（読み込み中は停止として働く。ボタンは1つで、絵と説明が入れ替わる）。</summary>
    public void OnBrowserReload(object sender, RoutedEventArgs e)
        => BrowserNavigationCommand.ReloadOrStop(
            ActiveBrowserCore, _activeBrowserTab?.IsLoading == true);
    public async void OnBrowserNewTab(object sender, RoutedEventArgs e) {
        // 動いているローカルのサーバーがあれば、それを並べた空白のページ。無ければ既定のページ。
        var servers = StartPage.HasServers();
        await CreateBrowserTabAsync(servers ? StartPageUrl : DefaultBrowserUrl, requestedTitle: servers ? StartPageTitle : null);
        FocusBrowserAddress();
        SaveActiveWorkspaceSnapshot();
    }
    private void OnBrowserNavigationCompleted(object? sender, Microsoft.Web.WebView2.Core.CoreWebView2NavigationCompletedEventArgs e) {
        if (sender is not WebView2CompositionControl view)
            return;
        var tab = _browserTabs.FirstOrDefault(t => ReferenceEquals(t.View, view));
        if (tab is null)
            return;
        var url = BrowserDisplayMapper.CurrentUrl(tab.View.TryUrl(), tab.PendingUrl);
        var title = view.TryCore()?.DocumentTitle;
        tab.IsLoading = false;
        // 中継ページからの遷移かどうかは、この遷移の間だけの話。
        var redirectFrom = tab.RedirectFromUrl;
        tab.RedirectFromUrl = null;
        if (e.IsSuccess) {
            tab.LastCompletedUtc = DateTime.UtcNow;
            tab.LastCompletedUrl = url;
        }
        var isActive = ReferenceEquals(_activeBrowserTab, tab);
        UpdateBrowserTab(tab, commitNavigationUrl: true);
        UpdateBrowserToolbar(tab);
        _ = RefreshBrowserTabIconAsync(tab);
        if (!isActive)
            return;
        if (!BrowserAddressSuggestions.IsEditing)
            BrowserAddressSuggestions.SetText(url ?? string.Empty);
        if (e.IsSuccess) {
            tab.RendererReloads = 0;
            RecordTrailBrowser(url, title, redirectFrom);
            _vm.Browser.RecordVisit(url, title);
        }
        EvaluateBrowserExtensionPrompt(tab);
        WatchActiveLocalPage();
    }
    private LocalPageWatcher? _localPageWatcher;
    /// <summary>いま見ているタブがローカルのページなら、そのページが読んだファイルを見張る（§24.45）。
    /// 見張るのは前に出ているタブだけ——裏のタブは前に出たときに張り直す（見えないページを読み直さない）。</summary>
    private void WatchActiveLocalPage() {
        var core = _activeBrowserTab?.View.TryCore();
        var files = core is not null && LocalFileUrl.IsLocalFileUrl(_activeBrowserTab!.View.TryUrl())
            ? LocalFileServer.ServedFiles(core)
            : [];
        if (files.Count == 0) {
            _localPageWatcher?.Stop();
            return;
        }
        _localPageWatcher ??= new LocalPageWatcher(OnActiveLocalPageChanged);
        _localPageWatcher.Watch(files);
    }
    private void OnActiveLocalPageChanged() {
        var tab = _activeBrowserTab;
        // 届くまでにタブが替わった・ネットのページへ移った・読み込み中なら読み直さない（届いた時点の状態で取り直す）。
        if (tab is null || tab.IsLoading || tab.View.TryCore() is not { } core
            || !LocalFileUrl.IsLocalFileUrl(tab.View.TryUrl()))
            return;
        try { core.Reload(); } catch { /* 閉じかけの WebView2 */ }
    }
    private void OnBrowserNavigationStarting(BrowserTab tab, CoreWebView2NavigationStartingEventArgs e) {
        tab.IsLoading = true;
        // サーバーのリダイレクトは同じ遷移の続き（完了は 1 度）なので、最初の開始で決めた判定を保つ。
        if (!e.IsRedirected)
            tab.RedirectFromUrl = BrowserRedirectHop.IsHop(
                e.IsUserInitiated, e.NavigationKind, tab.LastCompletedUtc, DateTime.UtcNow)
                ? tab.LastCompletedUrl : null;
        if (!ReferenceEquals(_activeBrowserTab, tab))
            return;
        _vm.Browser.IsLoading = true;
        // 遷移先を先に出す（読み込み待ちの間、どこへ向かっているか見えるように）。
        // 入力中は横取りしない——打っている最中に別の遷移が完了しても文字が消えないようにする。
        if (!BrowserAddressSuggestions.IsEditing)
            BrowserAddressSuggestions.SetText(e.Uri);
    }
    public async void NavigateBrowser(string text) => await NavigateBrowserAsync(text);

    /// <summary>アドレスへ遷移する（実体化まで待つ待機可能版）。タブが無ければ 1 枚作る。</summary>
    private async Task NavigateBrowserAsync(string text) {
        var address = WorkspaceSessionCoordinator.NormalizeBrowserAddress(text, DefaultBrowserUrl);
        BrowserAddressSuggestions.SetText(address);   // 候補も閉じる
        var tab = _activeBrowserTab ?? await CreateBrowserTabAsync(address);
        tab.PendingUrl = address;
        _vm.Tabs.PrepareBrowserNavigation(tab.Id, address);
        await EnsureBrowserRealizedAsync(tab);
        if (tab.View.TryCore() is { } core && tab.PendingUrl is not null) {
            tab.PendingUrl = null;
            if (!BrowserNavigationCommand.TryNavigate(core, address))
                return;
        }
        UpdateBrowserTab(tab);
        SaveActiveWorkspaceSnapshot();
    }

    /// <summary>ブラウザペインを可視化・フォーカスして URL を開き、CoreWebView2 の実体化まで待つ
    /// （PR のコメントからページを開くとき・§42）。</summary>
    public async Task ShowBrowserPaneAndNavigateAsync(string url) {
        EnsurePaneVisibleOrSwapTopLeft(PaneKind.Browser);
        FocusPane(PaneKind.Browser);
        await NavigateBrowserAsync(url);
    }
    public WebView2CompositionControl? ActiveBrowserView => _activeBrowserTab?.View;
    public BrowserWorkspaceTabs CurrentBrowserWorkspace
        => _tabs.CurrentBrowserWorkspace;
    public async Task<BrowserTab> CreateBrowserTabAsync( string url, Guid? requestedId = null, string? requestedTitle = null) {
        var tab = CreateBrowserTab(url, requestedId, requestedTitle);
        await EnsureBrowserRealizedAsync(tab);
        return tab;
    }
    /// <param name="navigateSelf">false のとき <see cref="BrowserTab.PendingUrl"/> を立てない
    /// ＝自分ではナビゲートしない。<c>target="_blank"</c> の受け皿のように、遷移を WebView2 側が
    /// 行うタブで二重ナビゲートを避けるため。</param>
    public BrowserTab CreateBrowserTab( string url, Guid? requestedId = null, string? requestedTitle = null, bool navigateSelf = true) {
        var id = requestedId ?? Guid.NewGuid();
        var view = CreateBrowserView();
        var tab = new BrowserTab(id, view) {
            PendingUrl = navigateSelf ? WorkspaceSessionCoordinator.NormalizeBrowserAddress(url, DefaultBrowserUrl) : null,
            IsStartPage = navigateSelf && url == StartPageUrl && (requestedTitle is null or "" or StartPageTitle or StartPageUrl)
        };
        AttachBrowserView(tab, view);
        Views.Park(view);
        _browserTabs.Add(tab);
        tab.Title = requestedTitle;
        _vm.Tabs.AddBrowserTab(
            id,
            requestedTitle,
            false,
            tab.PendingUrl ?? url);
        ActivateBrowserTab(id);
        return tab;
    }
    public async Task EnsureBrowserRealizedAsync(BrowserTab tab) {
        if (await BrowserTabRealization.EnsureCoreAsync(tab) is not { } core)
            return;   // 生成直後にブラウザプロセスが落ちた（ProcessFailed 経由で作り直す）
        ConfigureBrowserCore(tab, core);
        MarkBrowserTabShown(tab);   // 休んでいたなら印を下ろす。開いた直後に休ませない
        StartSleepWatch();
        // 拡張機能のページ（設定画面）用の仕込みは<b>最初の遷移より先に</b>済ませる——ドキュメント生成時の
        // 仕込みなので、待たずに navigate すると開いたその画面だけ効かない（§21.5.2）。
        try {
            await core.AddScriptToExecuteOnDocumentCreatedAsync(ExtensionPageBridgeService.Script);
        } catch {
            // 仕込めなくても普通のページには影響しない。
        }
        await InstallBrowserGestureScriptAsync(core);   // マウスジェスチャー（§24.105）
        if (tab.PendingUrl is { } pending) {
            tab.PendingUrl = null;
            BrowserNavigationCommand.TryNavigate(core, pending);
        }
        UpdateBrowserTab(tab);
        UpdateBrowserToolbar(tab);
        // ブックマークバーを出しているなら、ここで browser.json を読ませる（起動時には読まない）。
        _vm.Browser.PrepareBookmarkBar();
        await RefreshBrowserTabIconAsync(tab);
    }
    public LoomoWebView2 CreateBrowserView()
        => new() {
            DefaultBackgroundColor = System.Drawing.Color.FromArgb(0x1E, 0x1E, 0x1E),
            Visibility = Visibility.Collapsed,
            CreationProperties = CreateWebViewCreationProperties()
        };
    /// <summary>コントロール側（CoreWebView2 より手前）の結線。作り直したコントロールにも同じものを結ぶ。</summary>
    private void AttachBrowserView(BrowserTab tab, WebView2CompositionControl view) {
        view.NavigationCompleted += OnBrowserNavigationCompleted;
        view.ZoomFactorChanged += (_, _) => UpdateBrowserToolbar(tab);
    }
    /// <summary>ブラウザプロセスが落ちた。<b>プロファイルを共有している以上、落ちる理由は自分とは限らない</b>
    /// ——Loomo を2つ起動していれば共有ブラウザプロセスは1つなので、他インスタンスの巻き添えでも落ちる（§21.5.3）。
    /// 描画プロセスだけの死は読み直しで戻るが、ブラウザプロセスが落ちた WebView2 は<b>二度と描かない</b>ので
    /// コントロールごと作り直す。</summary>
    private void OnBrowserProcessFailed(BrowserTab tab, CoreWebView2ProcessFailedEventArgs e) {
        BrowserTabRealization.HandleProcessFailed(tab, e);
    }
    /// <summary>タブの WebView2 を作り直し、落ちる前の行き先へ戻す。いま見ているタブだけ即実体化し、
    /// 裏のタブ（別ワークスペースのタブを含む）は行き先を <see cref="BrowserTab.PendingUrl"/> に預けるだけ
    /// ——次に見たときに開く。**別ワークスペースのタブも直す**のが要点で、そこを飛ばすと、切り替えて戻った
    /// ときだけ空のペインが残る。</summary>
    private async Task RebuildBrowserViewAsync(BrowserTab tab) {
        if (!_browserWorkspaces.Values.Any(w => w.Tabs.Contains(tab)) && !_browserTabs.Contains(tab))
            return;   // 落ちた直後に閉じられたタブ
        var url = BrowserDisplayMapper.CurrentUrl(tab.View.TryUrl(), tab.PendingUrl) ?? DefaultBrowserUrl;
        var dead = tab.View;
        var view = CreateBrowserView();
        view.Visibility = dead.Visibility;
        // 表示中のワークスペースのタブだけ器に居る（裏のワークスペースのタブは切替時に載せ直される）。
        ViewportTree.Replace(dead, view);
        try { dead.Dispose(); } catch { }
        tab.View = view;
        tab.PendingUrl = url;
        tab.RealizationStarted = false;
        tab.IsLoading = false;
        AttachBrowserView(tab, view);
        if (ReferenceEquals(_activeBrowserTab, tab))
            _browser.SetActiveView(view);
        if (IsTabShown(tab))
            await EnsureBrowserRealizedAsync(tab);
    }
    /// <summary>タブの CoreWebView2 に、このペインとしての振る舞いを結ぶ。
    /// <b>ここで結ばないと素の WebView2 の既定に落ちる</b>——とくに <c>NewWindowRequested</c> を
    /// 誰も扱わないと <c>target="_blank"</c> のリンクがツールバーの無い素っ気ない別窓で開く
    /// （<see cref="EditorSupportContextLinkBridge"/> に同じ罠の記録がある）。</summary>
    private void ConfigureBrowserCore(BrowserTab tab, CoreWebView2 core) {
        BrowserWebViewDefaults.Configure(core);
        core.ProcessFailed += (_, e) => OnBrowserProcessFailed(tab, e);
        core.NewWindowRequested += (_, e) => _ = BrowserNewWindowController.HandleAsync(
            e, created => created.SearchOrigin = tab.SearchOrigin);
        // window.close()。閉じると WebView2 を Dispose するので、通知の中から同期に呼ばない
        // （自分のイベントを配っている最中に足元を壊すことになる）。次のディスパッチへ回す。
        core.WindowCloseRequested += (_, _) =>
            Dispatcher.BeginInvoke(new Action(() => _ = CloseBrowserTabAsync(tab.Id)));
        core.NavigationStarting += (_, e) => OnBrowserNavigationStarting(tab, e);
        core.HistoryChanged += (_, _) => UpdateBrowserToolbar(tab);
        core.SourceChanged += (_, _) => {
            // 同一ページ内の遷移（History API）はナビゲーション完了が来ないので、ここで追う。
            if (ReferenceEquals(_activeBrowserTab, tab)) {
                if (!BrowserAddressSuggestions.IsEditing)
                    BrowserAddressSuggestions.SetText(BrowserDisplayMapper.CurrentUrl(
                        tab.View.TryUrl(), tab.PendingUrl) ?? string.Empty);
                // ★の対象（CurrentUrl）も一緒に進める。アドレス欄だけ追うと、題を打ち替えない SPA では
                // DocumentTitleChanged も来ないので、★の表示と Ctrl+D が前のページのまま取り残される。
                // 履歴には触らない経路なので、訪問回数が増えることはない。
                _vm.Browser.SetCurrentPage(
                    BrowserDisplayMapper.CurrentUrl(tab.View.TryUrl(), tab.PendingUrl), core.DocumentTitle);
                // ストアは SPA なので、拡張機能ページへの移動はここでしか分からない（§21.5.2）。
                EvaluateBrowserExtensionPrompt(tab);
            }
            UpdateBrowserToolbar(tab);
            // History APIによる同一ドキュメント内の遷移は NavigationCompleted が来ないことがある。
            // 読み込み中は前の所属を保持し、完了後だけBrowser配下のドメインを更新する。
            if (!tab.IsLoading)
                UpdateBrowserTab(tab, commitNavigationUrl: true);
        };
        core.DocumentTitleChanged += (_, _) => {
            UpdateBrowserTab(tab);
            // タイトルはナビゲーション完了より後に確定することが多い。履歴の見出しをここで揃える
            // （訪問として数え直さない——同じページを見ているだけ）。
            if (ReferenceEquals(_activeBrowserTab, tab)) {
                _vm.Browser.UpdateCurrentTitle(
                    BrowserDisplayMapper.CurrentUrl(tab.View.TryUrl(), tab.PendingUrl), core.DocumentTitle);
                // 促しバーの見出しは題から作る。題が確定するのは遷移完了より後。
                EvaluateBrowserExtensionPrompt(tab);
            }
        };
        core.WebMessageReceived += (_, e) => OnBrowserWebMessageReceived(tab, e);
        core.FaviconChanged += OnBrowserFaviconChanged;
        core.DownloadStarting += BrowserDownloads.OnStarting;
        core.ContextMenuRequested += (_, e) => {
            OnBrowserContextMenuRequested(core, e);
            BrowserSupport.AddReviewThreadMenuItems(tab, core, e);   // PR のページ：コメント → 手元で開く（§42.3）
            BrowserSupport.AddPageCodeMenuItems(tab, core, e);       // 記事のコードブロック → 調べ始めた場所・ターミナル・エディタ（§41.8）
        };
        BrowserFind.Hook(core);
        BrowserConsoleWatch.LogFor(core).Changed += () => UpdatePageErrors(tab);
    }
    public void ScheduleBrowserRealize(BrowserTab? tab) {
        if (!IsPaneMaterialized(PaneKind.Browser))
            return;
        // 並べて映しているタブ（§24.131）は、選んでいなくても開く。
        foreach (var target in _browserTabs.Where(t => ReferenceEquals(t, tab) || Views.IsShown(t.Id)).Where(t => !t.RealizationStarted).ToList())
            Dispatcher.BeginInvoke( DispatcherPriority.Background, new Action(() => {
                    if (!target.RealizationStarted && IsTabShown(target) && IsPaneMaterialized(PaneKind.Browser))
                        _ = EnsureBrowserRealizedAsync(target);
                }));
    }
    /// <summary>いま画面に映すタブか（選んでいるタブか、並べて映しているタブ）。</summary>
    private bool IsTabShown(BrowserTab tab)
        => ReferenceEquals(_activeBrowserTab, tab) || (_browserTabs.Contains(tab) && Views.IsShown(tab.Id));
    public async Task CloseBrowserTabAsync(Guid id) {
        var index = _browserTabs.FindIndex(t => t.Id == id);
        if (index < 0)
            return;
        var wasActive = _activeBrowserTab?.Id == id;
        var tab = _browserTabs[index];
        if (tab.View.TryCore() is { } closing)
            closing.FaviconChanged -= OnBrowserFaviconChanged;
        var wasShown = Views.IsShown(id);
        ViewportTree.Detach(tab.View);
        tab.View.NavigationCompleted -= OnBrowserNavigationCompleted;
        tab.View.Dispose();
        _browserTabs.RemoveAt(index);
        _vm.Tabs.RemoveBrowserTab(id);
        Views.RemoveTab(id);
        if (!wasActive) {
            if (wasShown)
                Views.Rebuild();   // 並べていた 1 枚が抜けたので、残りで詰める
            return;
        }
        if (_browserTabs.Count == 0) {
            await CreateBrowserTabAsync(DefaultBrowserUrl);
            return;
        }
        // 並べて映していたなら、残って見えている 1 枚へ。
        if (Views.FocusedTabId is { } remaining && _browserTabs.Any(t => t.Id == remaining)) {
            Views.Rebuild();
            ActivateBrowserTab(remaining);
            return;
        }
        // 隣ではなく直前に見ていたタブへ（§24.44）
        ActivateBrowserTab(_browserTabs[TabCloseSuccessor.Pick(_browserTabs, index, t => t.LastSeenUtc)].Id);
    }
    /// <param name="followView">いま映っている区画に選択を合わせるだけ（タイル表示の組へは切り替えない）。</param>
    public void ActivateBrowserTab(Guid id, bool focusView = true, bool followView = false) {
        var tab = _browserTabs.FirstOrDefault(t => t.Id == id);
        if (tab is null)
            return;
        if ((!followView && Views.TileOf(id) != Views.ShownTile) || !Views.MarkFocused(id))
            Views.Activate(id, focusControl: false);
        if (_activeBrowserTab is { } leaving && !ReferenceEquals(leaving, tab))
            leaving.LastShownUtc = DateTime.UtcNow;   // ここから裏に回る
        _tabs.MarkActive(tab);   // 見た時刻・選んでいるタブ・Ctrl+Tab の並び・棚（§24.29・§24.65）
        MarkBrowserTabShown(tab);
        _browser.SetActiveView(tab.View);
        _vm.Tabs.ActivateBrowserTab(id);
        var url = BrowserDisplayMapper.CurrentUrl(tab.View.TryUrl(), tab.PendingUrl);
        BrowserAddressSuggestions.SetText(url ?? string.Empty);
        // 題は CurrentTitle から読む——まだ実体化していない復元タブの DocumentTitle は空で、
        // 生で読むと軌跡にはホスト名だけの地点が**残り**、ツールバーの題は消える。
        RecordTrailBrowser(url, tab.CurrentTitle);
        // ★の状態・戻る/進むの活性・読み込み中は「今見ているタブ」のもの。切替のたびに揃える
        // （切り替えただけで訪問回数は増やさない）。
        _vm.Browser.SetCurrentPage(url, tab.CurrentTitle);
        // 促しバーは「いま見ているタブ」のもの（裏のタブがストアでも出さない）。
        EvaluateBrowserExtensionPrompt(tab);
        UpdateBrowserToolbar(tab);
        if (focusView)
            tab.View.Focus();
        ScheduleBrowserRealize(tab);
        WatchActiveLocalPage();
        SaveActiveWorkspaceSnapshot();
    }
    public void UpdateBrowserTab(BrowserTab? tab, bool commitNavigationUrl = false) {
        if (tab is null)
            return;
        // 覚えている題は空で潰さない（<see cref="BrowserTab.CurrentTitle"/>）。
        var title = tab.CurrentTitle;
        tab.Title = title;
        _vm.Tabs.UpdateBrowserTab(
            tab.Id,
            title,
            BrowserUrlOf(tab),
            commitNavigationUrl);
        SaveActiveWorkspaceSnapshot();
    }
    private async void OnBrowserFaviconChanged(object? sender, object? e) {
        if (sender is not Microsoft.Web.WebView2.Core.CoreWebView2 coreWebView2)
            return;
        var tab = _browserTabs.FirstOrDefault(t => ReferenceEquals(t.View.TryCore(), coreWebView2));
        if (tab is null)
            return;
        await RefreshBrowserTabIconAsync(tab);
    }
    public async Task RefreshBrowserTabIconAsync(BrowserTab tab) {
        if (tab.View.TryCore() is not { } faviconCore)
            return;
        var icon = await _tabIcons.GetBrowserIconAsync(
            faviconCore, BrowserDisplayMapper.CurrentUrl(tab.View.TryUrl(), tab.PendingUrl));
        _vm.Tabs.UpdateTabIcon(tab.Id, icon);
    }

    /// <summary>ブラウザペインの「道具としての手触り」——ツールバーの状態、アドレス欄の候補、
    /// ブックマークと履歴、ページ内検索、ズーム、ダウンロード、キーボード、そして右クリックからの
    /// <b>素材の流れ</b>（設計書 §23.3 の共通語彙「〜へ送る」）。
    ///
    /// <para>タブの生成・切替・遷移そのものは <c>ShellWindow.Browser.cs</c> 側にある。</para></summary>
    private BrowserFindController? _browserFindController;
    private BrowserDownloadController? _browserDownloadController;
    private BrowserFindController BrowserFind
        => _browserFindController ??= new BrowserFindController(
            _vm.Browser,
            Dispatcher,
            () => ActiveBrowserCore,
            BrowserFindBox,
            () => EnsurePaneVisibleOrSwapTopLeft(PaneKind.Browser),
            () => ActiveBrowserView?.Focus());
    private BrowserDownloadController BrowserDownloads
        => _browserDownloadController ??= new BrowserDownloadController(_vm.Browser, Dispatcher);
    private BrowserAddressSuggestionController? _browserAddressSuggestions;
    public BrowserAddressSuggestionController BrowserAddressSuggestions
        => _browserAddressSuggestions ??= new BrowserAddressSuggestionController(
            _vm.Browser,
            () => BrowserDisplayMapper.CurrentUrl(
                _activeBrowserTab?.View.TryUrl(), _activeBrowserTab?.PendingUrl),
            NavigateBrowser);

    public void InitializeBrowserChrome() {
        var vm = _vm.Browser;
        vm.OpenUrlRequested += (_, request) => _ = OpenBrowserLibraryUrlAsync(request.Url, request.NewTab);
        vm.OpenFileInEditorRequested += (_, path) => _ = OpenFileInNewEditorTabAsync(path);
        vm.FindChanged += (_, _) => _ = BrowserFind.ApplyAsync();
        vm.FindStepRequested += (_, step) => BrowserFind.Step(step);
        InitializeBrowserExtras();
    }

    /// <summary>上の帯ができた（ペインが初めて見えた）。帯の部品に結ぶものはここで結ぶ。</summary>
    public void AttachChrome(IBrowserPaneChrome chrome) {
        _chrome = chrome;
        // ツールバーのドロップダウンは押し直しで閉じたい。閉じた時刻を覚えておかないと
        // 「押し下げで閉じる→Click で開き直す」でトグルにならない（OnBrowser*Toggle）。
        TrackPopupClose(chrome.DownloadsPopup);
        TrackPopupClose(chrome.LibraryPopup);
        TrackPopupClose(chrome.HistoryPopup);
        TrackPopupClose(chrome.ExtensionsPopup);
        TrackPopupClose(chrome.PasswordsPopup);
        BrowserAddressSuggestions.Attach(chrome.AddressBox, chrome.SuggestList);
    }

    // ── ツールバーのドロップダウン（ダウンロード・ブックマーク・履歴・拡張機能・パスワード） ──
    // 開けるのは ToggleButton の素の動き。ここは「開いている最中に押したら閉じる」だけを受け持つ
    // （なぜマウスアップで受けるかは SuppressPopupReopen の説明にある）。
    public void OnBrowserDownloadsToggle(object sender, MouseButtonEventArgs e) => SuppressPopupReopen(sender, e, BrowserDownloadsPopup);
    public void OnBrowserLibraryToggle(object sender, MouseButtonEventArgs e) {
        _vm.Browser.IsHistoryOpen = false;
        SuppressPopupReopen(sender, e, BrowserLibraryPopup);
    }
    public void OnBrowserHistoryToggle(object sender, MouseButtonEventArgs e) {
        _vm.Browser.IsLibraryOpen = false;
        SuppressPopupReopen(sender, e, BrowserHistoryPopup);
    }
    public void OnBrowserExtensionsToggle(object sender, MouseButtonEventArgs e) => SuppressPopupReopen(sender, e, BrowserExtensionsPopup);
    public void OnBrowserPasswordsToggle(object sender, MouseButtonEventArgs e) => SuppressPopupReopen(sender, e, BrowserPasswordsPopup);

    /// <summary>ブックマークバーの « » と右クリックから、ブックマーク一覧（🔖）を開く。
    /// 帯に入り切らない項目へ辿る道はここ1本にしてある（帯そのものは横スクロールしない）。</summary>
    public void OnBrowserBookmarkBarOverflow(object sender, RoutedEventArgs e) {
        _vm.Browser.IsHistoryOpen = false;
        _vm.Browser.IsLibraryOpen = true;
    }

    /// <summary>帯から落ちた一枚の項目にカーソルが来た。開け閉ての規則そのものは VM 側
    /// （<see cref="BrowserBookmarkMenuItemViewModel.Enter"/>）に置いてあるので、ここは伝えるだけ
    /// ——同じ段の開いている一枚を畳み、フォルダーなら横へもう一枚開く。</summary>
    public void OnBrowserBookmarkMenuItemEnter(object sender, MouseEventArgs e) {
        if (sender is FrameworkElement { DataContext: BrowserBookmarkMenuItemViewModel item })
            item.Enter();
    }

    /// <summary>帯から落ちた一枚の項目を押した。リンクは開き、フォルダーは横へ開く
    /// （カーソルで開くのと同じ動き——触れずに押した人にも同じ結果を返す）。</summary>
    public void OnBrowserBookmarkMenuItemClick(object sender, RoutedEventArgs e) {
        if (sender is not FrameworkElement { DataContext: BrowserBookmarkMenuItemViewModel item })
            return;
        if (item.IsFolder)
            item.Enter();
        else
            _vm.Browser.OpenBookmarkMenuItemCommand.Execute(item);
    }

    /// <summary>取り込みを開く（§21.5.4）。入口が2つ（ブックマーク一覧と鍵の一覧）あるのは、
    /// 取り込む中身がその両方に跨がるから。<b>開く前に呼び出し元のポップアップを閉じる</b>——
    /// どちらも <c>StaysOpen="False"</c> なので、重なったまま出すと下の1枚が居座って操作を食う。</summary>
    public void OnBrowserImportOpen(object sender, RoutedEventArgs e) {
        _vm.Browser.IsLibraryOpen = false;
        _vm.Browser.IsHistoryOpen = false;
        _vm.Browser.IsPasswordsOpen = false;
        _vm.Browser.Import.IsOpen = true;
    }

    // ── アドレス欄 ─────────────────────────────────────────────────────
    /// <summary>アドレス欄へフォーカスして全選択する（Ctrl+L・新しいタブ）。</summary>
    private void FocusBrowserAddress() {
        EnsurePaneVisibleOrSwapTopLeft(PaneKind.Browser);
        var addressBox = Chrome.AddressBox;
        addressBox.Focus();
        addressBox.SelectAll();
    }
    public void OnBrowserAddressTextChanged(object sender, TextChangedEventArgs e)
        => BrowserAddressSuggestions.OnTextChanged();
    public void OnBrowserAddressKeyDown(object sender, KeyEventArgs e)
    {
        if (Chrome.AddressBox.Text.Length == 0 && !_vm.Browser.IsSuggestionsOpen && StartPage.HandleAddressKey(e.Key)) {
            e.Handled = true;
            return;
        }
        BrowserAddressSuggestions.HandleKey(e);
    }
    public void OnBrowserAddressLostFocus(object sender, RoutedEventArgs e)
        => BrowserAddressSuggestions.OnLostFocus();

    /// <summary>ブックマーク／履歴／候補の行を開く。</summary>
    public async Task OpenBrowserLibraryUrlAsync(string url, bool newTab) {
        EnsurePaneVisibleOrSwapTopLeft(PaneKind.Browser);
        if (newTab || _activeBrowserTab is null) {
            await CreateBrowserTabAsync(url);
            SaveActiveWorkspaceSnapshot();
            return;
        }
        await NavigateBrowserAsync(url);
    }

    // ── ツールバーの状態 ───────────────────────────────────────────────
    /// <summary>戻る/進むの活性・読み込み中・ズーム率を、<b>いま見ているタブ</b>から取り直す。</summary>
    private void UpdateBrowserToolbar(BrowserTab? tab) {
        if (tab is null || !ReferenceEquals(tab, _activeBrowserTab))
            return;
        BrowserDisplayMapper.ApplyToolbar(
            _vm.Browser, tab.View.TryCore(), tab.IsLoading, tab.View.ZoomFactor);
        StartPage.Update();
        UpdatePageErrors(tab);
    }

    // ── ページのエラーの印（Zen 1.26 の Developer Mode） ─────────────────────
    /// <summary>いま見ているローカルのページが出した例外とエラーの数を、見出しの印に出す。開発サーバーのページが裏で壊れていることが、
    /// Claude に聞かなくても周辺視野で分かるように。ほかのサイトでは数えない（サインインしたページの中身を拾わない）。</summary>
    private void UpdatePageErrors(BrowserTab tab) {
        if (!ReferenceEquals(tab, _activeBrowserTab))
            return;
        var core = tab.View.TryCore();
        var errors = core is not null && BrowserSupport.IsLocalPage(core.Source)
            ? BrowserConsoleWatch.LogFor(core).PageErrors()
            : [];
        _vm.Browser.PageErrorCount = errors.Count;
        _vm.Browser.PageErrorToolTip = errors.Count == 0 ? "" : string.Join("\n", errors.Take(3).Select(e =>
            $"[{e.Kind}] {e.Text}" + (e.Line > 0 ? $"  ({e.Url}:{e.Line})" : e.Url.Length > 0 ? $"  ({e.Url})" : "")))
            + "\n\n押すと DevTools を開きます";
    }

    /// <summary>エラーの印を押した：いま見ているページの DevTools を開く。</summary>
    public void OnBrowserPageErrorsClick(object sender, RoutedEventArgs e) {
        if (ActiveBrowserView?.TryCore() is { } core)
            core.OpenDevToolsWindow();
        else
            ToastService.Info("DevTools を開けませんでした（ページがまだ読み込まれていません）");
    }

    public void OnBrowserHome(object sender, RoutedEventArgs e) => NavigateBrowser(DefaultBrowserUrl);

    // ── ズーム ─────────────────────────────────────────────────────────
    /// <summary>表示倍率を段階的に変える（0 でリセット）。WebView2 の既定は Ctrl+ホイールのみなので、
    /// キーボードからも同じ段階で動かせるようにする。</summary>
    private void ZoomBrowser(int step) {
        if (ActiveBrowserView is not { } view)
            return;
        view.ZoomFactor = Math.Round(BrowserZoomPolicy.NextFactor(view.ZoomFactor, step), 2);
        UpdateBrowserToolbar(_activeBrowserTab);
    }
    public void OnBrowserZoomReset(object sender, RoutedEventArgs e) => ZoomBrowser(0);

    // ── ページ内検索（Ctrl+F） ─────────────────────────────────────────
    public void OnBrowserFindClose(object sender, RoutedEventArgs e) => BrowserFind.Close();
    public void OnBrowserFindKeyDown(object sender, KeyEventArgs e) => BrowserFind.HandleKey(e);

    // ── ダウンロード ───────────────────────────────────────────────────
    // ── キーボード ─────────────────────────────────────────────────────
    /// <summary>ブラウザペインにフォーカスがあるときのキー。ブラウザの慣習（F5・Alt+←→・Ctrl+L/F/D/T/W）を
    /// そのまま効かせる。<b>処理したら true</b> を返し、アプリ全体のキーバインドへは渡さない。</summary>
    public bool HandleBrowserKey(KeyEventArgs e) {
        if (!IsBrowserFocused())
            return false;
        switch (BrowserChromePolicy.ResolveKeyboardAction(
            e.Key, e.SystemKey, Keyboard.Modifiers, _vm.Browser.IsFindOpen)) {
            case BrowserKeyboardAction.Reload:
                OnBrowserReload(window.Window, new RoutedEventArgs());
                break;
            case BrowserKeyboardAction.NavigateBack:
                BrowserNavigateHistory(back: true);
                break;
            case BrowserKeyboardAction.NavigateForward:
                BrowserNavigateHistory(back: false);
                break;
            case BrowserKeyboardAction.FocusAddress:
                FocusBrowserAddress();
                break;
            case BrowserKeyboardAction.OpenFind:
                BrowserFind.Open();
                break;
            case BrowserKeyboardAction.FindNext:
                BrowserFind.Step(1);
                break;
            case BrowserKeyboardAction.FindPrevious:
                BrowserFind.Step(-1);
                break;
            case BrowserKeyboardAction.ToggleBookmark:
                _vm.Browser.ToggleBookmark();
                break;
            case BrowserKeyboardAction.ToggleBookmarkBar:
                _vm.Browser.ToggleBookmarkBar();
                break;
            case BrowserKeyboardAction.ZoomIn:
                ZoomBrowser(1);
                break;
            case BrowserKeyboardAction.ZoomOut:
                ZoomBrowser(-1);
                break;
            case BrowserKeyboardAction.ZoomReset:
                ZoomBrowser(0);
                break;
            case BrowserKeyboardAction.CloseFind:
                BrowserFind.Close();
                break;
            case null:
                return false;
        }
        e.Handled = true;
        return true;
    }
    /// <summary>ブラウザペイン（アドレス欄・検索バー・WebView2 のどれか）にフォーカスがあるか。</summary>
    private bool IsBrowserFocused()
        => BrowserPane.IsKeyboardFocusWithin || FocusedPane == PaneKind.Browser;

    // ── 右クリック（素材の流れ） ───────────────────────────────────────
    /// <summary>ページの右クリックメニューに Loomo の項目を足す。選択テキストとリンクは頻度が高いので
    /// 先頭へ、ページ全体に効くものは「Loomo」サブメニューへ畳む（Chromium 既定の項目は残す）。</summary>
    private void OnBrowserContextMenuRequested(CoreWebView2 core, CoreWebView2ContextMenuRequestedEventArgs e)
        => BrowserContextMenuBuilder.AddItems(
            core, e, Dispatcher,
            link => {
                _ = CreateBrowserTabAsync(link);
                SaveActiveWorkspaceSnapshot();
            },
            OpenUrlInDetachedWindow,
            () => _ = SendBrowserPageToEditorAsync(),
            _vm.Browser.IsBookmarked,
            _vm.Browser.BookmarkBarMenuText,
            _vm.Browser.ToggleBookmark,
            _vm.Browser.ToggleBookmarkBar,
            BrowserFind.Open,
            url => {
                try { Clipboard.SetText(url); } catch { /* クリップボード占有中は無視 */ }
            },
            url => {
                try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
                catch { ToastService.Error("既定のブラウザを起動できませんでした。"); }
            },
            BrowserScreen.BrowserScreenToClaudeAction());

    /// <summary>表示中のページを Markdown にしてエディタタブで開く（読む・引用する・貼り直すための素材化）。
    /// 拡張子を .md にしてあるので、そのまま EditorSupport のプレビューにも載る。</summary>
    private async Task SendBrowserPageToEditorAsync() {
        if (ActiveBrowserCore is not { } core)
            return;
        var result = await BrowserPageMarkdown.SendToEditorAsync(
            core, _editor, () => EnsurePaneVisibleOrSwapTopLeft(PaneKind.Editor));
        if (result.ErrorMessage is { } error) {
            ToastService.Error($"ページを読み取れませんでした: {error}");
            return;
        }
        if (!result.HasContent) {
            ToastService.Info("本文として取り出せる内容がありませんでした。");
        }
    }

    /// <summary>ブラウザペインの<b>拡張機能</b>と<b>保存済みログイン情報</b>（設計書 §21.5.2）。
    ///
    /// <para>どちらも WebView2 の<b>プロファイル</b>（＝アプリ単位で共有している
    /// <c>%APPDATA%/Loomo/WebView2</c>）に属する話で、タブ1枚の都合ではない。プロファイルへ触るには
    /// 実体化済みの <c>CoreWebView2</c> が要るので、ここはシェルの仕事になる——VM 側
    /// （<see cref="BrowserViewModel"/>）は一覧と入力だけを持ち、実行はイベントでこちらへ委ねる
    /// （ブックマークやダウンロードと同じ分担）。</para>
    /// </summary>
    private readonly BrowserExtensionStore _extensionStore = new();
    /// <summary>促しバーを × で閉じられた拡張機能。別のページへ移れば忘れる（その場限りの黙認）。</summary>
    private readonly BrowserExtensionPromptState _extensionPromptState = new();

    private BrowserExtensionPopupController? _extensionPopupController;

    private void InitializeBrowserExtras() {
        var vm = _vm.Browser;
        vm.ExtensionsRefreshRequested += (_, _) => _ = RefreshBrowserExtensionsAsync();
        vm.ExtensionInstallRequested += (_, input) => _ = InstallBrowserExtensionFromStoreAsync(input);
        vm.ExtensionFolderInstallRequested += (_, _) => _ = InstallBrowserExtensionFromFolderAsync();
        vm.ExtensionEnableChanged += (_, item) => _ = SetBrowserExtensionEnabledAsync(item);
        vm.ExtensionRemoveRequested += (_, item) => _ = RemoveBrowserExtensionAsync(item);
        vm.ExtensionPopupRequested += (_, item) =>
        {
            if (item.PopupUrl is { Length: > 0 } url)
                _ = ExtensionPopupController.OpenAsync(url);
        };
        vm.ExtensionStoreInstallRequested += (_, _) => _ = InstallBrowserExtensionFromCurrentPageAsync();
        vm.ExtensionPromptDismissed += (_, _) => OnBrowserExtensionPromptDismissed();
        vm.PasswordsRefreshRequested += (_, _) => _ = LoadSavedPasswordsAsync();
        vm.PasswordsClearRequested += (_, _) => _ = ClearSavedPasswordsAsync();
        BrowserImport.InitializeBrowserImport();
    }

    /// <summary>プロファイルを触るための足場。タブが1枚も実体化していないと <c>CoreWebView2</c> が無いので、
    /// 必要なら<b>いま開いているタブを実体化してから</b>返す（拡張機能の一覧を見たいだけで
    /// ブラウザを一度表示させられるのは不親切）。</summary>
    public async Task<CoreWebView2Profile?> EnsureBrowserProfileAsync() {
        var tab = _activeBrowserTab ?? _browserTabs.FirstOrDefault();
        if (tab is null)
            return null;
        await EnsureBrowserRealizedAsync(tab);
        return tab.View.TryCore()?.Profile;
    }

    // ── 拡張機能 ───────────────────────────────────────────────────────
    private async Task RefreshBrowserExtensionsAsync() {
        var vm = _vm.Browser;
        if (await EnsureBrowserProfileAsync() is not { } profile) {
            vm.ExtensionStatus = "ブラウザタブを開くと一覧を取得します。";
            return;
        }
        try {
            var installed = await profile.GetBrowserExtensionsAsync();
            // 登録の途中は展開中フォルダーを孤児と誤認するので、その間は掃除しない。
            if (!vm.IsExtensionsBusy)
                _extensionStore.CleanOrphanFolders();
            var records = _extensionStore.LoadRecords();
            vm.SetExtensions(installed.Select(extension => BrowserExtensionDisplayMapper.Map(extension, records)).ToArray());
            vm.ExtensionStatus = installed.Count == 0
                ? "拡張機能はまだありません。ストアの URL か ID、または展開済みフォルダーから追加できます。"
                : "";
        }
        catch (Exception ex) {
            vm.ExtensionStatus = $"一覧を取得できませんでした: {ex.Message}";
        }
    }

    // ── ストアから追加する（本線） ─────────────────────────────────────
    /// <summary>ストアの拡張機能ページを開いたら促しバーを出し、ページ側のボタンも横取りする。
    /// ストアは SPA なので、ページ内の遷移（<c>SourceChanged</c>）でも呼ばれる。</summary>
    private void EvaluateBrowserExtensionPrompt(BrowserTab tab) {
        if (!ReferenceEquals(_activeBrowserTab, tab))
            return;
        var vm = _vm.Browser;
        if (!BrowserExtensionStore.TryParseStoreDetail(BrowserUrlOf(tab), out var storeId, out _)) {
            vm.CloseExtensionPrompt();
            return;
        }
        // ページ側のボタンの横取りは、バーを閉じられていても続ける（閉じたのは促しであって、
        // ストアの「追加」を押す気が無くなったわけではない）。
        if (tab.View.TryCore() is { } core)
            _ = core.ExecuteScriptAsync(BrowserExtensionScripts.StoreInstallHook);
        // 別の拡張機能のページへ移ったら、前のページで閉じたことは忘れる。
        if (!_extensionPromptState.ShouldShow(storeId))
            return;
        var installed = _extensionStore.LoadRecords().Any(record =>
            string.Equals(record.StoreId, storeId, StringComparison.OrdinalIgnoreCase));
        vm.ShowExtensionPrompt(
            BrowserExtensionDisplayMapper.StoreName(tab.View.TryCore()?.DocumentTitle), installed);
    }

    /// <summary>× で閉じられたら、そのページにいる間は出し直さない。</summary>
    private void OnBrowserExtensionPromptDismissed() {
        _extensionPromptState.Dismiss(
            BrowserExtensionStore.TryParseStoreDetail(BrowserUrlOf(_activeBrowserTab), out var storeId, out _) ? storeId : null);
    }

    private BrowserExtensionPopupController ExtensionPopupController => _extensionPopupController ??=
        new BrowserExtensionPopupController(
            Chrome.ExtensionPopup,
            Chrome.ExtensionPopupHost,
            CreateWebViewCreationProperties,
            OpenExtensionPageInBrowserTab,
            message => _vm.Browser.ExtensionStatus = message);

    /// <summary>ページ側のボタンからの合図を受ける。<b>ID は URL から取り直す</b>——
    /// ページから渡された値を信用して導入先を決めない。
    ///
    /// <para>合図の<b>出どころも見る</b>（<c>e.Source</c> がストアの拡張機能ページか）。
    /// この合図はタブの中のどのフレームからも送れるので、見ない場合はストアのページに載った
    /// 第三者の iframe が<b>クリック無しに導入を起こせる</b>——横取りしているのは
    /// 「使う側がストアの追加ボタンを押した」という出来事であって、ページからの依頼ではない。</para></summary>
    private void OnBrowserWebMessageReceived(BrowserTab tab, CoreWebView2WebMessageReceivedEventArgs e) {
        if (TryHandleBrowserGesture(tab, e))
            return;
        // タブで開いた設定画面も、その中から別のページ（説明ページ・別の設定タブ）を開こうとする。
        if (ExtensionPageBridgeService.TryReadOpenRequest(e.WebMessageAsJson, e.Source, out var target)) {
            OpenExtensionPageInBrowserTab(target);
            return;
        }
        if (!BrowserExtensionMessagePolicy.IsStoreInstallRequest(e.WebMessageAsJson, e.Source))
            return;
        if (ReferenceEquals(_activeBrowserTab, tab))
            _ = InstallBrowserExtensionFromCurrentPageAsync();
    }

    /// <summary>いま見ているストアページの拡張機能を入れる（促しバーの「追加」とページ側のボタンの共通の口）。</summary>
    private async Task InstallBrowserExtensionFromCurrentPageAsync() {
        var url = BrowserUrlOf(_activeBrowserTab);
        if (!BrowserExtensionStore.TryParseStoreDetail(url, out _, out _)) {
            ToastService.Info("拡張機能のページで押してください。");
            return;
        }
        _vm.Browser.CloseExtensionPrompt();
        ToastService.Info("拡張機能を取得しています…");
        await InstallBrowserExtensionFromStoreAsync(url!);
        // 一覧は閉じてあるので、失敗の理由は状態文に書かれても<b>誰も見ていない</b>。
        // 文言で選り分けず、残っている状態文はそのままトーストへ出す（成功なら空になっている）。
        if (_vm.Browser.ExtensionStatus is { Length: > 0 } status)
            ToastService.Error(status);
    }

    /// <summary>ストアの URL か ID から入れる。crx を取って展開し、そのフォルダーを登録する
    /// （<c>AddBrowserExtensionAsync</c> は展開済みフォルダーしか受け付けない）。</summary>
    private async Task InstallBrowserExtensionFromStoreAsync(string input) {
        await BrowserExtensionInstallController.InstallFromStoreAsync(
            _vm.Browser, _extensionStore, input, EnsureBrowserProfileAsync,
            CompleteBrowserExtensionInstallAsync);
    }

    /// <summary>展開済みフォルダーを選んで入れる（自分で作った拡張機能・手元で展開した crx）。
    /// <b>フォルダーは複製しない</b>——使う側の持ち物で、更新もその場で行われるべきものだから。</summary>
    private async Task InstallBrowserExtensionFromFolderAsync() {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = "拡張機能のフォルダー（manifest.json のある場所）" };
        if (dialog.ShowDialog(window.Window) != true)
            return;
        await BrowserExtensionInstallController.InstallFromFolderAsync(
            _vm.Browser, _extensionStore, dialog.FolderName, EnsureBrowserProfileAsync,
            CompleteBrowserExtensionInstallAsync);
    }

    private async Task CompleteBrowserExtensionInstallAsync(BrowserExtensionRegistration registration) {
        await RefreshBrowserExtensionsAsync();
        _vm.Browser.ExtensionInput = "";
        // 内容スクリプトは<b>次に読み込むページから</b>入る。開いたままのページで何も起きないのを
        // 「入っていない」と読まれないように、ここで言っておく。
        var presentation = BrowserExtensionDisplayMapper.Install(registration);
        ToastService.Success(presentation.SuccessMessage);
        // 出所を書けなかったとき（記録ファイルが壊れている等）は黙らない——拡張機能は動くが、
        // ボタンも設定画面も出ず、掃除も止まったままになる。
        if (presentation.StatusWarning is { } warning)
            _vm.Browser.ExtensionStatus = warning;
    }

    /// <summary>有効/無効を WebView2 へ流す。<b>通らなかったらチェックを戻す</b>——
    /// 表示だけ切り替わったままだと、無効にしたつもりの拡張機能が動き続ける
    /// （しかも次の一覧の取り直しで黙って元へ戻り、操作が無かったことになる）。</summary>
    private async Task SetBrowserExtensionEnabledAsync(BrowserExtensionViewModel item) {
        var requested = item.IsEnabled;
        var error = await EnsureBrowserProfileAsync() is { } profile
            ? await BrowserExtensionManager.SetEnabledAsync(profile, item.Id, requested)
            : "切り替えられませんでした（拡張機能が見つかりません）。";
        if (error is not null) {
            item.RevertEnabled(!requested);
            _vm.Browser.ExtensionStatus = error;
        }
    }

    private async Task RemoveBrowserExtensionAsync(BrowserExtensionViewModel item) {
        if (await EnsureBrowserProfileAsync() is not { } profile)
            return;
        try {
            // 実体フォルダーの後始末は、こちらが展開したものだけ（フォルダー指定のものは残す）。
            // <b>導入の最中は掃除しない</b>——記録が書かれるのは登録が済んだ後なので、展開中の
            // フォルダーが「記録に無い＝取り残し」に見えて、入れている最中のものを消してしまう
            // （一覧の取り直しと同じ用心。掃除は次に一覧を開いたときに回ってくる）。
            var removed = await BrowserExtensionManager.RemoveAsync(
                _extensionStore, profile, item.Id, cleanFolders: !_vm.Browser.IsExtensionsBusy);
            if (!removed)
                return;
            await RefreshBrowserExtensionsAsync();
            ToastService.Info($"「{item.Name}」を削除しました。");
        } catch (Exception ex) {
            _vm.Browser.ExtensionStatus = $"削除できませんでした: {ex.Message}";
        }
    }

    /// <summary>拡張機能のページから頼まれた行き先を、部屋のブラウザタブで開く。
    /// ポップアップは畳む——開いたページの上に小窓が残ると、どちらを見ているのか分からなくなる。</summary>
    private void OpenExtensionPageInBrowserTab(string url) {
        if (_chrome is { } chrome)
            chrome.ExtensionPopup.IsOpen = false;
        _vm.Browser.IsExtensionsOpen = false;
        _ = OpenBrowserLibraryUrlAsync(url, newTab: true);
    }

    // ── 保存済みログイン情報 ───────────────────────────────────────────
    /// <summary>一覧を読む。<b>UI スレッドから外す</b>——DB のコピー・SQLite・復号が入るので、
    /// 一覧を開いた瞬間に部屋ごと固まって見える。</summary>
    private async Task LoadSavedPasswordsAsync() {
        var vm = _vm.Browser;
        vm.PasswordStatus = "読み込んでいます…";
        var result = await Task.Run(() => SavedPasswordStore.ForUserDataFolder(WebViewUserDataFolder).Load());
        // 読んでいる間に閉じられていたら、平文を VM へ載せない。
        if (!vm.IsPasswordsOpen)
            return;
        vm.SetPasswords(result.Items.Select(item => new SavedPasswordViewModel {
            Origin = item.Origin, Host = item.Host, Username = item.Username, Password = item.Password,
        }).ToArray(), result.Error);
    }

    /// <summary>保存済みのログイン情報を全部消す。<b>消すのはブラウザ自身にやらせる</b>——
    /// Login Data は稼働中の WebView2 が掴んでいて、こちらから書き換えるとプロファイルを壊す。</summary>
    private async Task ClearSavedPasswordsAsync() {
        if (Dialogs.Message(window.Window,
                "このブラウザに保存されたログイン情報をすべて削除します。元に戻せません。",
                "保存済みのログイン情報を削除", MessageBoxButton.OKCancel, MessageBoxImage.Warning)
            != MessageBoxResult.OK)
            return;
        if (await EnsureBrowserProfileAsync() is not { } profile) {
            _vm.Browser.PasswordStatus = "ブラウザタブを開いてから実行してください。";
            return;
        }
        try {
            await profile.ClearBrowsingDataAsync(CoreWebView2BrowsingDataKinds.PasswordAutosave);
            await LoadSavedPasswordsAsync();
            ToastService.Info("保存済みのログイン情報を削除しました。");
        } catch (Exception ex) {
            _vm.Browser.PasswordStatus = $"削除できませんでした: {ex.Message}";
        }
    }

    /// <summary>ブラウザペインのコマンド（<c>browser.*</c>）とマウスジェスチャー（§24.105）。
    /// ジェスチャーはキーと同じコマンド Id を呼ぶだけ——実体はここ（とキーボードの id→アクション表）に 1 つ。</summary>
    /// <summary>ジェスチャーの仕込みを入れる。<b>最初の遷移より先に</b>（ドキュメント生成時の仕込みなので）。
    /// 切っているときは入れない——入れておくと、右ドラッグの後のメニューを黙って止めてしまう。</summary>
    private async Task InstallBrowserGestureScriptAsync(CoreWebView2 core) {
        if (!_settings.MouseGestures.Enabled)
            return;
        try {
            await core.AddScriptToExecuteOnDocumentCreatedAsync(BrowserMouseGesture.Script);
        } catch {
            // 仕込めなくてもページは普通に見られる。
        }
    }

    /// <summary>ページから届いたジェスチャーの合図なら実行して true。</summary>
    private bool TryHandleBrowserGesture(BrowserTab tab, CoreWebView2WebMessageReceivedEventArgs e) {
        if (!BrowserMouseGesture.TryRead(e.WebMessageAsJson, BrowserMouseGesture.Token, out var gesture))
            return false;
        // 描いたタブを前提にしたコマンド（コピー・戻る・閉じる）なので、見ていないタブからの合図は捨てる。
        if (!_settings.MouseGestures.Enabled || !ReferenceEquals(_activeBrowserTab, tab))
            return true;
        if (BrowserMouseGesture.Resolve(_settings.MouseGestures.Bindings, gesture) is not { } id) {
            ToastService.Info($"ジェスチャー {BrowserMouseGesture.Arrows(gesture)} には何も割り当てられていません。");
            return true;
        }
        if (keyboard()?.TryExecute(id) != true)
            ToastService.Warning($"ジェスチャー {BrowserMouseGesture.Arrows(gesture)} のコマンド「{id}」は見つかりません。");
        return true;
    }

    /// <summary>表示中のページを <c>[題](URL)</c>（テキスト）と <c>&lt;a&gt;</c>（HTML）の 2 形で写す。
    /// Teams・Outlook へ貼ればリンク、エディタへ貼れば Markdown（§24.46 と同じ組み立て）。</summary>
    public void CopyActiveBrowserLink() {
        var tab = _activeBrowserTab;
        var url = BrowserUrlOf(tab);
        var title = tab?.View.TryCore()?.DocumentTitle is { Length: > 0 } documentTitle ? documentTitle : tab?.Title;
        if (BrowserTabLink.Markdown(title, url) is not { } markdown) {
            ToastService.Info("このページのリンクは写せません。");
            return;
        }
        ClipboardText.SetLink(markdown, BrowserTabLink.Html(title, url)!);
        ToastService.Success($"リンクをコピーしました：{markdown}");
    }

    public void CopyActiveBrowserUrl() {
        if (BrowserTabLink.Url(BrowserUrlOf(_activeBrowserTab)) is not { } url) {
            ToastService.Info("このページの URL は写せません。");
            return;
        }
        ClipboardText.Set(url);
        ToastService.Success($"URL をコピーしました：{url}");
    }

    /// <summary>設定から足したスクリプトのコマンド（§24.106）の実体。Id が無ければ null（キーの実行表が訊いてくる）。
    /// 走らせるときに設定を引き直すので、スクリプトを書き換えたら次の 1 回から効く。</summary>
    public Action? BrowserScriptCommandAction(string id)
        => id.StartsWith(BrowserScriptCommand.IdPrefix, StringComparison.Ordinal)
           && _settings.BrowserScripts.Any(c => c.Id == id)
            ? () => _ = RunBrowserScriptCommandAsync(id)
            : null;

    /// <summary>表示中のページでスクリプトを走らせる。先にページへフォーカスを渡す——<c>navigator.clipboard</c> は
    /// フォーカスの無い文書からは書けないので、パレットから呼んだときにブックマークレットのコピーが落ちる。</summary>
    public async Task RunBrowserScriptCommandAsync(string id) {
        if (_settings.BrowserScripts.FirstOrDefault(c => c.Id == id) is not { } command)
            return;
        if (BrowserUserScript.Prepare(command.Script) is not { } script) {
            ToastService.Info($"「{CommandCatalog.BrowserScriptTitle(command)}」はスクリプトが空です。");
            return;
        }
        if (_activeBrowserTab?.View is not { } view || view.TryCore() is not { } core) {
            ToastService.Info("ブラウザでページを開いてから実行してください。");
            return;
        }
        try {
            view.Focus();
            await core.ExecuteScriptAsync(script);
        } catch (Exception ex) {
            ToastService.Error($"「{CommandCatalog.BrowserScriptTitle(command)}」を実行できませんでした：{ex.Message}");
        }
    }

    public void CloseActiveBrowserTab() {
        if (_activeBrowserTab is { } tab)
            _ = CloseBrowserTabAsync(tab.Id);
    }
}
