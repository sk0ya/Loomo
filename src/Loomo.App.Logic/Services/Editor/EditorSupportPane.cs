using System.IO;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.Core.Files;

namespace sk0ya.Loomo.App.Services;

/// <summary>
/// EditorSupport ペイン（Markdown プレビュー等の表示・スクロール同期・§24.8）。更新の入口は InvalidateEditorSupport ただ一つで、描画は EditorSupportUpdateLoop が同時1本に直列化する。
/// </summary>
internal sealed partial class EditorSupportPane : IEditorSupportRenderHost
{
    private readonly ToggleButton EditorSupportPinToggle;
    private readonly ToggleButton EditorSupportOutlineToggle;
    private readonly ToggleButton EditorSupportSlideToggle;
    private readonly ToggleButton EditorSupportEditButton;
    private readonly Button EditorSupportOpenInBrowserButton;
    private readonly Button EditorSupportExportButton;
    private readonly MenuItem ExportMarkdownMenuItem;
    private readonly Button EditorSupportSettingsButton;
    private readonly Button EditorSupportBackButton;
    private readonly TextBlock EditorSupportTitle;
    private readonly Grid EditorSupportContentHost;
    private readonly RoomTabs _tabs;
    private readonly ShellViewModel _vm;
    private readonly LoomoSettings _settings;
    private readonly IWorkspaceService _workspace;
    private readonly sk0ya.Loomo.Services.Lsp.LspWorkspaceService _lspWorkspace;
    private readonly EditorSupportController _editorSupport;
    private readonly EditorSupportRegistry _editorSupports;
    private readonly EditorLocationHistoryFeature Locations;
    private readonly sk0ya.Loomo.Services.Lsp.LspManagementService _lspManagement;
    private readonly EditorLspNoticeCoordinator _editorLspNotices;
    private readonly IRoomBrowser browser;
    private readonly IRoomEditorSupport editorSupport;
    private readonly IRoomEditors editors;
    private readonly IRoomPanes panes;
    private readonly IRoomWorkspace room;
    private readonly IRoomWindow window;

    private readonly IEditorSupportPaneView view;
    private readonly EditorSupportResolver _editorSupportResolver;
    private readonly EditorSupportNavigationService _editorSupportNavigation;
    private readonly CodeEditorSupport _codeSupport;
    private readonly PochiBridgeFeature PochiBridge;

    /// <summary>次の描画を少し待ってから頼む時計（打鍵のたびに描き直さない）。</summary>
    private DispatcherTimer? _editorSupportDebounceTimer;
    /// <summary>プレビューからエディタへ書き戻している最中（その間のスクロール通知でプレビューを動かし返さない）。</summary>
    private bool _syncingEditorFromSupport;

    public EditorSupportPane(IEditorSupportPaneView view, EditorSupportResolver resolver, EditorSupportNavigationService navigation,
        CodeEditorSupport codeSupport, PochiBridgeFeature pochiBridge, ToggleButton editorSupportPinToggle, ToggleButton editorSupportOutlineToggle, ToggleButton editorSupportSlideToggle, ToggleButton editorSupportEditButton, Button editorSupportOpenInBrowserButton, Button editorSupportExportButton, MenuItem exportMarkdownMenuItem, Button editorSupportSettingsButton, Button editorSupportBackButton, TextBlock editorSupportTitle, Grid editorSupportContentHost, RoomTabs tabs, ShellViewModel vm, LoomoSettings settings, IWorkspaceService workspace, sk0ya.Loomo.Services.Lsp.LspWorkspaceService lspworkspace, EditorSupportController editorsupport, EditorSupportRegistry editorsupports, EditorLocationHistoryFeature locations, sk0ya.Loomo.Services.Lsp.LspManagementService lspmanagement, EditorLspNoticeCoordinator editorlspnotices, IRoomBrowser browser, IRoomEditorSupport editorSupport, IRoomEditors editors, IRoomPanes panes, IRoomWorkspace room, IRoomWindow window)
    {
        this.view = view;
        _editorSupportResolver = resolver;
        _editorSupportNavigation = navigation;
        _codeSupport = codeSupport;
        PochiBridge = pochiBridge;
        EditorSupportPinToggle = editorSupportPinToggle;
        EditorSupportOutlineToggle = editorSupportOutlineToggle;
        EditorSupportSlideToggle = editorSupportSlideToggle;
        EditorSupportEditButton = editorSupportEditButton;
        EditorSupportOpenInBrowserButton = editorSupportOpenInBrowserButton;
        EditorSupportExportButton = editorSupportExportButton;
        ExportMarkdownMenuItem = exportMarkdownMenuItem;
        EditorSupportSettingsButton = editorSupportSettingsButton;
        EditorSupportBackButton = editorSupportBackButton;
        EditorSupportTitle = editorSupportTitle;
        EditorSupportContentHost = editorSupportContentHost;
        _tabs = tabs;
        _vm = vm;
        _settings = settings;
        _workspace = workspace;
        _lspWorkspace = lspworkspace;
        _editorSupport = editorsupport;
        _editorSupports = editorsupports;
        Locations = locations;
        _lspManagement = lspmanagement;
        _editorLspNotices = editorlspnotices;
        this.browser = browser;
        this.editorSupport = editorSupport;
        this.editors = editors;
        this.panes = panes;
        this.room = room;
        this.window = window;
    }

