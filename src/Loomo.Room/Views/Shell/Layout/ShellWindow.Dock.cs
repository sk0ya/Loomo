namespace sk0ya.Loomo.App.Views;
/// <summary>ShellWindow: ドックモード（袖なし＝IDE 風ツールウィンドウ）。中央は<b>タイル配置のまま</b>で、
/// 下／右の領域へ割り当てたペインだけがタイルから抜け、右端の帯のアイコンで開閉する（アイコンがタブを兼ねる）。
/// <b>表示の差し替えだけ</b>で切替わり、レイアウトツリー（<c>_root</c>）には触れない——
/// 分割モードへ戻せば元のタイル配置・比率がそのまま戻る。状態は <see cref="DockLayoutCoordinator"/>。</summary>
public partial class ShellWindow : IDockRoomView {
    private readonly DockLayoutCoordinator _dockMode = new();
    private bool _dockActive => _dockMode.Active;
    /// <summary>右帯の列の幅。帯そのものは ActivityBar と同じ 48px（対になる帯なので幅を揃える）で、
    /// その左に板どうしと同じすき間（8px、XAML の DockBar の Margin）を含む。</summary>
    private const double DockBarWidth = 48 + 8;
    private const double DockSplitterThickness = 8;
    /// <summary>中央の枠の下限（XAML の既定値と揃える）。中央を畳むときだけ 0 に落として、
    /// 空いた場所を残った面へ渡す。</summary>
    private const double CenterMinWidth = 160;
    private const double CenterMinHeight = 80;
    private DockBarPresenter? _dockBarPresenter;
    private DockBarPresenter DockBarPresentation
        => _dockBarPresenter ??= new DockBarPresenter(
            _dockMode,
            new DockBarHosts(DockBarRightZone, DockBarCenterZone, DockBarBottomZone),
            this, IsPaneApplicable, ToggleDockPane, PlaceDockPane, DockPaneDrag.Hook,
            PaneActivityFailedBrush, PaneActivitySucceededBrush);
    private DockLayoutPresenter? _dockPresenter;
    private DockLayoutPresenter DockPresenter
        => _dockPresenter ??= new DockLayoutPresenter(
            _dockMode,
            _paneElements,
            new DockLayoutHosts(
                PaneHost, DockBottomHost, DockRightHost, DockBar,
                DockBarRightZone, DockBarCenterZone, DockBarBottomZone,
                CenterRow, DockBottomRow, DockBottomSplitterRow,
                CenterColumn, DockRightColumn, DockRightSplitterColumn, DockBarColumn,
                DockBottomSplitter, DockRightSplitter),
            DockBarPresentation.Badges, DockSplitterThickness, CenterMinWidth, CenterMinHeight);
    private DockPaneDragController? _dockPaneDrag;
    private DockPaneDragController DockPaneDrag
        => _dockPaneDrag ??= new DockPaneDragController(this, BeginDockPaneDrag);

    private void InitializeDock() {
        new DockSplitterController(
            _dockMode, DockBottomSplitter, DockRightSplitter, DockBottomRow, DockRightColumn,
            ApplyDockTracks, dragging => _paneSplitterDragging = dragging,
            () => SaveActiveWorkspaceSnapshot()).Attach();
        // 窓の大きさ・サイドバーの幅が変わるたびに、右／下の領域が取ってよい上限を測り直す。
        ShellLayout.SizeChanged += (_, _) => LimitDockTracksToWindow();
        SidebarContainer.SizeChanged += (_, _) => LimitDockTracksToWindow();
    }
    private void ApplyDockTracks() {
        DockPresenter.ApplyTracks();
        LimitDockTracksToWindow();
    }
    /// <summary>決めた幅／高さの右・下の領域を、いまの窓に収まる分で頭打ちにする（<see cref="DockTrackLimit"/>）。
    /// 枠の <c>MaxWidth</c>／<c>MaxHeight</c> で抑えるだけなので保存値は変わらず、窓を広げれば戻る。
    /// 「残り全部」の枠（中央を畳んで右が引き取った等）に上限を掛けると空きが出るので、固定のときだけ。</summary>
    private void LimitDockTracksToWindow() {
        static double Fixed(GridLength length, double actual) => length.IsAbsolute ? length.Value : actual;
        var rightMax = DockRightColumn.Width.IsAbsolute
            ? DockTrackLimit.Max(
                ShellLayout.ColumnDefinitions[1].ActualWidth,
                Fixed(SidebarColumn.Width, SidebarColumn.ActualWidth)
                    + Fixed(SidebarSplitterColumn.Width, SidebarSplitterColumn.ActualWidth)
                    + Fixed(WingSplitterColumn.Width, WingSplitterColumn.ActualWidth)
                    + WingColumn.ActualWidth
                    + Fixed(DockRightSplitterColumn.Width, DockRightSplitterColumn.ActualWidth)
                    + Fixed(DockBarColumn.Width, DockBarColumn.ActualWidth),
                CenterColumn.MinWidth)
            : double.PositiveInfinity;
        if (DockRightColumn.MaxWidth != rightMax)
            DockRightColumn.MaxWidth = rightMax;
        var bottomMax = DockBottomRow.Height.IsAbsolute
            ? DockTrackLimit.Max(
                ShellLayout.RowDefinitions[0].ActualHeight,
                Fixed(DockBottomSplitterRow.Height, DockBottomSplitterRow.ActualHeight),
                CenterRow.MinHeight)
            : double.PositiveInfinity;
        if (DockBottomRow.MaxHeight != bottomMax)
            DockBottomRow.MaxHeight = bottomMax;
    }

