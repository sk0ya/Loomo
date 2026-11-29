using sk0ya.Loomo.App.Views;

namespace sk0ya.Loomo.App.Services;

/// <summary>EditorSupport の追従元、ピン留め、ファイル履歴を所有する機能コントローラー。</summary>
internal sealed class EditorSupportController
{
    private FrameworkElement? _visual;
    private IEditorSupportVisual? _mountedVisual;
    private DispatcherTimer? _caretTimer;
    private DispatcherTimer? _readyTimer;

    internal EditorSupportController()
    {
        WebView = null!;
        Visuals = new EditorSupportVisualHost();
    }
    public EditorSupportController(
        EditorSupportWebViewController webView,
        EventHandler<EditorSupportContentEdited> contentEdited)
    {
        WebView = webView;
        Visuals = new EditorSupportVisualHost(contentEdited);
    }

    public EditorSupportWebViewController WebView { get; }

    public IEditorSupportSettingsVisual? CurrentSettingsVisual => _mountedVisual as IEditorSupportSettingsVisual;

    /// <summary>このペインが持つビジュアル表示インスタンス群（提供者ごとに1つ）。</summary>
    public EditorSupportVisualHost Visuals { get; }
    public EditorSupportPipeline Pipeline { get; } = new();
    public EditorTab? Source { get; private set; }
    public bool IsPinned { get; set; }
    public bool IsNavigating { get; set; }
    public EditorSupportHistory History { get; } = new();
    public IReadOnlyList<OutlineNode>? OutlineRoots { get; private set; }
    public EditorTab? OutlineSource { get; private set; }
    /// <summary>いま出ている構造を取ったファイル。<b>追従元タブだけでは足りない</b>——
    /// 同じタブで別のファイルを開き直すと、前のファイルの構造が「このタブのもの」として残る。</summary>
    public string? OutlineFilePath { get; private set; }
    public LspRange? CurrentSymbolRange { get; set; }
    public (int Line, int Col)? CurrentCaret { get; set; }
    public int ReadyAttempts { get; private set; }
    public Stopwatch? DiagnosticStopwatch { get; set; }
    public ICodeOutlineView? OutlineView { get; set; }

    /// <summary>
    /// 画面に出したフレームに合わせてアウトライン状態を確定する。<b>ここが唯一の書き込み口</b>で、
    /// 呼ばれるのは <c>EditorSupportRenderEngine.Emit</c>（キャンセル確認の直後）だけ。
    /// 描画の途中で書くと、追い越されて捨てられた描画が「画面に出ていない構造」を記録してしまい、
    /// 以後キャレット追従（②パネルの取り直し）だけが黙って止まる。
    /// </summary>
    internal void CommitOutline(EditorSupportOutlineCommit commit)
    {
        switch (commit.Kind)
        {
            case EditorSupportOutlineCommitKind.Clear:
                ClearOutline();
                break;
            case EditorSupportOutlineCommitKind.Replace:
                OutlineSource = commit.Source;
                OutlineFilePath = commit.FilePath;
                OutlineRoots = commit.Roots;
                CurrentSymbolRange = commit.SymbolRange;
                CurrentCaret = commit.Caret;
                break;
            case EditorSupportOutlineCommitKind.Keep:
                CurrentSymbolRange = commit.SymbolRange;
                CurrentCaret = commit.Caret;
                break;
        }
    }

    public void ClearOutline()
    {
        OutlineRoots = null;
        OutlineSource = null;
        OutlineFilePath = null;
        CurrentSymbolRange = null;
        CurrentCaret = null;
    }

    /// <summary>
    /// いま出ている構造が、この追従元・このファイルのものか。<b>「構造が出ているか」の判定は必ずこれを通す</b>
    /// ——タブだけを見ていると、別ファイルへ切り替えた直後の一瞬に前のファイルの構造で
    /// キャレット追従を動かしてしまう。
    /// </summary>
    public bool OutlineMatches(EditorTab? source, string? filePath)
        => OutlineRoots is not null
           && source is not null
           && ReferenceEquals(OutlineSource, source)
           && SamePath(OutlineFilePath, filePath);