    private System.Windows.Threading.Dispatcher Dispatcher => window.Window.Dispatcher;
    private List<EditorTab> _editorTabs => _tabs.Editors;
    private EditorTab? _activeEditorTab => _tabs.ActiveEditor;
    private void SaveActiveWorkspaceSnapshot(bool immediate = false) => room.Save(immediate);
    private Task OpenPathInEditorAsync(string path, int line, int column, bool alignTop = false) => editors.OpenAtAsync(path, line, column, alignTop);
    private Task OpenFileInNewEditorTabAsync(string path) => editors.OpenFileAsync(path);
    private Editor.Core.Lsp.ILspDocument? GetLspDocument(EditorTab tab) => tab.IsRealized ? tab.Control.LspDocument : null;
    private void EnsurePaneVisibleOrSwapTopLeft(PaneKind kind) => panes.EnsureVisible(kind);
    private void SetPaneVisible(PaneKind kind, bool visible) { if (visible) panes.Show(kind); else panes.Hide(kind); }
    private void ActivateEditorTab(Guid id) { if (_tabs.FindEditor(id) is { } tab) editors.Show(tab); }
    private void SetActiveEditorTab(EditorTab tab) => editors.Activate(tab);
    private Task OpenUrlInBrowserAsync(string url, string? title = null) => browser.OpenUrlAsync(url, title);
    private Task HandleEditorSupportLinkClickedAsync(string href, string? sourcePath = null) => editorSupport.OpenLinkAsync(href, sourcePath);

    /// <summary>
    /// EditorSupport ペイン（Markdown プレビュー等の表示・スクロール同期）。
    /// 自動表示はしない（明示操作で開いたときだけアクティブエディタに追従して描く）。
    /// <para>
    /// 更新の入口は <see cref="InvalidateEditorSupport"/> ただ一つで、実際の描画は
    /// <see cref="EditorSupportUpdateLoop"/> が同時1本に直列化する。描画は
    /// <see cref="EditorSupportFrame"/> を組み立て、<see cref="EditorSupportFramePresenter.Apply"/> が
    /// 同期で丸ごと適用する——<b>await をまたいで UI をバラバラに書かない</b>のがこのファイルの規約。
    /// （以前はタイトル・ヘッダー・ビジュアル・WebView を別々に書いていたため、追い越された描画が
    /// 中途半端な状態を残して「固まったように見える」ことがあった。）
    /// </para>
    /// <para>
    /// <b>「見えているのに中身が古いまま」を構造で潰してある。</b>描けない状態（ペインが閉じている・
    /// 舞台に立っていない）で来た要求は捨てずに持ち越されるが、それを描かせるのに
    /// <see cref="InvalidateEditorSupport"/> の呼び出しを<b>当てにしない</b>——可視化の経路
    /// （タイル表示の開閉・舞台の差し替え・俯瞰の開閉・袖からの復帰…）は増え続けるので、
    /// 呼び忘れが1つあるだけで固まる。網は二重にしてある：
    /// <see cref="SyncEditorSupportRenderability"/> をレイアウト組み直しの合流点
    /// （<c>RebuildPaneLayout</c> / <c>RebuildStage</c>）から呼んで<b>即座に</b>拾い、
    /// それでも漏れた経路は <see cref="EditorSupportUpdateLoop"/> の見回りが拾う。
    /// </para>
    /// <para>
    /// <b>このファイルに残っているのは描画の両端だけ</b>——追従元タブから本文・キャレットを読む
    /// （<see cref="RenderEditorSupportAsync"/>）ところと、UI へ書く（<see cref="EditorSupportFramePresenter.Apply"/>）
    /// ところ。真ん中の筋道（言語サーバーが未準備・無応答・構造が空・コールドスタート、本文差し替えの可否）は
    /// <see cref="EditorSupportRenderEngine"/> にあり、そこは partial の外なのでテストから叩ける。
    /// このファイルは <see cref="IEditorSupportRenderHost"/> として、WPF・WebView2・タイマーを触る部分だけを返す。
    /// </para>
    /// </summary>
    private EditorSupportUpdateLoop? _editorSupportLoop;
    private EditorSupportFramePresenter? _editorSupportFramePresenter;
    private EditorSupportOutlinePresenter? _editorSupportOutlinePresenter;
    private EditorSupportFramePresenter EditorSupportFramePresenter
        => _editorSupportFramePresenter ??= new EditorSupportFramePresenter(
            _editorSupport, _editorSupport.WebView, EditorSupportContentHost,
            EditorSupportSettingsButton, EditorSupportSlideToggle, EditorSupportOutlineToggle,
            EditorSupportEditButton, EditorSupportOpenInBrowserButton, EditorSupportExportButton,
            EditorSupportTitle,
            () => _settings.Appearance.MarkdownSlideMode,
            () => _settings.Appearance.MarkdownOutlineVisible,
            EnsureCodeOutlineView, ShowEditorSupportVisual, HideEditorSupportVisual,
            () => { _editorSupportForceFullPage = true; InvalidateEditorSupport(); },
            () => _ = view.CaptureThumbnailAsync());
    private EditorSupportOutlinePresenter EditorSupportOutlinePresenter
        => _editorSupportOutlinePresenter ??= new EditorSupportOutlinePresenter(
            _editorSupport, view.CreateOutlineView, FocusEditorSupportSource, OpenPathInEditorAsync,
            InstallLspForEditorSupportSource,
            () => _vm.LspPrompt.OpenSettingsCommand.Execute(null),
            url => { _ = OpenUrlInBrowserAsync(url, null); });
    /// <summary>次の描画でページ全体を組み直す（本文差し替えを使わない）。ナビゲーション失敗・
    /// 応答なし・差し替え先ページ喪失からの復帰で立てる一度きりのフラグ。</summary>
    private bool _editorSupportForceFullPage;
    private EditorSupportUpdateLoop EditorSupportLoop => _editorSupportLoop ??= new EditorSupportUpdateLoop(
        CanRenderEditorSupport, RenderEditorSupportAsync, new DispatcherRenderabilityWatch(),
        ex => CodeSupportDiag.Log($"render failed: {ex}"));

    /// <summary>
    /// ペインの見え方が変わったので、持ち越してある要求を拾い直す。<b>要求が無ければ何もしない</b>ので、
    /// レイアウトの組み直し（タイル・舞台・袖・俯瞰）から無条件に呼べる。
    /// <para>
    /// これと <see cref="EditorSupportUpdateLoop"/> の見回りは<b>二重の網</b>で、狙いが違う。
    /// こちらは可視化した瞬間に描くための早道、見回りは「ここを呼び忘れた経路」でも必ず拾うための保険。
    /// 「可視化した側が <see cref="InvalidateEditorSupport"/> を呼ぶ」に頼っていた頃は、呼び忘れた経路の分だけ
    /// 「ペインは見えているのに中身が前のファイルのまま」が残っていた。
    /// </para>
    /// </summary>
    public void SyncEditorSupportRenderability() => _editorSupportLoop?.PollRenderability();
    /// <summary>EditorSupport の再描画を要求する唯一の入口。描けない状態なら要求は保持され、
    /// 可視化された時点で必ず1回描かれる（取りこぼさない）。</summary>
    /// <summary>待っている描き直しを取り消す（追従元のタブを閉じるとき）。</summary>
    public void CancelPendingUpdate() => _editorSupportDebounceTimer?.Stop();

