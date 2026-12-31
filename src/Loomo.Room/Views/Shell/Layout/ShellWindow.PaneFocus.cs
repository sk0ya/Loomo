namespace sk0ya.Loomo.App.Views;
/// <summary>ShellWindow: フォーカス追跡と方向移動（Ctrl+W h/j/k/l）。フォーカス領域の記録、隣接領域の探索、 ビューポート/サイドバー/ペインへのフォーカス適用、ペイン/サイドバー矩形の取得。 キー入口・リサイズモードは ShellWindow.PaneNavigation.cs。</summary>
public partial class ShellWindow {
    private readonly Dictionary<PaneKind, WeakReference<IInputElement>> _lastPaneFocus = new();
    private WeakReference<IInputElement>? _lastSidebarFocus;

    /// <summary>最後に「ペイン／サイドバーの内部」が持っていたキーボードフォーカス（位置と要素の対）。
    /// アクティビティバーのボタンや本体外のウィンドウは内部ではないので更新しない。設定ウィンドウを
    /// 挟んだあとの戻り先の起点になる（設計書 §31.8）。</summary>
    private (PaneFocusTarget Target, WeakReference<IInputElement> Element)? _lastInnerFocus;

    /// <summary>「直前のペインへ」の戻り先（§24.58）。内部フォーカスの記録と同じ場所で積む。</summary>
    private readonly PaneFocusHistory<IInputElement> _paneFocusHistory = new();

