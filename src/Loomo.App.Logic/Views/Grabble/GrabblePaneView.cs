using System.Windows.Automation;

namespace sk0ya.Loomo.App.Views;

/// <summary>
/// Grabble の窓（§26.11）の中身。Grabble の Web ページを WebView2 で 1 枚載せ、ページの頼みは <see cref="GrabbleFeature"/> に答えさせる。
/// <para>読み込むのは<b>見えてから</b>（隠れた WebView2 は初期化が終わらない）。ワークスペースを切り替えると、その部屋の
/// メモのページへ読み直す。読み込めないとき（ネットに出られない・公開ビルドが無い）は、同じ場所に理由と「再読み込み」を出す。</para>
/// XAML を持たない（部品が少なく、色と字の大きさは部屋のトークンをそのまま引く）。
/// </summary>
internal sealed class GrabblePaneView : UserControl
{
    private readonly GrabbleFeature _feature;
    private readonly LoomoWebView2 _web = new();
    private readonly Border _card = new() { Visibility = Visibility.Collapsed };
    private readonly Grid _body = new();
    private bool _webAttached;
    private bool _attachScheduled;
    private Guid? _workspace;
    private bool _started;
    /// <summary>ページを読み終えていて、打てる。</summary>
    private bool _ready;
    private string? _loadedUri;
    private bool _focusWhenReady;

    /// <summary>ページの中で Esc が押された（ページのメニューを閉じる Esc は除く）。</summary>
    public event Action? CloseRequested;

    public GrabblePaneView(GrabbleFeature feature)
    {
        _feature = feature;
        Focusable = false;
        SetResourceReference(BackgroundProperty, "Panel");
        AutomationProperties.SetAutomationId(this, "GrabblePane");
        _card.SetResourceReference(Border.BackgroundProperty, "Panel");
        // WebView2 は木に載せた時点（Loaded）で D3D の用意に ~120ms 使う。起動の部屋で見えていると初フレームを
        // 遅らせるので、載せるのは見えてから描画が一度済んだあと（EnsureWebAttached）。ページはどのみちネットから読む。
        _body.Children.Add(_card);
        Content = _body;
        IsVisibleChanged += (_, e) =>
        {
            if (e.NewValue is true)
                _ = StartOrRefreshAsync();
            else
                _focusWhenReady = false;
        };
    }

    /// <summary>前に出ている部屋が変わった。その部屋のメモのページへ。</summary>
    public void SetWorkspace(Guid? workspace)
    {
        _workspace = workspace;
        if (IsVisible)
            _ = StartOrRefreshAsync();
    }

    /// <summary>読み直す（窓の見出しとカードの「再読み込み」）。</summary>
    public void Reload()
    {
        _loadedUri = null;
        _ = StartOrRefreshAsync();
    }

    /// <summary>キーボードの焦点を、ページの入力欄へ。読み込みの途中なら終わってから。カードが出ていればカードへ。</summary>
    public void FocusPage()
    {
        _focusWhenReady = !_ready;
        if (_card.Visibility == Visibility.Visible)
            PaneFocusElementResolver.FocusFirstFocusable(_card);
        else if (_ready)
        {
            _web.Focus();
            _ = _web.TryCore()?.ExecuteScriptAsync("document.querySelector('input:not([type]), input[type=text]')?.focus()");
        }
    }