    public int? CurrentOutlineLine(EditorTab? source, string? filePath, int line, int column)
    {
        if (!OutlineMatches(source, filePath) || OutlineRoots is not { } roots)
            return null;
        return CodeOutline.FindEnclosing(roots, line, column) is { } member
            ? member.Line0 + 1
            : 0;
    }

    private static bool SamePath(string? left, string? right)
    {
        if (left is null || right is null)
            return left is null && right is null;
        try
        {
            return string.Equals(
                Path.GetFullPath(left), Path.GetFullPath(right), StringComparison.OrdinalIgnoreCase);
        }
        catch { return string.Equals(left, right, StringComparison.OrdinalIgnoreCase); }
    }

    public bool ShouldRefreshCallPanels(EditorTab source, string? filePath, int caretLine, int caretColumn)
    {
        if (!OutlineMatches(source, filePath))
            return false;
        if (CurrentSymbolRange is { } range
            && CodeEditorSupportAnalysis.CaretInRange(range, caretLine, caretColumn))
            return false;
        return CurrentSymbolRange is not null
            || CurrentCaret is not { } previous
            || previous.Line != caretLine
            || previous.Col != caretColumn;
    }

    /// <summary>キャレット移動をデバウンスして再描画要求へ変える。要求を投げるだけで自分では描かない。</summary>
    public void ScheduleCaretRefresh(Action requestRefresh)
    {
        if (OutlineRoots is null)
            return;
        if (_caretTimer is null)
        {
            _caretTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
            _caretTimer.Tick += (_, _) =>
            {
                _caretTimer.Stop();
                requestRefresh();
            };
        }
        _caretTimer.Stop();
        _caretTimer.Start();
    }

    public void ScheduleReadyRetry(TimeSpan interval, EventHandler tick)
    {
        if (_readyTimer is null)
        {
            _readyTimer = new DispatcherTimer { Interval = interval };
            _readyTimer.Tick += tick;
        }
        if (!_readyTimer.IsEnabled)
        {
            ReadyAttempts = 0;
            _readyTimer.Start();
        }
    }

    public int AdvanceReadyAttempt() => ++ReadyAttempts;

    public void StopReadyRetry()
    {
        _readyTimer?.Stop();
        ReadyAttempts = 0;
    }

    /// <summary>
    /// ビジュアル提供者の中身を先に整える。<b>ホストへは載せない</b>——載せてから読み込みを待つと、
    /// その間ペインには新しいファイルの題名で前のファイルの中身が出てしまう。
    /// 戻り値は UI へ反映する関数で、<see cref="MountVisual"/> の直後に同期で呼ぶ。
    /// </summary>
    public async Task<(IEditorSupportVisual Visual, Action Apply)> PrepareVisualAsync(
        IEditorSupportVisualProvider provider,
        string filePath,
        string text,
        CancellationToken ct)
    {
        var visual = Visuals.GetOrCreate(provider);
        var apply = await visual.PrepareAsync(
            filePath, provider.UsesEditorText ? text : string.Empty, ct);
        return (visual, apply);
    }

    /// <summary>整え終わった表示インスタンスをペインへ載せる（同期・フレーム適用の一部）。</summary>
    public void MountVisual(Panel host, IEditorSupportVisual visual)
    {
        _mountedVisual = visual;
        ShowVisual(host, visual.View);
    }

    public void ShowVisual(Panel host, FrameworkElement view)
    {
        if (_mountedVisual is not null && !ReferenceEquals(_mountedVisual.View, view))
            _mountedVisual = null;

        if (!ReferenceEquals(_visual, view))
        {
            if (_visual is not null)
                host.Children.Remove(_visual);
            host.Children.Add(view);
            _visual = view;
        }
        view.Visibility = Visibility.Visible;
        if (WebView.View is not null)
            WebView.View.Visibility = Visibility.Collapsed;
    }