    // ===== モード出入り =====

    private void OnChooseDockMode(object sender, RoutedEventArgs e) {
        if (!_dockActive) {
            RoomTrail.BeginTrailLayoutChange();
            EnterDockMode();
        }
        RefreshOpenPaneMenu();
    }
    private DockModeController? _dockController;
    /// <summary>ドックの手順（<see cref="DockModeController"/>）。画面の操作は下の <see cref="IDockRoomView"/> の実装から。</summary>
    private DockModeController DockMode => _dockController ??= new DockModeController(_dockMode, this);
    private void EnterDockMode() => DockMode.Enter();
    private void ExitDockMode() => DockMode.Exit();
    private void ClearDockHosts() {
        DockPresenter.ClearHosts();
    }

    // ===== 復元・保存 =====

    private void PrepareDockSnapshot(bool dock, DockSnapshot? snapshot) => DockMode.PrepareRestore(dock, snapshot);
    private void CompleteDockSnapshotRestore() => DockMode.CompleteRestore();
    private DockSnapshot CaptureDockSnapshot() => _dockMode.CaptureSnapshot();

    // ===== 問い合わせ =====

    /// <summary>ビュー・スイッチャーとコマンドパレットに並べる面。ドック中は帯に出せる面だけ
    /// （Diff などドックに置かない面を並べると、押しても何も出ない行になる）。</summary>
    private IEnumerable<PaneKind> PaneOrderForMode()
        => DockLayoutCoordinator.PaneOrderForMode(StageModeCoordinator.StageOrder, _dockActive);
    /// <summary>ドックモードで、そのペインがいま見えているか。3領域とも「出ている1枚か」で決まる。</summary>
    private bool IsDockPaneShown(PaneKind kind) => _dockMode.IsOpen(kind);
    /// <summary>実体を作って動かしておくべきか（＝画面のどこかに出ている）。</summary>
    private bool IsPaneMaterialized(PaneKind kind)
        => _dockActive ? IsDockPaneShown(kind) : IsPaneVisible(kind);
    /// <summary>全画面・ズームのように「画面に出ている1枚」を要る操作の対象を、ドック中は
    /// <b>実際に出ている面</b>へ寄せる。畳んである面（閉じた中央を含む）を選ぶと、親も
    /// 表示も無い要素を全画面にしようとして落ちるだけなので、出ている面が1つも無ければ null。</summary>
    private PaneKind? DockShownPane(PaneKind? preferred)
        => _dockMode.ResolveShownPane(preferred);
    /// <summary>ペインを現在の親に据え置ける集合（袖＝分割、ドックの領域＝ドック）。
    /// 全画面（F11）中はどちらも畳んで対象1枚だけを出すので、据え置きは無し。</summary>
    private IReadOnlyCollection<PaneKind> PanesToKeepAttached()
        => _dockMode.PanesToKeepAttached(_paneFullscreen, WingKinds);
    /// <summary>軌跡の配置キーに混ぜるドックの状態（開いている面）。中央のタイルが同じでも
    /// 道具の開閉で見え方は変わるので、これを入れないとドック中の操作が軌跡に残らない。</summary>
    private string? CurrentDockKey()
        => _dockMode.LayoutKey();
    /// <summary>F11 の全画面へ入る前に、ドックの器だけ畳む（割り当てと開いている面は保つ）。</summary>
    private void CollapseDockForFullscreen() {
        if (_dockActive)
            ClearDockHosts();
    }
    /// <summary>全画面から戻ったら、畳んだ器を組み直す（開いていた面がそのまま戻る）。</summary>
    private void RestoreDockAfterFullscreen() {
        if (!_dockActive)
            return;
        DockBar.Visibility = Visibility.Visible;
        DockBarColumn.Width = new GridLength(DockBarWidth);
        RebuildDock();
    }