    public void InvalidateEditorSupport(
        EditorSupportUpdateReason reason = EditorSupportUpdateReason.Content) {
        UpdateEditorSupportFileWatch();   // 追従元・提供者が変わりうる合図でもある（§24.8）
        EditorSupportLoop.Invalidate(reason);
    }
    /// <summary>いま中身を描いてよいか。可視表現の境界判定は <see cref="EditorSupportRenderPolicy"/> に一元化してある。</summary>
    public bool CanRenderEditorSupport()
        => _editorSupport.Source is not null
           && EditorSupportRenderPolicy.ShouldRender(
               view.IsPaneShown,
               view.IsInThumbnail);
    public void OpenEditorSupport(EditorTab sourceTab) {
        SwitchEditorSupportSource(sourceTab, force: true);
        view.ShowPane();   // ドックはその領域へ、タイルは Editor の右隣へ開く
        InvalidateEditorSupport();
        view.RecordTrailPreview(sourceTab);
    }
    public async void OnEditorSupportBack(object sender, RoutedEventArgs e) => await EditorSupportGoBackAsync();
    private Task EditorSupportGoBackAsync() => EditorSupportNavigateHistoryAsync(back: true);
    public async Task EditorSupportNavigateHistoryAsync(bool back) {
        await _editorSupport.NavigateHistoryAsync(back, _editorTabs, tab => ActivateEditorTab(tab.Id), path => OpenFileInNewEditorTabAsync(path));
        UpdateEditorSupportNavAffordances();
    }
    public void UpdateEditorSupportNavAffordances() {
        if (EditorSupportBackButton is not null)
            EditorSupportBackButton.IsEnabled = _editorSupport.History.CanGoBack;
    }
    public void SwitchEditorSupportSource(EditorTab sourceTab, bool force = false) {
        if (!_editorSupport.TryChangeSource(
                sourceTab, force, EditorSupportSource_ViewportScrolled, EditorSupportSource_CaretMoved))
            return;
        UpdateEditorSupportNavAffordances();
        UpdateEditorSupportPinToggle();
        InvalidateEditorSupport();
    }
    public void OnToggleEditorSupportPin(object sender, RoutedEventArgs e) {
        var source = _editorSupport.ApplyPinState(
            EditorSupportPinToggle.IsChecked == true, _activeEditorTab);
        UpdateEditorSupportPinToggle();
        if (source is not null)
            SwitchEditorSupportSource(source, force: true);
    }
    public void OnToggleEditorSupportSlideMode(object sender, RoutedEventArgs e) {
        _settings.Appearance.MarkdownSlideMode = EditorSupportSlideToggle.IsChecked == true;
        ApplyEditorSupportPreviewToggle();
    }
    /// <summary>アウトライン（見出し一覧）の表示切替。ページ構造が変わるので描き直す
    /// （鍵に入っているので本文差し替えではなくフル再構築になる）。</summary>
    public void OnToggleEditorSupportOutline(object sender, RoutedEventArgs e) {
        _settings.Appearance.MarkdownOutlineVisible = EditorSupportOutlineToggle.IsChecked == true;
        ApplyEditorSupportPreviewToggle();
    }
    /// <summary>ヘッダーのプレビュー表示トグル（アウトライン・発表モード）を反映する共通処理。
    /// <b>保存まで含める</b>のがここの要点——設定を書き換えるだけでは共有シングルトンの中にしか残らず、
    /// 次に誰かが別の外観設定を保存したときについでに書かれる（＝再起動で戻るか残るかが運任せになる）。
    /// 切り離した複製ウィンドウも同じ設定で描いているので一緒に描き直す（本体と食い違わせない）。</summary>
    private void ApplyEditorSupportPreviewToggle() {
        _vm.Appearance.SaveOutsideOverlay();
        InvalidateEditorSupport();
        foreach (var mirror in view.Mirrors)
            mirror.Refresh();
    }
    public async void OnOpenEditorSupportInBrowser(object sender, RoutedEventArgs e)
        => await EditorSupportBrowserExportCoordinator.OpenAsync(
            _editorSupport.Source, _editorSupportResolver, _editorSupport.Pipeline,
            _workspace, _settings.Appearance.MarkdownPreviewTheme,
            OpenUrlInBrowserAsync, OpenEditorSupportSnapshotInBrowserAsync);
    public void OnEditorSupportSettingsClick(object sender, RoutedEventArgs e)
        => _editorSupport.CurrentSettingsVisual?.OpenSettings();
    public void UpdateEditorSupportPinToggle() {
        EditorSupportPinToggle.IsChecked = _editorSupport.IsPinned;
        EditorSupportPinToggle.ToolTip = _editorSupport.IsPinned
            ? "ピン留めを解除してアクティブなエディタに追従"
            : "現在のサポート対象にピン留め";
    }
    public void ScheduleEditorSupportUpdate() {
        if (_editorSupport.Source is null)
            return;
        if (_editorSupportDebounceTimer is null) {
            _editorSupportDebounceTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
            _editorSupportDebounceTimer.Tick += (s, _) => {
                ((DispatcherTimer)s!).Stop();
                InvalidateEditorSupport();
            };
        }
        _editorSupportDebounceTimer.Stop();
        _editorSupportDebounceTimer.Start();
    }

    // ===== 描画：フレームを1個組み立てて一括適用する =====