    /// <summary>WebView2 を木へ載せる。描画（Render）より後に回る Background で載せ、載せ終えたら読み込みへ進む。</summary>
    private bool EnsureWebAttached()
    {
        if (_webAttached)
            return true;
        if (_attachScheduled)
            return false;
        _attachScheduled = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
        {
            _attachScheduled = false;
            if (_webAttached)
                return;
            _webAttached = true;
            _body.Children.Insert(0, _web);
            if (IsVisible)
                _ = StartOrRefreshAsync();
        }));
        return false;
    }

    private const string CloseMessage = "\"loomo:close\"";

    /// <summary>Esc は、ページのメニューが開いていればそれを閉じるだけ（ブラウザが閉じる）、変換中なら変換の取り消し。どちらでもなければ窓を閉じる。</summary>
    private const string HostScript = """
        window.__grabbleHost = true;
        window.addEventListener('keydown', e => {
            if (e.key !== 'Escape' || e.isComposing || document.querySelector(':popover-open, dialog[open]')) return;
            setTimeout(() => { if (!e.defaultPrevented) window.chrome.webview.postMessage('loomo:close'); });
        }, true);
        """;

    private async Task StartOrRefreshAsync()
    {
        if (_workspace is null)
        {
            ShowCard("フォルダーを開くと使えます", "Grabble のメモはワークスペースごとに保存します。タイトルバーのタブからフォルダーを開いてください。", reload: false);
            return;
        }
        if (!EnsureWebAttached())
            return;   // 載せ終えたら、そこからもう一度呼ばれる
        if (!_started)
        {
            _started = true;
            try
            {
                await _web.EnsureCoreWebView2Async();
                var core = _web.CoreWebView2;
                await core.AddScriptToExecuteOnDocumentCreatedAsync(HostScript);
                core.WebMessageReceived += OnWebMessage;
                core.NavigationCompleted += OnNavigationCompleted;
            }
            catch (Exception ex)
            {
                _started = false;
                ShowCard("Grabble を表示できませんでした", $"WebView2 を用意できませんでした：{ex.Message}");
                return;
            }
        }
        Navigate();
    }

    private void Navigate()
    {
        if (_workspace is not { } workspace)
            return;
        if (_web.TryCore() is not { } core)
            return;
        // 色は部屋の明暗に合わせる。テーマを変えたあと、次に見えたときに読み直す（メモは保存済みなので消えない）
        var uri = GrabbleFeature.PageUri(workspace, ThemeManager.IsLightActive);
        if (uri == _loadedUri)
            return;
        _loadedUri = uri;
        _ready = false;
        // 置き場所（GitHub Pages）は「10 分はキャッシュを使ってよい」と返すので、ただの Navigate では公開し直した直後に
        // 再読み込みしても Loomo を開き直しても前の版が出る。入口の HTML だけ必ず取りに行く（部品は名前に版が入っている）
        core.NavigateWithWebResourceRequest(
            core.Environment.CreateWebResourceRequest(uri, "GET", null, "Cache-Control: no-cache"));
    }

    private void OnNavigationCompleted(object? sender, CoreWebView2NavigationCompletedEventArgs e)
    {
        if (e.IsSuccess && e.HttpStatusCode is 0 or < 400)
        {
            _card.Visibility = Visibility.Collapsed;
            _ready = true;
            if (_focusWhenReady)
                FocusPage();
            return;
        }
        _loadedUri = null;   // 再読み込みで読み直せるように
        var reason = e.IsSuccess
            ? $"Grabble の公開ビルドが見つかりませんでした（HTTP {e.HttpStatusCode}）。まだ公開されていないか、置き場所が変わった可能性があります。"
            : e.WebErrorStatus switch
            {
                CoreWebView2WebErrorStatus.HostNameNotResolved or CoreWebView2WebErrorStatus.Disconnected
                    or CoreWebView2WebErrorStatus.CannotConnect or CoreWebView2WebErrorStatus.Timeout
                    or CoreWebView2WebErrorStatus.ConnectionAborted or CoreWebView2WebErrorStatus.ConnectionReset
                    or CoreWebView2WebErrorStatus.ServerUnreachable
                    => "ページの置き場所に届きませんでした。ネットにつながっているか確かめてから「再読み込み」を押してください。",
                _ => "ページを読み込めませんでした。少し待ってから「再読み込み」を押してください。",
            };
        ShowCard("Grabble を読み込めませんでした", reason + $"\n読み込み元：{GrabbleFeature.BaseUrl}");
    }

    private async void OnWebMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        string json;
        try { json = e.WebMessageAsJson; }
        catch { return; }
        if (json == CloseMessage)
        {
            if (GrabbleFeature.IsGrabblePage(e.Source))
                CloseRequested?.Invoke();
            return;
        }
        var reply = await _feature.HandleAsync(json, e.Source);
        try { _web.TryCore()?.PostWebMessageAsJson(reply); }
        catch { /* 閉じかけ・読み直し中のページには返さない */ }
    }

    private void ShowCard(string title, string detail, bool reload = true)
    {
        var panel = ViewerCards.Panel();
        panel.Children.Add(ViewerCards.Line(title, "Fs14", "Fg", bold: true, top: 0));
        panel.Children.Add(ViewerCards.Line(detail, "Fs12", "FgDim", top: 6));
        if (reload)
            panel.Children.Add(ViewerCards.Buttons(ViewerCards.Button("再読み込み", "SecondaryButton", Reload, "GrabbleReloadButton")));
        _card.Child = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        _card.Visibility = Visibility.Visible;   // WebView2 は隠さずに上から覆う（隠すと初期化が終わらないことがある）
        _ready = false;
        if (_focusWhenReady || _web.IsKeyboardFocusWithin)
            Dispatcher.BeginInvoke(DispatcherPriority.Input, FocusPage);   // 覆ったページに Esc を渡さない
    }
}