    // ===== 開閉 =====

    private void ToggleDockPane(PaneKind kind) => DockMode.Toggle(kind);
    /// <summary>そのペインをその領域の1枚として出す（中央・下・右で扱いは同じ）。焦点は呼び出し側が当てる。</summary>
    private void EnsureDockPaneShown(PaneKind kind) => DockMode.Open(kind, focus: false);
    private bool TryCloseDockPane(PaneKind kind) => DockMode.TryClose(kind);
    private void CycleDockCenter(int direction) => DockMode.CycleCenter(direction);
    private void PlaceDockPane(PaneKind kind, DockRegion region) => DockMode.Place(kind, region);

    // ===== ドックの画面の側（IDockRoomView） =====

    void IDockRoomView.BeginLayoutChange() => RoomTrail.BeginTrailLayoutChange();
    void IDockRoomView.Save() => SaveActiveWorkspaceSnapshot();
    void IDockRoomView.Focus(PaneKind kind) => FocusPane(kind);
    PaneKind? IDockRoomView.FocusedPane => _focusedRegion?.Pane;
    void IDockRoomView.ForgetFocus() => _focusedRegion = null;
    void IDockRoomView.RebuildDock() => RebuildDock();
    void IDockRoomView.RebuildTiles() => RebuildPaneLayout();
    void IDockRoomView.ShowDockBar(bool shown) {
        DockBar.Visibility = shown ? Visibility.Visible : Visibility.Collapsed;
        if (shown)
            DockBarColumn.Width = new GridLength(DockBarWidth);
    }
    void IDockRoomView.ClearDockHosts() => ClearDockHosts();
    void IDockRoomView.CollapseWings() => CollapseWingsForFullscreen();
    void IDockRoomView.ClearZoom() => _zoomedPane = null;
    void IDockRoomView.UpdateModeButtons() => UpdateModeButtons();
    void IDockRoomView.MarkSeen(PaneKind kind) => PaneActivity.MarkSeen(kind);
    void IDockRoomView.RefreshEditorSupport() => SupportPane.InvalidateEditorSupport();
    bool IDockRoomView.IsApplicable(PaneKind kind) => IsPaneApplicable(kind);

    // ===== 組み立て =====

    private void RebuildDock() {
        if (!_dockActive)
            return;
        PaneLayoutDebugLog.Time("RebuildDock", RebuildDockCore);
        SupportPane.UpdateEditorSupportFileWatch();   // 見え方が変わった＝自動リロード監視の張り替え時（§24.8）
        SupportPane.SyncEditorSupportRenderability(); // 同じ理由で、描けずに持ち越した要求を拾い直す時でもある
    }
    private void RebuildDockCore() {
        _dockMode.EnsureCenterPane(IsPaneApplicable);
        DockPresenter.ApplyCenter(_paneFullscreen, _zoomedPane);
        DockPresenter.ApplyRegion(DockRegion.Bottom, _paneFullscreen);
        DockPresenter.ApplyRegion(DockRegion.Right, _paneFullscreen);
        ApplyDockTracks();
        // 帯の印だけでなくヘッダー（モード名・中央の面）も合わせる。
        // UpdatePaneToggleStates が中で RebuildDockBar を呼ぶので、帯はここで二度組まない。
        UpdatePaneToggleStates();
        BrowserRoom.ScheduleBrowserRealize(_activeBrowserTab);
        ResumeDeferredEditorActivation();
    }
    /// <summary>右帯は「上＝中央（タイル）／真ん中＝右の領域／下＝下の領域」の3区画。
    /// アイコンの居る位置がそのまま「画面のどこに出るか」を表すので、中央の面もここに並べる
    /// （並べないと、タイルへ戻した面をドラッグで動かす取っ手が無くなる）。</summary>
    private void RebuildDockBar() {
        foreach (var kind in DockBarPresentation.Rebuild())
            UpdatePaneActivityBadge(kind);
    }