    /// <summary>
    /// 1回分の描画。<see cref="EditorSupportUpdateLoop"/> からのみ呼ばれる（同時に1本だけ）。
    /// <b>ここがやるのは両端だけ</b>——タブから本文・キャレットを読んで
    /// <see cref="EditorSupportRenderRequest"/> に固め、出てきたフレームを
    /// <see cref="EditorSupportFramePresenter.Apply"/> で適用する。描画の筋道は
    /// <see cref="EditorSupportRenderEngine"/>（テスト可能）にある。
    /// </summary>
    private async Task RenderEditorSupportAsync(EditorSupportUpdateReason reason, CancellationToken ct) {
        var source = _editorSupport.Source;
        if (source is null)
            return;
        // 本文とキャレットは await をまたぐ間に動くので、読む時点をここ1か所に固定する。
        var caret = source.Control.Caret;
        var request = new EditorSupportRenderRequest(
            source, source.Control.FilePath, source.Control.Text, caret.Line, caret.Column,
            GetLspDocument(source), _settings.Appearance.MarkdownPreviewTheme);
        await EditorSupportEngine.RenderAsync(request, reason, EditorSupportFramePresenter.Apply, ct);
    }
    private ICodeOutlineView EnsureCodeOutlineView() => EditorSupportOutlinePresenter.EnsureView();

    // ===== 描画本体へ渡す、WPF 側でしかできない部分 =====

    private EditorSupportRenderEngine? _editorSupportEngine;
    private EditorSupportRenderEngine EditorSupportEngine => _editorSupportEngine ??= new EditorSupportRenderEngine(
        _editorSupportResolver, _editorSupport, _workspace, _lspWorkspace, _codeSupport, this);

    async Task<bool> IEditorSupportRenderHost.EnsureWebViewAsync()
        => await EnsureEditorSupportViewAsync() is not null && _editorSupport.WebView.Core is not null;

    Task<string?> IEditorSupportRenderHost.PreparePageAsync(string html, CancellationToken ct)
        => _editorSupport.WebView.PreparePageAsync(html, ct);

    /// <summary>復帰要求が出ていれば本文差し替えを使わせない（必ず html が組み上がる＝1回で収束する）。</summary>
    string? IEditorSupportRenderHost.ReadyPageKey
        => _editorSupportForceFullPage ? null : _editorSupport.WebView.ReadyPageKey;

    void IEditorSupportRenderHost.ClearFullPageRequest() => _editorSupportForceFullPage = false;

    LspNoticeModel.Notice? IEditorSupportRenderHost.DiagnoseLsp(string filePath) {
        var prompt = _editorLspNotices.EvaluatePrompt(filePath);
        var failure = prompt is null ? _editorLspNotices.EvaluateFailure(filePath) : null;
        return prompt is null && failure is null ? null : LspNoticeModel.Build(prompt, failure);
    }

    void IEditorSupportRenderHost.ScheduleLspReadyRetry() => ScheduleCodeReadyRetry();
    void IEditorSupportRenderHost.StopLspReadyRetry() => StopCodeReadyRetry();

    private void InstallLspForEditorSupportSource()
    {
        var filePath = _editorSupport.Source?.Control.FilePath;
        if (string.IsNullOrEmpty(filePath))
            return;
        var info = _editorLspNotices.EvaluatePrompt(filePath);
        if (info is null)
            return; // 既に導入済み等（案内ボタンが古い）：何もしない
        _lspManagement.InstallForPrompt(info);
    }
    private static readonly TimeSpan CodeReadyRetryInterval = TimeSpan.FromMilliseconds(200);
    private const int CodeReadyMaxRetries = 125;
    private void ScheduleCodeReadyRetry()
        => _editorSupport.ScheduleReadyRetry(CodeReadyRetryInterval, CodeReadyRetry_Tick);
    private void StopCodeReadyRetry()
        => _editorSupport.StopReadyRetry();
    /// <summary>言語サーバーの準備待ちポーリング。<b>自分では描かず</b>ループへ要求を投げるだけなので、
    /// 描画の入れ子（tick が await 中に次の tick が走って解析要求が積み上がる）が起きない。
    /// 判断そのものは <see cref="LspReadyRetryPolicy"/>（純関数・テスト可能）にある——ここを閉じると
    /// そのタブでは二度と構造が出ないので、止める条件はテストで固定しておきたい。</summary>
    private void CodeReadyRetry_Tick(object? sender, EventArgs e) {
        var source = _editorSupport.Source;
        var filePath = source?.Control.FilePath;
        var lsp = source is null ? null : GetLspDocument(source);
        var step = LspReadyRetryPolicy.Next(
            codeSourceOpen: filePath is not null && _codeSupport.CanHandle(filePath),
            serverReady: lsp is not null && lsp.IsReady && filePath is not null
                         && CodeEditorSupportAnalysis.LspMatchesFile(lsp, filePath),
            attempts: _editorSupport.AdvanceReadyAttempt(),
            maxAttempts: CodeReadyMaxRetries,
            noticeGraceTicks: EditorSupportRenderEngine.ConnectingNoticeGraceTicks);
        switch (step) {
            case LspReadyRetryStep.Stop:
                StopCodeReadyRetry();   // 上限まで待った：案内のまま諦める（ペイン再オープンでやり直す）
                break;
            case LspReadyRetryStep.Render:
                InvalidateEditorSupport();
                break;
        }
    }
    private void ScheduleCodeCallPanelsRefresh()
        => _editorSupport.ScheduleCaretRefresh(() => InvalidateEditorSupport(EditorSupportUpdateReason.Caret));
    private void EditorSupportSource_CaretMoved(object? sender, CaretInfo e)
    {
        // current 表示はアウトラインの純ロジックだけで決まる。150ms のデバウンスや
        // references/callHierarchy の応答を待たず、キャレット移動と同時に付け替える。
        if (_editorSupport.CurrentOutlineLine(
                _editorSupport.Source, _editorSupport.Source?.Control.FilePath, e.Line, e.Column) is { } currentLine)
            _editorSupport.OutlineView?.SetCurrent(currentLine);
        ScheduleCodeCallPanelsRefresh();
    }
    private void ToggleMarkdownTaskCheckbox(int lineIndex) {
        var source = _editorSupport.Source;
        if (source is null)
            return;
        var text = MarkdownTaskCheckboxPolicy.ToggleLine(source.Control.Text, lineIndex);
        if (text is null)
            return;
        _syncingEditorFromSupport = true;
        try { source.Control.SetText(text); }
        finally { _syncingEditorFromSupport = false; }
        ScheduleEditorSupportUpdate();
    }

