namespace sk0ya.Loomo.App.Views;
/// <summary>ShellWindow: ブラウザペイン（タブ管理・ナビゲーション・WebView2 遅延実体化）。
/// ツールバーの状態・ブックマーク・ページ内検索・ダウンロード・右クリックは
/// <see cref="ShellWindow"/> の BrowserChrome 側に分けてある。</summary>
public partial class ShellWindow {
    private BrowserTabRealizationController? _browserTabRealization;
    private BrowserTabRealizationController BrowserTabRealization
        => _browserTabRealization ??= new BrowserTabRealizationController(
            Dispatcher, CreateWebViewCreationProperties, RebuildBrowserViewAsync);
    private BrowserNewWindowController? _browserNewWindowController;
    private BrowserNewWindowController BrowserNewWindowController
        => _browserNewWindowController ??= new BrowserNewWindowController(
            url => CreateBrowserTab(url, navigateSelf: false), EnsureBrowserRealizedAsync, CloseBrowserTabAsync);
    /// <summary>そのタブが今いる URL。まだ何も無ければ開こうとしている URL へ落とす。</summary>
    private static string? BrowserUrlOf(BrowserTab? tab)
        => tab is null ? null : BrowserDisplayMapper.CurrentUrl(tab.View.TryUrl(), tab.PendingUrl);