    // ===== ドラッグで割り当てを変える =====

    /// <summary>ドックの割り当てを変えるドラッグを始める。タイルの2D並べ替え（<c>BeginPaneDrag</c>）とは
    /// 別物で、行き先は帯の3区画と、画面の実際の領域（中央・右・下）。</summary>
    private void BeginDockPaneDrag(DependencyObject source, PaneKind kind) {
        if (!_dockActive)
            return;
        PaneLayoutDebugLog.Log($"[dockdrag] begin {kind}");
        // ヘッダーを押して数ピクセル動いただけのドラッグを、面そのものの上へ落とさない（DockDragOriginGuard）。
        _dockDragOrigin = new DockDragOriginGuard(IsOverPane(kind));
        DockDropPreview.Background = TranslucentAccent(0.25);   // テーマ切替に追随するよう毎回作る
        DockDrop? drop = null;
        var icon = new System.Windows.Shapes.Path {
            Data = TryFindResource($"PaneIcon.{kind}") as Geometry,
            Width = 18, Height = 18, Stretch = Stretch.Uniform, StrokeThickness = 1.2,   // 帯のアイコン（DockBarViewBuilder）と同じ
            Stroke = (Brush)FindResource("Fg"),
        };
        RoomDrag.Begin(icon,
            follow: () => (drop = ResolveDockDrop(kind)) is not null,
            end: commit => {
                HideDockDropMarks();
                if (!commit || drop is not { } target)
                    return;
                PaneLayoutDebugLog.Log($"[dockdrag] drop {kind} → {target}");
                if (target.OnBar)
                    DockMode.PlaceBefore(kind, target.Region, target.Before);
                else
                    PlaceDockPane(kind, target.Region);
            });
    }
    /// <summary>ドックの落とし先。帯の上（<paramref name="OnBar"/>）なら <paramref name="Before"/> の前（null は末尾）へ入る。</summary>
    private readonly record struct DockDrop(DockRegion Region, bool OnBar, PaneKind? Before);