    /// <summary>ShellWindow に残る EditorSupport の View イベント配線。</summary>
    private Task<WebView2CompositionControl?> EnsureEditorSupportViewAsync() => _editorSupport.WebView.EnsureAsync();
    /// <summary>WebView2 側が行き詰まった（ナビゲーション失敗・応答なし・初回描画の取りこぼし）ときの復帰。
    /// ページ全体を組み直させる——本文差し替えでは、そもそも土台が無いので直らない。</summary>
    public void OnEditorSupportReloadRequested(object? sender, EventArgs e) {
        CodeSupportDiag.Log($"editor support: 組み直し要求を受理（描画可={CanRenderEditorSupport()}）");
        _editorSupportForceFullPage = true;
        InvalidateEditorSupport();
    }
    /// <summary>
    /// 利用者の「作り直す」（ヘッダーの ↻・右クリック・コマンドパレット）。<b>自動の復帰が諦めた後の逃げ道</b>で、
    /// 自動側は無限に回らないよう歯止めを持つ（同じページの二度目の失敗は追わない・WebView2 の再試行は3回・
    /// 描画の見限りは中断を伝えてから5秒）——歯止めに当たると、ペインを閉じて開き直しても中身は戻らなかった。
    /// <para>
    /// 捨てるのは表示の側だけ：走行中の描画と持ち越した要求、WebView2（ページの記憶ごと）、ビジュアルの実体、
    /// 取ってあった構造。追従元・ピン・ファイル履歴は残すので、同じファイルが白紙から描き直される。
    /// 走行中の描画が中断に応じなくても、更新ループが見限った時点で（最長5秒）新しい描画が走る。
    /// </para>
    /// </summary>
    public void RebuildEditorSupport() {
        CodeSupportDiag.Log("editor support: 利用者の求めで作り直す");
        _editorSupportDebounceTimer?.Stop();
        _editorSupportLoop?.Restart();   // 先に走行中の描画を止める（捨てる WebView2 へ書かせない）
        _editorSupport.ResetForRebuild(EditorSupportContentHost);
        _editorSupport.WebView.Rebuild();   // 検索ハイライトの条件はどちらも保持しているので、作り直した先にも塗られる
        _editorSupportForceFullPage = true;
        InvalidateEditorSupport();
    }
    public void OnRebuildEditorSupport(object sender, RoutedEventArgs e) => RebuildEditorSupport();
    /// <summary>プレビュー中のファイルをディスク上で見張る監視（§24.8）。<b>常に1ファイルぶんだけ</b>で、
    /// 対象が変われば張り替え、見張る理由が無くなれば止める。</summary>
    private SingleFileWatcher? _editorSupportFileWatcher;