    private void OnWindowPreviewGotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e) {
        _keyboard?.OnExternalFocusChange(suppressModeExit: _suppressResizeExit);
        if (e.NewFocus is not DependencyObject d)
            return;
        if (PaneFocusElementResolver.FindPaneOf(d, _paneElements) is { } kind) {
            if (PaneFocusNavigationPolicy.ShouldRememberPaneFocus(
                    kind, e.NewFocus is System.Windows.Controls.Primitives.ButtonBase))
                _lastPaneFocus[kind] = new WeakReference<IInputElement>(e.NewFocus);
            if (SideOf(kind) is { } side && IsWithin(d, side.View))
                _focusedRegion = side.Focus;
            else if (ViewsFor(kind) is { } views && views.SetFocusedFromElement(d, IsPointerPressed()) is { } viewId) {
                _focusedRegion = PaneFocusTarget.Viewport(kind, viewId);
                // 並べて映しているほかの 1 枚を押した：選んでいるタブ（ブラウザならアドレス欄も）をそこへ合わせる。
                if (views.LeafCount > 1 && views.FocusedTabId != ActiveTabIdOf(kind))
                    SyncActiveFromViewport(kind);
            }
            else
                _focusedRegion = PaneFocusTarget.Of(kind);
            _lastInnerFocus = (_focusedRegion.Value, new WeakReference<IInputElement>(e.NewFocus));
            _paneFocusHistory.Record(_focusedRegion.Value, e.NewFocus);
            TabSwitcher.TouchForPane(kind);
            RoomTrail.RecordTrailPane(kind);
        } else if (IsWithin(d, SidebarContainer)) {
            _focusedRegion = PaneFocusTarget.Sidebar;
            _lastSidebarFocus = new WeakReference<IInputElement>(e.NewFocus);
            _lastInnerFocus = (PaneFocusTarget.Sidebar, _lastSidebarFocus);
            _paneFocusHistory.Record(PaneFocusTarget.Sidebar, e.NewFocus);
        }
    }

    /// <summary>マウス（タッチ・ペンもマウスに読み替わる）で押している最中か。</summary>
    private static bool IsPointerPressed()
        => Mouse.LeftButton == MouseButtonState.Pressed || Mouse.RightButton == MouseButtonState.Pressed || Mouse.MiddleButton == MouseButtonState.Pressed;

    /// <summary>直前に居たペイン（分割ならそのビューポート、またはサイドバー）へ戻る（<c>pane.focus.previous</c>・§24.58）。
    /// 戻った先から押せば元へ戻る。戻り先が閉じられていれば、設定ウィンドウからの復帰と同じ規則で
    /// 近いところ（同じペイン・サイドバー）へ落とす。</summary>
    private void FocusPreviousPane() {
        if (_paneFocusHistory.Previous is not { } previous)
            return;
        ApplyFocusReturn(new FocusReturnOrigin(previous.Target.Pane, previous.Target.ViewportId), previous.Element);
    }

    // ===== 設定ウィンドウ（本体の外で入力を受ける面）を挟んだときのフォーカス復帰（設計書 §31.8） =====

    private FocusReturnOrigin? _focusReturnOrigin;
    private WeakReference<IInputElement>? _focusReturnElement;

    /// <summary>設定ウィンドウを開く直前の「最後の内部フォーカス」を控える。開く操作自体が
    /// アクティビティバーのボタンへフォーカスを移していることがあるので、現在のフォーカスではなく
    /// <see cref="_lastInnerFocus"/>（ペイン／サイドバー内部に最後にあった位置）を使う。
    /// 開いている間の内部フォーカス変化では更新しない——閉じる過程で本体が再アクティブ化されるときの
    /// 横取りまで拾ってしまい、直そうとしている状態そのものを起点にしてしまうため。</summary>
    private void CaptureFocusReturnOrigin() {
        if (_lastInnerFocus is not { } last) {
            _focusReturnOrigin = null;
            _focusReturnElement = null;
            return;
        }
        _focusReturnOrigin = new FocusReturnOrigin(last.Target.Pane, last.Target.ViewportId);
        _focusReturnElement = last.Element;
    }

    /// <summary>設定ウィンドウを閉じたあと、控えておいた場所へフォーカスを戻す。
    /// 本体が再アクティブ化される過程で WebView2（ブラウザペイン）が非同期にフォーカスを取りにいくため、
    /// その後で実行されるよう <see cref="DispatcherPriority.Background"/> へ回してから適用する。</summary>
    private void RestoreFocusReturnOrigin() {
        var origin = _focusReturnOrigin;
        var element = _focusReturnElement;
        _focusReturnOrigin = null;
        _focusReturnElement = null;
        if (origin is null || Dispatcher.HasShutdownStarted || !IsLoaded)
            return;     // 本体ごと終了する経路（Owner が閉じて一緒に閉じた）では戻す先が無い
        Dispatcher.BeginInvoke(DispatcherPriority.Background,
            new Action(() => ApplyFocusReturn(origin.Value, element)));
    }

    /// <summary>戻り先を <see cref="FocusReturnPolicy"/> に決めさせて適用する（判断は純ロジック側）。</summary>
    private void ApplyFocusReturn(FocusReturnOrigin origin, WeakReference<IInputElement>? element) {
        var target = FocusReturnElement.ResolveLive(element, this);
        var paneAvailable = origin.Pane is { } pane && IsPaneFocusableNow(pane);
        var viewportAlive = origin.Pane is { } vpPane && origin.ViewportId != default
            && ViewsFor(vpPane)?.HasViewport(origin.ViewportId) == true;
        var sidebarVisible = _vm.IsSidebarColumnVisible && SidebarContainer.IsVisible;

        var decision = FocusReturnPolicy.Decide(origin, target is not null, paneAvailable, viewportAlive, sidebarVisible);
        if (decision.Kind == FocusReturnKind.Element) {
            // 並べているときは先に区画を選ぶ（押したのではない焦点は、選んでいる区画へ戻されるため・§24.131）。
            if (viewportAlive && target is DependencyObject inside)
                ViewsFor(origin.Pane!.Value)!.SetFocusedFromElement(inside);
            if (target!.Focus()) {
                if (origin.Pane is { } focusedPane)
                    SyncActiveFromViewport(focusedPane);
                return;
            }
            // 要素は残っていたがフォーカスを受け取らなかった。要素なしとして決め直す。
            decision = FocusReturnPolicy.Decide(origin, false, paneAvailable, viewportAlive, sidebarVisible);
        }
        switch (decision.Kind) {
            case FocusReturnKind.Viewport when decision.Pane is { } viewportPane:
                ApplyFocusTarget(PaneFocusTarget.Viewport(viewportPane, decision.ViewportId));
                break;
            case FocusReturnKind.Pane when decision.Pane is { } panePane:
                FocusPane(panePane);
                break;
            case FocusReturnKind.Sidebar:
                FocusSidebar();
                break;
        }
    }

    /// <summary>そのペインへ今フォーカスを戻せるか（画面のどこかに出ているか）。</summary>
    private bool IsPaneFocusableNow(PaneKind kind)
        => _paneElements.ContainsKey(kind) && IsPaneMaterialized(kind);
    private static bool IsWithin(DependencyObject element, DependencyObject ancestor)
        => FocusReturnElement.IsWithin(element, ancestor);
    private void OnWindowDeactivated(object? sender, EventArgs e)
        => _keyboard?.Reset();
    private void FocusPaneInDirection(DropZone direction) {
        if (PaneFocusNavigationPolicy.FindNeighbor(FocusTargets().ToList(), _focusedRegion, direction) is { } target)
            ApplyFocusTarget(target);
    }
    private IEnumerable<PaneFocusCandidate> FocusTargets() {
        foreach (var leaf in AllLeaves()) {
            if (leaf.Hidden)
                continue;
            var side = SideOf(leaf.Kind);
            if (ViewsFor(leaf.Kind) is { LeafCount: > 1 } views) {
                foreach (var (id, rect) in views.ViewportRects(PaneHost))
                    yield return PaneFocusElementResolver.CreateCandidate(
                        PaneFocusTarget.Viewport(leaf.Kind, id), rect);
            } else if ((side?.Main ?? _paneElements.GetValueOrDefault(leaf.Kind)) is { } element
                && PaneFocusElementResolver.TryGetVisibleBounds(element, PaneHost, out var bounds)) {
                yield return new PaneFocusCandidate(PaneFocusTarget.Of(leaf.Kind), bounds);
            }
            // ペインの右側（§39.6.1・§41.1.1）も方向キーで行き来できる。並びは本体の後ろ（同じペインの既定は本体）。
            if (side is not null
                && PaneFocusElementResolver.TryGetVisibleBounds(side.View, PaneHost, out var sideBounds))
                yield return new PaneFocusCandidate(side.Focus, sideBounds);
        }
        if (_vm.IsSidebarColumnVisible && SidebarContainer.IsVisible
            && PaneFocusElementResolver.TryGetVisibleBounds(SidebarContainer, PaneHost, out var sidebarBounds))
            yield return new PaneFocusCandidate(PaneFocusTarget.Sidebar, sidebarBounds);
    }
    private PaneSplitView? ViewsFor(PaneKind kind) => kind switch {
        PaneKind.Editor => _editorViews, PaneKind.Terminal => _terminalViews, PaneKind.Browser => BrowserRoom.Views, _ => null
    };
    private Guid? ActiveTabIdOf(PaneKind kind) => kind switch {
        PaneKind.Editor => _activeEditorTab?.Id, PaneKind.Terminal => _activeTerminalTab?.Id, PaneKind.Browser => _activeBrowserTab?.Id, _ => null
    };
    private void ApplyFocusTarget(PaneFocusTarget target) {
        if (target.IsSidebar) {
            FocusSidebar();
            return;
        }
        var kind = target.Pane!.Value;
        if (SideOf(kind) is { } side && target == side.Focus) {
            FocusPaneSide(side);
            return;
        }
        if (target.ViewportId != default && ViewsFor(kind) is { } views) {
            views.FocusViewport(target.ViewportId);
            _focusedRegion = target;
            SyncActiveFromViewport(kind);
        } else {
            FocusPane(kind);
        }
    }
    private void SyncActiveFromViewport(PaneKind kind) {
        if (kind == PaneKind.Editor && _editorViews?.FocusedTabId is { } eid
            && _editorTabs.FirstOrDefault(t => t.Id == eid) is { } et)
            SetActiveEditorTab(et);
        else if (kind == PaneKind.Terminal && _terminalViews?.FocusedTabId is { } tid
            && _terminalTabs.FirstOrDefault(t => t.Id == tid) is { } tt)
            SetActiveTerminalTab(tt);
        else if (kind == PaneKind.Browser && BrowserRoom.Views.FocusedTabId is { } bid && bid != _activeBrowserTab?.Id)
            BrowserRoom.ActivateBrowserTab(bid, focusView: false, followView: true);
    }
    /// <summary>サイドバーへフォーカスを移す。行き先は段（上段／下段）ごとの区画で、
    /// 指定の段が畳まれていればもう一方へ回す——2区画あるので「サイドバーへ」だけでは決まらない。</summary>
    private void FocusSidebar(ActivityBarSlot slot = ActivityBarSlot.Primary) {
        var host = ResolveSidebarHost(slot);
        if (host is null)
            return;
        PaneFocusElementResolver.FocusSidebar(host, _lastSidebarFocus, view => {
            if (view is FolderTreeView tree)
                tree.FocusTree();
            else
                PaneFocusElementResolver.FocusFirstFocusable(view);
        }, () => _focusedRegion = PaneFocusTarget.Sidebar);
    }

    /// <summary>その段の区画（畳まれていれば見えている方、どちらも畳まれていれば null）。</summary>
    private Panel? ResolveSidebarHost(ActivityBarSlot slot) {
        var wanted = slot == ActivityBarSlot.Secondary ? SecondarySidebarHost : PrimarySidebarHost;
        if (wanted.Visibility == Visibility.Visible)
            return wanted;
        var other = slot == ActivityBarSlot.Secondary ? PrimarySidebarHost : SecondarySidebarHost;
        return other.Visibility == Visibility.Visible ? other : null;
    }
    /// <summary>見ているターミナルをコピーモードにする（§24.128）。モードの中身とキーは Terminal が持つ。</summary>
    private void EnterTerminalCopyMode() {
        FocusPane(PaneKind.Terminal);
        _activeTerminalTab?.View.EnterCopyMode();
    }
    /// <summary>見ているターミナルの画面にあるパスや URL に札を出す（§24.133）。札とキーは Terminal が持つ。</summary>
    private void EnterTerminalQuickSelect() {
        FocusPane(PaneKind.Terminal);
        _activeTerminalTab?.View.EnterHintMode();
    }
    /// <summary>いま出したばかりのペインへ焦点を移す。並べ直しの途中では、画面に載っていないペインは焦点を受けられず、
    /// 元のペインへ戻されることもある。落ち着いてからもう一度見て、入っていなければ移し直す
    /// （そのままだと、出した道具へ打ったつもりの字がエディタに入る）。</summary>
    private void FocusShownPane(PaneKind kind) {
        FocusPane(kind);
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () => {
            if (_paneElements.TryGetValue(kind, out var pane) && !pane.IsKeyboardFocusWithin)
                FocusPane(kind);
        });
    }

    private void FocusPane(PaneKind kind) {
        // ドックに置かない面（Diff 等）は出せないので、現在地も動かさない。動かすと軌跡の点や
        // パレットを閉じた後の「元へ戻す」が、画面に居ない面へフォーカスを当てて何も起きない。
        if (_dockActive && !DockLayoutCoordinator.IsDockable(kind))
            return;
        if (_dockActive && !_dockMode.IsOpen(kind))
            EnsureDockPaneShown(kind);   // 出ていない面へフォーカスが来たら、その領域に出して見せる
        _focusedRegion = PaneFocusTarget.Of(kind);
        if (_paneElements.TryGetValue(kind, out var pane) &&
            _lastPaneFocus.TryGetValue(kind, out var previous) && TryRestoreFocus(previous, pane))
        {
            SyncActiveFromViewport(kind);
            RoomTrail.RecordTrailPane(kind);
            return;
        }
        switch (kind) {
            case PaneKind.Terminal:
                if (_terminalViews is { } tv) tv.FocusFocused();
                else _activeTerminalTab?.View.FocusTerminal();
                SyncActiveFromViewport(kind);
                break;
            case PaneKind.Editor:
                if (_editorViews is { } ev) ev.FocusFocused();
                else _activeEditorTab?.Control.Focus();
                // ステージ再構築では表示中のビューポートと _activeEditorTab がずれることがある。
                // 共有ステータスバーや EditorSupport も、実際にフォーカスしたタブへ揃える。
                SyncActiveFromViewport(kind);
                break;
            case PaneKind.EditorSupport:
                _editorSupport.WebView.View?.Focus();
                break;
            case PaneKind.Browser:
                _activeBrowserTab?.View.Focus();
                break;
            case PaneKind.Git:
                // ペインの器ではなくコミット一覧へ落とす（そのまま j/k・Enter が効く）。
                PaneContent<GitSessionView>(GitSessionHost).FocusCommitList();
                break;
            case PaneKind.Diff:
                PaneContent<DiffSessionView>(DiffSessionHost).Focus();
                break;
            case PaneKind.Viewer:
                PaneContent<ViewerPaneView>(ViewerPaneHost).FocusActive();
                break;
            case PaneKind.Grabble:
                PaneContent<GrabblePaneView>(GrabblePaneHost).FocusPage();
                break;
        }
        RoomTrail.RecordTrailPane(kind);
    }

    private static bool TryRestoreFocus(WeakReference<IInputElement>? reference, DependencyObject owner)
        => PaneFocusElementResolver.TryRestoreFocus(reference, owner);

    private bool TryGetPaneRect(PaneKind kind, out Rect rect)
    {
        rect = default;
        if (!_paneElements.TryGetValue(kind, out var element)
            || !PaneFocusElementResolver.TryGetVisibleBounds(element, PaneHost, out var bounds))
            return false;
        rect = new Rect(bounds.X, bounds.Y, bounds.Width, bounds.Height);
        return true;
    }

    /// <summary>ワークスペース復元の最後に、見えている場所と内部の現在地を同じペインへ揃える。</summary>
    private void RestoreActivePane(WorkspaceSnapshot workspace) {
        var target = PaneFocusNavigationPolicy.ResolveRestorePane(
            workspace.ActivePane, pane => _paneElements.ContainsKey(pane) && IsPaneMaterialized(pane));
        if (target is { } pane)
            FocusPane(pane);
    }

    // ===== 焦点の印（アクセントを使う唯一の場所, 2026-12-23） =====

    private readonly PaneFocusMark _paneFocusMark = new();

    /// <summary>焦点の印を、いまの <see cref="_focusedRegion"/> の板へ載せる。サイドバーは上段・下段の
    /// どちらにキーボードの焦点があるかで決める。ペインを付け替えた直後（レイアウトの組み直し）は
    /// <paramref name="force"/> で載せ直す。</summary>
    private void UpdatePaneFocusMark(bool force = false) {
        FrameworkElement? target = null;
        if (_focusedRegionValue is { IsSidebar: true }) {
            target = SecondarySidebarHost.IsKeyboardFocusWithin ? SecondarySidebarHost
                : PrimarySidebarHost.Visibility == Visibility.Visible ? PrimarySidebarHost : null;
        } else if (_focusedRegionValue?.Pane is { } kind && _paneElements.TryGetValue(kind, out var pane)
                   && pane.Visibility == Visibility.Visible
                   // 袖に縮小で出ているペインの本体は、見えない置き場（StageSourceArea、不透明度 0）に居る。
                   // 印は窓の AdornerLayer に載るので置き場の不透明度が効かず、何も無い所に枠だけ浮く（2026-12-26）。
                   && !RoomBoard.IsInInvisibleHost(pane)) {
            target = pane;
        }
        _paneFocusMark.MoveTo(target, force);
    }
}