    public void ShowWebView()
    {
        _mountedVisual = null;
        if (_visual is not null)
            _visual.Visibility = Visibility.Collapsed;
        if (WebView.View is not null)
            WebView.View.Visibility = Visibility.Visible;
    }

    public bool TryChangeSource(
        EditorTab source,
        bool force,
        EventHandler viewportScrolled,
        EventHandler<CaretInfo> caretMoved)
    {
        if (ReferenceEquals(Source, source))
            return false;
        if (IsPinned && !force && Source is not null)
            return false;

        if (Source is { IsRealized: true } previous)
        {
            previous.Control.ViewportScrolled -= viewportScrolled;
            previous.Control.CaretMoved -= caretMoved;
        }
        Source = source;
        if (!IsNavigating)
            History.Navigate(source.PeekFilePath);
        StopReadyRetry();
        DiagnosticStopwatch = null;
        if (source.IsRealized)
        {
            source.Control.ViewportScrolled += viewportScrolled;
            source.Control.CaretMoved += caretMoved;
        }
        return true;
    }

    /// <summary>Pinトグル後に追従させるエディタを返す。既存sourceがあるPin操作では固定を保つ。</summary>
    public EditorTab? ApplyPinState(bool isPinned, EditorTab? activeSource)
    {
        IsPinned = isPinned;
        return IsPinned && Source is not null ? null : activeSource;
    }

    public EditorTab? DetachSource()
    {
        var previous = Source;
        Source = null;
        return previous;
    }

    public async Task NavigateHistoryAsync(
        bool back,
        IReadOnlyList<EditorTab> openTabs,
        Action<EditorTab> activate,
        Func<string, Task> openFile)
    {
        IsNavigating = true;
        try
        {
            while ((back ? History.GoBack() : History.GoForward()) is { } path)
            {
                var open = openTabs.FirstOrDefault(tab =>
                    string.Equals(tab.PeekFilePath, path, StringComparison.OrdinalIgnoreCase));
                if (open is not null)
                {
                    activate(open);
                    return;
                }
                if (File.Exists(path))
                {
                    await openFile(path);
                    return;
                }
            }
        }
        finally
        {
            IsNavigating = false;
        }
    }

    /// <summary>
    /// 利用者が「作り直す」を選んだ。<b>追従元・ピン・履歴は残し</b>、表示の側に溜まったものだけを捨てる
    /// ——載せていたビジュアル（CSV グリッド等）の実体、取ってあった構造、準備待ちの回数。
    /// 構造を捨てるのは、固まって見える原因が「古い構造に合わせたキャレット追従」のこともあるから。
    /// WebView2 側は <see cref="EditorSupportWebViewController.Rebuild"/> が受け持つ。
    /// </summary>
    public void ResetForRebuild(Panel host)
    {
        if (_visual is not null)
            host.Children.Remove(_visual);
        _visual = null;
        _mountedVisual = null;
        Visuals.Reset();
        ClearOutline();
        StopReadyRetry();
        _caretTimer?.Stop();
        DiagnosticStopwatch = null;
    }

    /// <summary>
    /// ワークスペース切替。追従元を外し、<b>その追従元に紐づいて覚えていたものを全部捨てる</b>。
    /// 戻り値は外した追従元（呼び元がイベント購読を外すため）。
    /// <para>
    /// 追従元を外すだけでは足りない。エディタタブの実体はワークスペースごとに生き続けるので、戻ってくると
    /// 同じインスタンスがまた追従元になり、残っていた構造が「このタブ・このファイルのもの」として一致してしまう。
    /// 履歴を残せば「戻る」が前のワークスペースのファイルを開き、準備待ちの回数を残せば猶予が短くなる。
    /// </para>
    /// </summary>
    public EditorTab? ResetForWorkspaceSwitch()
    {
        var previous = DetachSource();
        IsPinned = false;
        IsNavigating = false;
        History.Clear();
        ClearOutline();
        StopReadyRetry();
        _caretTimer?.Stop();
        DiagnosticStopwatch = null;
        return previous;
    }

}