    /// <summary>窓を閉じるとき：ファイルの見張りを捨てる（閉じたあとに死んだ Dispatcher を叩かせない・§24.8）。</summary>
    public void DisposeFileWatch() => _editorSupportFileWatcher?.Dispose();
    private SingleFileWatcher EditorSupportFileWatcher
        => _editorSupportFileWatcher ??= new SingleFileWatcher(OnEditorSupportFileChanged);
    /// <summary>監視をいまの状態（追従元のファイル・提供者・ペインの見え方）へ合わせる。冪等なので、
    /// 状態が変わりうる場所（<see cref="InvalidateEditorSupport"/>・レイアウト再構築・追従元の切り離し）から
    /// 素直に呼んでよい。判断は毎回 <see cref="EditorSupportAutoReload.WatchTarget"/> から取り直す。</summary>
    public void UpdateEditorSupportFileWatch() {
        var filePath = _editorSupport.Source?.PeekFilePath;   // タブを実体化させない読み方
        var provider = string.IsNullOrEmpty(filePath) ? null : _editorSupportResolver.Resolve(filePath).Provider;
        var target = EditorSupportAutoReload.WatchTarget(provider, filePath, CanRenderEditorSupport());
        if (target is null && _editorSupportFileWatcher is null)
            return;   // 見張るものが無く、まだ張ってもいない：監視そのものを作らない
        EditorSupportFileWatcher.Watch(target);
    }
    /// <summary>プレビュー中のファイルがディスク上で変わった（通知は UI スレッドへ渡り済み・デバウンス済み）。
    /// <b>いま実際にそのファイルを出しているときだけ</b>読み直す——監視の発火から通知までの間に追従先が
    /// 変わっていることがあるので、条件はここで取り直す。</summary>
    private void OnEditorSupportFileChanged(string changedPath) {
        var filePath = _editorSupport.Source?.PeekFilePath;
        var provider = string.IsNullOrEmpty(filePath) ? null : _editorSupportResolver.Resolve(filePath).Provider;
        if (!EditorSupportAutoReload.ShouldReload(changedPath, provider, filePath, CanRenderEditorSupport())
            || provider is not IEditorSupportUriProvider uriProvider)
            return;
        CodeSupportDiag.Log($"editor support: ファイル更新を検知して読み直す（{Path.GetFileName(changedPath)}）");
        if (_editorSupport.WebView.ReloadShowing(uriProvider.ResolveNavigationUri(filePath!)))
            return;
        // そのページを読み終えて載せてはいない（読み込み中・失敗後・別ページ）。読み直しでは直らないので
        // 通常の描画経路でページごと組み直す（同じページの二度目の失敗はページ状態機械が止める）。
        _editorSupportForceFullPage = true;
        InvalidateEditorSupport();
    }
    public bool TryHorizontalScrollEditorSupportWebView(int delta) => _editorSupport.WebView.TryHorizontalScroll(delta);
    /// <summary>検索パネルの条件を EditorSupport（プレビュー）のハイライトへ流す。プレビューの一致は
    /// 検索結果一覧に出てこないので、エディタ側だけ塗ると「ヒットしたのにプレビューのどこか分からない」
    /// ままになる。WebView2 表示（本体＋切り離した複製）と、自分で塗るビジュアル表示（VGrid のグリッド等）の
    /// 両方へ配る。表示インスタンスは表示面ごとに <c>EditorSupportVisualHost</c> が持ち、条件を覚えて
    /// <b>あとから作られた実体にも</b>適用するので、ここは各ホストへ1回ずつ渡すだけでよい。</summary>
    public void ApplyEditorSupportSearchHighlight() {
        var search = _vm.SearchPanel;
        var (term, caseSensitive, useRegex) =
            (search.SupportHighlightTerm, search.HighlightCaseSensitive, search.HighlightUseRegex);
        _editorSupport.WebView.SetSearchHighlight(term, caseSensitive, useRegex);
        _editorSupport.Visuals.SetSearchHighlight(term, caseSensitive, useRegex);
        foreach (var mirror in view.Mirrors)
            mirror.SetSearchHighlight(term, caseSensitive, useRegex);
    }
    /// <summary>検索結果の一致へ移る（開いた後に呼ぶ）。文書の一致は Line が行ではない（ページ・シート等）ので、
    /// エディタではなく EditorSupport をそこへ合わせる——PDF はそのページ（語は <see cref="ApplyEditorSupportSearchHighlight"/>
    /// の Find が塗る）、Excel はそのシート・セル。Word・PowerPoint は開くだけ（Word のプレビューは語が塗られる）。</summary>
    public void RevealSearchHit(SearchHit hit) {
        if (SearchDocuments.IsDocument(hit.FullPath)) {
            if (SearchDocuments.IsPdf(hit.FullPath)) {
                if (_editorSupportResolver.Resolve(hit.FullPath).Provider is IEditorSupportUriProvider uriProvider)
                    _editorSupport.WebView.ShowPdfPage(uriProvider.ResolveNavigationUri(hit.FullPath), hit.Line);
            } else {
                _editorSupport.Visuals.RevealLocation(hit.FullPath, hit.Line, hit.Location);
            }
            // 切り離した複製も、そのファイルを出していれば同じ位置へ合わせる。
            foreach (var mirror in view.Mirrors)
                mirror.RevealDocumentLocation(hit.FullPath, hit.Line, hit.Location);
            return;
        }
        _activeEditorTab?.Control.NavigateTo(hit.Line - 1, Math.Max(0, hit.Column - 1));
        _activeEditorTab?.Control.HighlightSearch(hit.Highlight);
    }
    /// <summary>エディタの見えている位置を EditorSupport へ送る。Markdown プレビューはソース行で、
    /// それ以外のページは比率で合わせる（<see cref="EditorSupportScrollSync"/>）。</summary>
    public void PostEditorSupportScrollPosition(VimEditorControl editor) {
        var lineHeight = editor.LineHeight;
        var lineCount = editor.DocumentInfo.LineCount;
        if (lineHeight <= 0) {
            // まだ測られていない（隠れている）エディタの行は出せない。比率だけで合わせてもらう。
            _editorSupport.WebView.PostScrollPosition(editor.VerticalScrollRatio, null, lineCount, 0);
            return;
        }
        var visualCount = editor.VisualLineCount;
        var offset = editor.VerticalOffset;
        var line = EditorSupportScrollSync.SourceLineAt(offset / lineHeight, lineCount, visualCount, editor.GetTextVisualLine);
        var tail = EditorSupportScrollSync.TailBlend(
            offset, visualCount * lineHeight - editor.TextViewportHeight, editor.TextViewportHeight);
        _editorSupport.WebView.PostScrollPosition(editor.VerticalScrollRatio, line, lineCount, tail);
    }
    private async Task OpenEditorSupportSnapshotInBrowserAsync(string html, string? mapFolder, string title) {
        if (!_editorSupportNavigation.TryWritePage(html, out var pageUrl))
            return;
        await view.OpenPageInBrowserAsync(pageUrl, title, core => _editorSupportNavigation.ConfigureVirtualHosts(core, mapFolder));
    }
    private void ShowEditorSupportVisual(FrameworkElement view)
        => _editorSupport.ShowVisual(EditorSupportContentHost, view);
    private void HideEditorSupportVisual()
        => _editorSupport.ShowWebView();
    public void EditorSupportVisual_ContentEdited(object? sender, EditorSupportContentEdited e) {
        var tab = _editorSupport.Source;
        if (tab is null
            || !string.Equals(tab.Control.FilePath, e.FilePath, StringComparison.OrdinalIgnoreCase))
            return;
        // SetText は「読み込み」扱いで未保存の印も Undo も BufferChanged も付かない——グリッドで直した
        // 内容が未保存にならず、閉じると黙って消えていた。編集として入れる（EditorTextMirror と同じ）。
        EditorTextMirror.ApplyAsEdit(tab.Control, e.Text);
    }
    public void DetachEditorSupportSource() {
        _editorSupportFileWatcher?.Stop();   // 追従元がいなくなる＝見張る理由も無くなる（§24.8）
        if (_editorSupport.DetachSource() is { } previous) {
            previous.Control.ViewportScrolled -= EditorSupportSource_ViewportScrolled;
            previous.Control.CaretMoved -= EditorSupportSource_CaretMoved;
        }
        StopCodeReadyRetry();
    }
    /// <summary>ワークスペース切替。追従元を外すだけでなく、描きかけの描画・持ち越した要求・
    /// 追従元に紐づく状態（構造・履歴・準備待ち）・ページの記憶をまとめて捨てる。
    /// 判断の中身は <see cref="EditorSupportUpdateLoop.Restart"/> と
    /// <see cref="EditorSupportController.ResetForWorkspaceSwitch"/> にあり、どちらもテストで固定してある。</summary>
    public void ResetEditorSupportForWorkspaceSwitch() {
        _editorSupportDebounceTimer?.Stop();
        _editorSupportFileWatcher?.Stop();
        _editorSupportLoop?.Restart();   // 追従元を外す前に、前のファイルを描いている描画を止める
        if (_editorSupport.ResetForWorkspaceSwitch() is { } previous) {
            previous.Control.ViewportScrolled -= EditorSupportSource_ViewportScrolled;
            previous.Control.CaretMoved -= EditorSupportSource_CaretMoved;
        }
        _editorSupport.WebView.ResetPageState();
        _editorSupportForceFullPage = false;
        // 編集モードは WebView controller が所有する。次の .md に編集状態を持ち越さない。
        _editorSupport.WebView.SetMarkdownEditMode(false);
        UpdateEditorSupportPinToggle();
        UpdateEditorSupportNavAffordances();
    }
    private void EditorSupportSource_ViewportScrolled(object? sender, EventArgs e) {
        if (_syncingEditorFromSupport || sender is not VimEditorControl editor)
            return;
        PostEditorSupportScrollPosition(editor);
    }
    private EditorSupportWebMessageDispatcher? _editorSupportMessageDispatcher;
    private EditorSupportWebMessageDispatcher EditorSupportMessageDispatcher
        => _editorSupportMessageDispatcher ??= new EditorSupportWebMessageDispatcher(
            PochiBridge.HandlePochiBridgeMessage,
            ScrollEditorSupportSourceTo,
            line => FocusEditorSupportSource(line),
            href => _ = HandleEditorSupportLinkClickedAsync(href),
            ToggleMarkdownTaskCheckbox,
            ApplyMarkdownPreviewEdit);
    public void EditorSupport_WebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
        => EditorSupportMessageDispatcher.Dispatch(
            e.WebMessageAsJson, sender, sourceAvailable: _editorSupport.Source is not null);
    private void ScrollEditorSupportSourceTo(EditorSupportPageScroll scroll) {
        if (_editorSupport.Source is not { } source)
            return;
        var editor = source.Control;
        _syncingEditorFromSupport = true;
        try {
            if (scroll.Line is not { } line || editor.LineHeight <= 0) {
                editor.ScrollToVerticalRatio(scroll.Ratio);
                return;
            }
            var lineHeight = editor.LineHeight;
            var visualCount = editor.VisualLineCount;
            var y = EditorSupportScrollSync.VisualLineAt(line, editor.DocumentInfo.LineCount, visualCount, editor.GetTextVisualLine) * lineHeight;
            var max = Math.Max(0, visualCount * lineHeight - editor.TextViewportHeight);
            y += (max - y) * Math.Clamp(scroll.Tail, 0, 1);
            editor.ScrollToOffset(Math.Clamp(y, 0, max), editor.HorizontalOffset);
        }
        finally { _syncingEditorFromSupport = false; }
    }
    public void OnToggleEditorSupportEdit(object sender, RoutedEventArgs e) {
        EditorSupportFramePresenter.ToggleMarkdownEditMode();
    }
    private void ApplyMarkdownPreviewEdit(string text) {
        var tab = _editorSupport.Source;
        if (tab?.Control.FilePath is not { } filePath
            || _editorSupportResolver.Resolve(filePath).Provider is not MarkdownEditorSupport
            || string.Equals(tab.Control.Text, text, StringComparison.Ordinal))
            return;
        tab.Control.SetText(text);
    }
    private void FocusEditorSupportSource(int? line, int column0 = 0, bool alignTop = false) {
        var tab = _editorSupport.Source;
        if (tab is null)
            return;
        view.ShowEditorPane();   // ドックでは中央にも下／右にも置ける（既定は中央）
        SetActiveEditorTab(tab);
        if (line is int l) {
            tab.Control.NavigateTo(l - 1, Math.Max(0, column0));
            if (alignTop)
                tab.Control.ScrollCursorToTop();
        }
        tab.Control.Focus();
        panes.NoteFocus(PaneKind.Editor);
    }
    public void EditorSupport_ContextMenuRequested(object? sender, CoreWebView2ContextMenuRequestedEventArgs e) {
        if (_editorSupport.Source is null || sender is not CoreWebView2 core)
            return;
        try {
            for (var i = e.MenuItems.Count - 1; i >= 0; i--) {
                if (e.MenuItems[i].Name is "back" or "forward")
                    e.MenuItems.RemoveAt(i);
            }
            EditorSupportContextLinkBridge.RemoveBuiltInOpenInNewWindow(e.MenuItems);
            var item = core.Environment.CreateContextMenuItem( "エディタへフォーカス", null, CoreWebView2ContextMenuItemKind.Command);
            item.CustomItemSelected += (_, _) => Dispatcher.BeginInvoke(() => FocusEditorSupportSource(null));
            e.MenuItems.Insert(0, item);
            var back = core.Environment.CreateContextMenuItem( "前のファイルへ戻る", null, CoreWebView2ContextMenuItemKind.Command);
            back.IsEnabled = _editorSupport.History.CanGoBack;
            back.CustomItemSelected += (_, _) => Dispatcher.BeginInvoke(() => _ = EditorSupportGoBackAsync());
            e.MenuItems.Insert(1, back);
            e.MenuItems.Add(core.Environment.CreateContextMenuItem("", null, CoreWebView2ContextMenuItemKind.Separator));
            var rebuild = core.Environment.CreateContextMenuItem("表示を作り直す（固まったとき）", null, CoreWebView2ContextMenuItemKind.Command);
            rebuild.CustomItemSelected += (_, _) => Dispatcher.BeginInvoke(() => RebuildEditorSupport());
            e.MenuItems.Add(rebuild);
            // リンク上での右クリックか（＝生 href の取得）は非同期でしか分からないので、メニュー表示を待たせる。
            _ = AddEditorSupportLinkMenuItemAsync(core, e, e.GetDeferral(), _editorSupport.Source?.Control.FilePath);
        } catch {
        }
    }
    /// <summary>右クリックがリンク上なら「別ウィンドウで開く」を足す。宛先の振り分け（URL＝ブラウザ／
    /// ファイル＝エディタ）はクリック時（<see cref="HandleEditorSupportLinkClickedAsync"/>）と同じ解決を使う。</summary>
    private async Task AddEditorSupportLinkMenuItemAsync( CoreWebView2 core, CoreWebView2ContextMenuRequestedEventArgs e, CoreWebView2Deferral deferral, string? sourcePath) {
        try {
            var href = await EditorSupportContextLinkBridge.ReadHrefAsync(core);
            var target = LinkOpenTargetResolver.Resolve(_workspace, href, sourcePath);
            if (SelectionActionPresentation.DetachedWindowLinkHeader(target) is not { } header)
                return;
            var item = core.Environment.CreateContextMenuItem(header, null, CoreWebView2ContextMenuItemKind.Command);
            item.CustomItemSelected += (_, _) => Dispatcher.BeginInvoke(() => view.OpenLinkInDetachedWindow(target));
            e.MenuItems.Insert(0, item);
        } catch {
            // メニューを組めなくても表示は続ける（deferral は必ず完了させる）。
        } finally {
            deferral.Complete();
        }
    }