    /// <summary>マウスの下の落とし先を決め、その印を出す。帯の上は区画の中の位置まで決まる（同じ区画なら並べ替え）。
    /// 画面の上は領域だけで、今いる領域へ落としても何も起きないので受けない。</summary>
    private DockDrop? ResolveDockDrop(PaneKind kind) {
        HideDockDropMarks();
        if (IsMouseWithin(DockBar))
            return ResolveDockBarDrop(kind);
        // 全画面（F11）中は領域が1枚しか無いので、画面の上へは落とせない。
        // 掴んだ面の上からまだ出ていない間も受けない（押しただけの手ぶれで面が動かないように）。
        if (_paneFullscreen || _dockDragOrigin is not { } origin || !IsMouseWithin(DockDropOverlay)
            || !origin.Allows(IsOverPane(kind)) || ResolveDockOverlayZone() is not { } target
            || !DockLayoutPresentation.CanDrop(_dockMode, kind, target.Region))
            return null;
        Canvas.SetLeft(DockDropPreview, target.Preview.X);
        Canvas.SetTop(DockDropPreview, target.Preview.Y);
        DockDropPreview.Width = target.Preview.Width;
        DockDropPreview.Height = target.Preview.Height;
        DockDropPreview.Visibility = Visibility.Visible;
        return new DockDrop(target.Region, OnBar: false, Before: null);
    }
    /// <summary>帯の上の落とし先。区画は縦にいちばん近いもの（区画の外のすき間で離しても、狙った端に入る）。</summary>
    private DockDrop? ResolveDockBarDrop(PaneKind kind) {
        var zone = DockBarZones.MinBy(z => {
            var at = Mouse.GetPosition(z).Y;
            return Math.Max(0, Math.Max(-at, at - z.ActualHeight));
        })!;
        if (DockZoneRegion(zone) is not { } region)
            return null;
        if (_dockMode.RegionOf(kind) != region)
            zone.Background = (Brush)FindResource("SelectionBg");
        // 帯のアイコンは、この並びのとおりに組んである（DockBarPresenter.FillZone）。
        var panes = _dockMode.PanesIn(region).Where(IsPaneApplicable).ToList();
        if (panes.Count == 0 || panes.Count != zone.Children.Count)
            return new DockDrop(region, OnBar: true, Before: null);
        var y = Mouse.GetPosition(zone).Y;
        var index = 0;
        var markY = 0.0;
        foreach (FrameworkElement button in zone.Children) {
            var top = button.TranslatePoint(new Point(), zone).Y;
            if (y < top + button.ActualHeight / 2)
                break;
            index++;
            markY = top + button.ActualHeight;
        }
        var mark = zone.TranslatePoint(new Point(6, markY - 1), ShellLayout);
        Canvas.SetLeft(DockInsertMark, mark.X);
        Canvas.SetTop(DockInsertMark, mark.Y);
        DockInsertMark.Width = Math.Max(0, zone.ActualWidth - 12);
        DockInsertMark.Visibility = Visibility.Visible;
        // 自分の直前は「いまと同じ場所」。次の面の前と読み替えて、並びを変えない。
        if (index < panes.Count && panes[index] == kind)
            index++;
        return new DockDrop(region, OnBar: true, Before: index < panes.Count ? panes[index] : null);
    }
    private Panel[] DockBarZones => [DockBarRightZone, DockBarCenterZone, DockBarBottomZone];
    private void HideDockDropMarks() {
        DockDropPreview.Visibility = Visibility.Collapsed;
        DockInsertMark.Visibility = Visibility.Collapsed;
        foreach (var zone in DockBarZones)
            zone.Background = Brushes.Transparent;
    }
    private DockDragOriginGuard? _dockDragOrigin;
    /// <summary>マウスが、運んでいる面そのものの上か（その面が画面に出ていなければ false）。</summary>
    private bool IsOverPane(PaneKind kind)
        => _paneElements.TryGetValue(kind, out var element) && element.IsVisible && IsMouseWithin(element);
    /// <summary>受け皿の上のどこへ落とすか。右・下の領域は開いていればその大きさ、閉じていれば器の端の帯。</summary>
    private (DockRegion Region, Rect Preview)? ResolveDockOverlayZone() {
        static double Shown(FrameworkElement host, Func<FrameworkElement, double> size)
            => host.Visibility == Visibility.Visible ? size(host) : 0;
        var rightWidth = Shown(DockRightHost, h => h.ActualWidth);
        var bottomHeight = Shown(DockBottomHost, h => h.ActualHeight);
        if (bottomHeight > 0)
            bottomHeight += DockBottomSplitterRow.ActualHeight;
        if (rightWidth > 0)
            rightWidth += DockRightSplitterColumn.ActualWidth;
        return DockDropZones.Resolve(
            new Size(DockDropOverlay.ActualWidth, DockDropOverlay.ActualHeight),
            rightWidth, bottomHeight, Mouse.GetPosition(DockDropOverlay));
    }
    /// <summary>受け皿の塗り（アクセント色を薄めたもの）。</summary>
    private Brush TranslucentAccent(double opacity) {
        var accent = (Brush)FindResource("Accent");
        var brush = accent.CloneCurrentValue();
        brush.Opacity = opacity;
        brush.Freeze();
        return brush;
    }
    private static DockRegion? DockZoneRegion(object sender)
        => sender is FrameworkElement { Tag: string tag }
            ? DockLayoutPresentation.ParseRegion(tag)
            : null;
    /// <summary>「どこに置くか」の共通メニュー。帯のアイコンとビュー・スイッチャーの行の
    /// 両方が使う（中央へ移した面は帯から消えるので、戻す口が一覧側にも要る）。</summary>
    private ContextMenu BuildDockPlacementMenu(PaneKind kind, bool openLeftOfCursor = false) {
        return DockBarPresentation.BuildPlacementMenu(kind, openLeftOfCursor);
    }
    /// <summary>帯のアイコンの活動の点（袖のバッジ相当）。色は袖と同じ意味で、
    /// 実行中＝アクセント／失敗＝赤／完了＝緑。</summary>
    private void UpdateDockBarBadge(PaneKind kind, PaneActivityKind activity) {
        _dockBarPresenter?.UpdateBadge(kind, activity);
    }
}