    private void OnBrowserBack(object sender, RoutedEventArgs e) => BrowserNavigateHistory(back: true);
    private void OnBrowserForward(object sender, RoutedEventArgs e) => BrowserNavigateHistory(back: false);
    /// <summary>アクティブタブの履歴を1つ進退する。ツールバーのボタンと
    /// マウスの戻る/進むボタン（<see cref="OnShellPreviewMouseNavigate"/>）の共通の口。</summary>
    private void BrowserNavigateHistory(bool back)
        => BrowserNavigationCommand.NavigateHistory(ActiveBrowserView.TryCore(), back);
    /// <summary>更新／停止（読み込み中は停止として働く。ボタンは1つで、絵と説明が入れ替わる）。</summary>
    private void OnBrowserReload(object sender, RoutedEventArgs e)
        => BrowserNavigationCommand.ReloadOrStop(
            ActiveBrowserView.TryCore(), _activeBrowserTab?.IsLoading == true);
    private async void OnBrowserNewTab(object sender, RoutedEventArgs e) {
        await CreateBrowserTabAsync(DefaultBrowserUrl);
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
        BrowserNavigationCompletionController.Apply(
            tab,
            ReferenceEquals(_activeBrowserTab, tab),
            BrowserAddressBox.IsKeyboardFocusWithin,
            e.IsSuccess,
            url,
            title,
            _vm.Browser,
            completedTab => UpdateBrowserTab(completedTab, commitNavigationUrl: true),
            UpdateBrowserToolbar,
            completedTab => _ = RefreshBrowserTabIconAsync(completedTab),
            BrowserAddressSuggestions.SetText,
            RecordTrailBrowser,
            EvaluateBrowserExtensionPrompt,
            DateTime.UtcNow);
        if (ReferenceEquals(_activeBrowserTab, tab))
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
        if (!BrowserAddressBox.IsKeyboardFocusWithin)
            BrowserAddressSuggestions.SetText(e.Uri);
    }
    private async void NavigateBrowser(string text) => await NavigateBrowserAsync(text);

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
    /// （<see cref="Services.BrowserService.ShowAndNavigateRequested"/> のフック。フロントデバッグの CDP アタッチ前段）。</summary>
    private async Task ShowBrowserPaneAndNavigateAsync(string url) {
        EnsurePaneVisibleOrSwapTopLeft(PaneKind.Browser);
        FocusPane(PaneKind.Browser);
        await NavigateBrowserAsync(url);
    }
    private WebView2CompositionControl? ActiveBrowserView => _activeBrowserTab?.View;
    private BrowserWorkspaceTabs CurrentBrowserWorkspace
        => _tabs.CurrentBrowserWorkspace;
    private async Task<BrowserTab> CreateBrowserTabAsync( string url, Guid? requestedId = null, string? requestedTitle = null) {
        var tab = CreateBrowserTab(url, requestedId, requestedTitle);
        await EnsureBrowserRealizedAsync(tab);
        return tab;
    }
    /// <param name="navigateSelf">false のとき <see cref="BrowserTab.PendingUrl"/> を立てない
    /// ＝自分ではナビゲートしない。<c>target="_blank"</c> の受け皿のように、遷移を WebView2 側が
    /// 行うタブで二重ナビゲートを避けるため。</param>
    private BrowserTab CreateBrowserTab( string url, Guid? requestedId = null, string? requestedTitle = null, bool navigateSelf = true) {
        var id = requestedId ?? Guid.NewGuid();
        var view = CreateBrowserView();
        var tab = new BrowserTab(id, view) {
            PendingUrl = navigateSelf ? WorkspaceSessionCoordinator.NormalizeBrowserAddress(url, DefaultBrowserUrl) : null
        };
        AttachBrowserView(tab, view);
        _browserTabs.Add(tab);
        BrowserContentHost.Children.Add(view);
        tab.Title = requestedTitle;
        _vm.Tabs.AddBrowserTab(
            id,
            requestedTitle,
            false,
            tab.PendingUrl ?? url);
        ActivateBrowserTab(id);
        return tab;
    }
    private async Task EnsureBrowserRealizedAsync(BrowserTab tab) {
        if (await BrowserTabRealization.EnsureCoreAsync(tab) is not { } core)
            return;   // 生成直後にブラウザプロセスが落ちた（ProcessFailed 経由で作り直す）
        ConfigureBrowserCore(tab, core);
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
    private LoomoWebView2 CreateBrowserView()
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
        var index = BrowserContentHost.Children.IndexOf(dead);
        var wasVisible = dead.Visibility == Visibility.Visible;
        if (index >= 0)
            BrowserContentHost.Children.Remove(dead);
        try { dead.Dispose(); } catch { }
        var view = CreateBrowserView();
        view.Visibility = wasVisible ? Visibility.Visible : Visibility.Collapsed;
        tab.View = view;
        tab.PendingUrl = url;
        tab.RealizationStarted = false;
        tab.IsLoading = false;
        AttachBrowserView(tab, view);
        // 表示中のワークスペースのタブだけ器へ戻す（裏のワークスペースのタブは切替時に AttachBrowserTabsAsync が載せる）。
        if (index >= 0)
            BrowserContentHost.Children.Insert(index, view);
        if (ReferenceEquals(_activeBrowserTab, tab)) {
            _browser.SetActiveView(view);
            await EnsureBrowserRealizedAsync(tab);
        }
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
                if (!BrowserAddressBox.IsKeyboardFocusWithin)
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
    }
    private void ScheduleBrowserRealize(BrowserTab? tab) {
        if (tab is null || tab.RealizationStarted || !IsPaneMaterialized(PaneKind.Browser))
            return;
        Dispatcher.BeginInvoke( DispatcherPriority.Background, new Action(() => {
                if (ReferenceEquals(_activeBrowserTab, tab) && IsPaneMaterialized(PaneKind.Browser))
                    _ = EnsureBrowserRealizedAsync(tab);
            }));
    }
    private async Task CloseBrowserTabAsync(Guid id) {
        var index = _browserTabs.FindIndex(t => t.Id == id);
        if (index < 0)
            return;
        var wasActive = _activeBrowserTab?.Id == id;
        var tab = _browserTabs[index];
        if (tab.View.TryCore() is { } closing)
            closing.FaviconChanged -= OnBrowserFaviconChanged;
        BrowserContentHost.Children.Remove(tab.View);
        tab.View.NavigationCompleted -= OnBrowserNavigationCompleted;
        tab.View.Dispose();
        _browserTabs.RemoveAt(index);
        _vm.Tabs.RemoveBrowserTab(id);
        if (!wasActive)
            return;
        if (_browserTabs.Count == 0) {
            await CreateBrowserTabAsync(DefaultBrowserUrl);
            return;
        }
        // 隣ではなく直前に見ていたタブへ（§24.44）
        ActivateBrowserTab(_browserTabs[TabCloseSuccessor.Pick(_browserTabs, index, t => t.LastSeenUtc)].Id);
    }
    private void ActivateBrowserTab(Guid id) {
        var tab = _browserTabs.FirstOrDefault(t => t.Id == id);
        if (tab is null)
            return;
        foreach (var browserTab in _browserTabs)
            browserTab.View.Visibility = browserTab.Id == id ? Visibility.Visible : Visibility.Collapsed;
        tab.LastSeenUtc = DateTime.UtcNow;   // 見た（棚の判定・§24.29）
        TabSwitcher.Touch(TabEntryKind.Browser, id);   // Ctrl+Tab の並び（§24.65）
        TabShelf.ScheduleShelveOverflow();
        _activeBrowserTab = tab;
        CurrentBrowserWorkspace.ActiveTabId = id;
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
        tab.View.Focus();
        ScheduleBrowserRealize(tab);
        WatchActiveLocalPage();
        SaveActiveWorkspaceSnapshot();
    }
    private void UpdateBrowserTab(BrowserTab? tab, bool commitNavigationUrl = false) {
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
    private async Task RefreshBrowserTabIconAsync(BrowserTab tab) {
        if (tab.View.TryCore() is not { } faviconCore)
            return;
        var icon = await _tabIcons.GetBrowserIconAsync(
            faviconCore, BrowserDisplayMapper.CurrentUrl(tab.View.TryUrl(), tab.PendingUrl));
        _vm.Tabs.UpdateTabIcon(tab.Id, icon);
    }
}