    /// <summary>EditorSupport ペインの「エクスポート」（HTML/PDF 保存）。ヘッダーのエクスポート ボタン → ドロップダウンから、現在のプレビューをファイルへ書き出す。HTML は仮想ホスト依存を外して 単体で開ける形へ（<see cref="PortableHtml"/>）、PDF はペインの WebView2 の表示内容をそのまま （WYSIWYG・プレビューのテーマ反映）<c>PrintToPdfAsync</c> で出力する。</summary>
    public void OnExportEditorSupportClick(object sender, RoutedEventArgs e) {
        if (sender is Button { ContextMenu: { } menu } button) {
            var filePath = _editorSupport.Source?.Control.FilePath;
            ExportMarkdownMenuItem.IsEnabled = filePath is not null
                && _editorSupport.Pipeline.SupportsMarkdownExport(_editorSupports.Resolve(filePath));
            menu.PlacementTarget = button;
            menu.Placement = PlacementMode.Bottom;
            menu.IsOpen = true;
        }
    }
    public async void OnExportEditorSupportHtml(object sender, RoutedEventArgs e) {
        var source = _editorSupport.Source;
        var filePath = source?.Control.FilePath;
        if (source is null || filePath is null)
            return;
        var provider = _editorSupports.Resolve(filePath);
        if (!_editorSupport.Pipeline.SupportsHtmlExport(provider))
            return; // ビジュアル提供者（CSV/TSV 等）や URI 提供者・非対応ファイルは書き出す HTML が無い。
        var dialog = new Microsoft.Win32.SaveFileDialog {
            Title = "HTMLとして保存", Filter = "HTML ファイル (*.html)|*.html", FileName = Path.GetFileNameWithoutExtension(filePath) + ".html", };
        if (dialog.ShowDialog(window.Window) != true)
            return;
        var text = source.Control.Text;
        var sourceDir = Path.GetDirectoryName(filePath);
        var assetsDir = Path.Combine(AppContext.BaseDirectory, "Assets", "Web");
        var target = dialog.FileName;
        try {
            var portable = await _editorSupport.Pipeline.RenderPortableHtmlAsync(provider,
                EditorSupportContext.For(_workspace, filePath, text, null,
                    _settings.Appearance.MarkdownPreviewTheme), sourceDir, assetsDir);
            if (portable is null)
                return;
            await File.WriteAllTextAsync(target, portable, System.Text.Encoding.UTF8);
        } catch (Exception ex) {
            ReportEditorSupportExportError("HTML", ex.Message);
        }
    }
    public async void OnExportEditorSupportPdf(object sender, RoutedEventArgs e) {
        var source = _editorSupport.Source;
        var filePath = source?.Control.FilePath;
        if (source is null || filePath is null)
            return;
        if (!_editorSupport.Pipeline.SupportsHtmlExport(_editorSupports.Resolve(filePath)))
            return;
        if (_editorSupport.WebView.Core is not { } core)
            return; // まだ描画されていない（ペイン未表示）。
        var dialog = new Microsoft.Win32.SaveFileDialog {
            Title = "PDFとして保存", Filter = "PDF ファイル (*.pdf)|*.pdf", FileName = Path.GetFileNameWithoutExtension(filePath) + ".pdf", };
        if (dialog.ShowDialog(window.Window) != true)
            return;
        try {
            var settings = core.Environment.CreatePrintSettings();
            settings.ShouldPrintBackgrounds = true; // プレビューの背景（テーマ色）ごと出す＝WYSIWYG。
            if (!await core.PrintToPdfAsync(dialog.FileName, settings))
                ReportEditorSupportExportError("PDF", "WebView2 が書き出しに失敗しました。");
        } catch (Exception ex) {
            ReportEditorSupportExportError("PDF", ex.Message);
        }
    }
    public async void OnExportEditorSupportMarkdown(object sender, RoutedEventArgs e) {
        var source = _editorSupport.Source;
        var filePath = source?.Control.FilePath;
        if (source is null || filePath is null)
            return;
        var provider = _editorSupports.Resolve(filePath);
        if (!_editorSupport.Pipeline.SupportsMarkdownExport(provider))
            return;
        var dialog = new Microsoft.Win32.SaveFileDialog {
            Title = "Markdownとして保存", Filter = "Markdown ファイル (*.md)|*.md", FileName = Path.GetFileNameWithoutExtension(filePath) + ".md", };
        if (dialog.ShowDialog(window.Window) != true)
            return;
        var text = source.Control.Text;
        try {
            var markdown = await _editorSupport.Pipeline.RenderMarkdownAsync(provider,
                EditorSupportContext.For(_workspace, filePath, text, null,
                    _settings.Appearance.MarkdownPreviewTheme));
            if (markdown is null)
                return;
            await File.WriteAllTextAsync(dialog.FileName, markdown, System.Text.Encoding.UTF8);
        } catch (Exception ex) {
            ReportEditorSupportExportError("Markdown", ex.Message);
        }
    }
    private void ReportEditorSupportExportError(string kind, string message)
        => ToastService.Error($"{kind} のエクスポートに失敗しました。 {message}");
}
