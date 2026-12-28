namespace sk0ya.Loomo.App.Views;
/// <summary>ShellWindow: ペインレイアウト（2D並べ替え・ドラッグ移動・ズーム・表示切替・スナップショット適用）</summary>
public partial class ShellWindow {
    private const double SplitterThickness = 8;   // 板どうしのすき間（2026-12-23 に 6→8→12→8：板の縁が付いたので 12 は広すぎた）
    private bool _paneSplitterDragging;
    private void InitializePanes() {
        _paneElements[PaneKind.Terminal] = TerminalPane;
        _paneElements[PaneKind.Editor] = EditorPane;
        _paneElements[PaneKind.EditorSupport] = EditorSupportPane;
        _paneElements[PaneKind.Browser] = BrowserPane;
        _paneElements[PaneKind.Git] = GitPane;
        _paneElements[PaneKind.Diff] = DiffPane;
        _paneElements[PaneKind.Search] = SearchPane;
        _paneElements[PaneKind.Files] = FilesPane;
        _paneElements[PaneKind.Harness] = HarnessPane;
        _paneElements[PaneKind.TerminalSupport] = TerminalSupportPane;
        _paneElements[PaneKind.BrowserSupport] = BrowserSupportPane;
        _paneElements[PaneKind.Viewer] = ViewerPane;
        _paneElements[PaneKind.Grabble] = GrabblePane;
        // 板の見え方（角丸・縁）。サイドバーの区画も同じ板。
        foreach (var board in _paneElements.Values) RoomBoard.Attach(board);
        RoomBoard.Attach(PrimarySidebarHost);
        RoomBoard.Attach(SecondarySidebarHost);
        _editorViews = new PaneSplitView( EditorContentHost, id => _editorTabs.FirstOrDefault(t => t.Id == id)?.Control, () => _editorTabs.Where(t => t.IsRealized).Select(t => (FrameworkElement)t.Control), () => (Brush)FindResource("Border"), () => (Brush)FindResource("Accent"), el => el.Focus(), () => SaveActiveWorkspaceSnapshot());
        EditorOutline.InitializeEditorOutline();
        _terminalViews = new PaneSplitView( TerminalContentHost, id => _terminalTabs.FirstOrDefault(t => t.Id == id)?.View, () => _terminalTabs.Select(t => (FrameworkElement)t.View), () => (Brush)FindResource("Border"), () => (Brush)FindResource("Accent"), el => { if (el is TerminalTabView tv) tv.FocusTerminal(); else el.Focus(); }, () => SaveActiveWorkspaceSnapshot());
        _terminalViews.Rebuilt += () => PaneActivity.MarkShownTabsSeen();   // 見えたタブの「終わった（未読）」を流す（§38.10）
    }
    private void ApplyDefaultLayout() {
        _zoomedPane = null;
        _root = PaneLayoutTree.CreateDefault();
        RebuildPaneLayout();
    }
    private IEnumerable<PaneLeaf> AllLeaves(PaneNode? node = null) => _paneLayout.Leaves(node);
    private PaneLeaf? FindLeaf(PaneKind kind) => _paneLayout.Find(kind);
    private PaneSplit? FindParent(PaneNode target, PaneNode? current = null)
        => _paneLayout.FindParent(target, current);
    private void RebuildPaneLayout() {
        PaneLayoutDebugLog.Time("RebuildPaneLayout", RebuildPaneLayoutCore);
        SupportPane.UpdateEditorSupportFileWatch();   // ペインの見え方が変わった＝自動リロード監視の張り替え時（§24.8）
        SupportPane.SyncEditorSupportRenderability(); // 同じ理由で、描けずに持ち越した要求を拾い直す時でもある
        // ペインを付け替えたので、焦点の印も載せ直す（付け替え直後は Loaded 前のことがあるので後回し）。
        Dispatcher.BeginInvoke(() => UpdatePaneFocusMark(force: true), System.Windows.Threading.DispatcherPriority.Loaded);
    }
    private void RebuildPaneLayoutCore() {
        PaneLayoutDebugLog.Log("RebuildPaneLayout()", withCaller: true);
        // ドックは中央も「1枚」。タイルの木（_root）は触らないまま、中央にその1枚を立てる
        // （分割へ戻せば元の配置・比率がそのまま戻る）。
        if (_dockActive) {
            DetachPaneElementsExcept(PanesToKeepAttached());
            RebuildDockCore();
            return;
        }
        CaptureLayoutSizes();
        PaneHost.Children.Clear();
        PaneHost.RowDefinitions.Clear();
        PaneHost.ColumnDefinitions.Clear();
        _root = Normalize(_root);
        if (_root is null) {
            ApplyDefaultLayout();
            return;
        }
        foreach (var leaf in AllLeaves())
            if (!leaf.Hidden)
                _enabledSessions.Add(leaf.Kind);
        UpdatePaneToggleStates();
        if (_zoomedPane is { } zoom && !_paneFullscreen
            && !(FindLeaf(zoom) is { Hidden: false } && _paneElements.ContainsKey(zoom)))
            _zoomedPane = null; // 対象が隠れた/消えていたらズーム解除して通常描画へ
        // 袖ミニチュアに据え置くペインは親から外さない（付け替え自体が高いため）。
        // ここで確定した _root / _zoomedPane から袖の顔ぶれが決まる。
        PaneLayoutDebugLog.Time("  detach panes", () => DetachPaneElementsExcept(PanesToKeepAttached()));
        if (_zoomedPane is { } zoomed && _paneElements.TryGetValue(zoomed, out var zoomElement)) {
            zoomElement.Visibility = Visibility.Visible;
            PaneHost.Children.Add(zoomElement);
            BrowserRoom.ScheduleBrowserRealize(_activeBrowserTab);
            ResumeDeferredEditorActivation();
            ScheduleLayoutWings();
            return;
        }
        var border = (Brush)FindResource("Border");
        var visual = BuildNode(_root, border);
        if (visual is null) {
            ApplyDefaultLayout();
            return;
        }
        PaneHost.Children.Add(visual);
        BrowserRoom.ScheduleBrowserRealize(_activeBrowserTab);
        ResumeDeferredEditorActivation();
        ScheduleLayoutWings();
    }
    private FrameworkElement? BuildNode(PaneNode node, Brush border) {
        if (node is PaneLeaf leaf) {
            if (leaf.Hidden)
                return null;
            var element = _paneElements[leaf.Kind];
            element.Visibility = Visibility.Visible;
            return element;
        }
        var split = (PaneSplit)node;
        split.Host = null;
        foreach (var c in split.Children)
            c.TrackIndex = -1;
        var visibleChildren = split.Children.Where(IsNodeVisible).ToList();
        if (visibleChildren.Count == 0)
            return null;
        if (visibleChildren.Count == 1)
            return BuildNode(visibleChildren[0], border);
        var grid = new Grid();
        split.Host = grid;
        var cols = split.Orientation == SplitKind.Columns;
        var min = cols ? 160.0 : 100.0;
        for (var i = 0; i < visibleChildren.Count; i++) {
            if (i > 0) {
                AddTrack(grid, cols, new GridLength(SplitterThickness));
                var splitter = NewSplitter(cols, border, split);
                SetTrack(splitter, cols, i * 2 - 1);
                grid.Children.Add(splitter);
            }
            var child = visibleChildren[i];
            AddTrack(grid, cols, new GridLength(child.Weight <= 0 ? 1 : child.Weight, GridUnitType.Star), min);
            child.TrackIndex = i * 2;
            var visual = BuildNode(child, border);
            SetTrack(visual!, cols, i * 2);
            grid.Children.Add(visual);
        }
        return grid;
    }
    private static bool IsNodeVisible(PaneNode node) => PaneLayoutTree.IsNodeVisible(node);
    private static void AddTrack(Grid grid, bool cols, GridLength length, double min = 0) {
        if (cols)
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = length, MinWidth = min });
        else
            grid.RowDefinitions.Add(new RowDefinition { Height = length, MinHeight = min });
    }
    private static void SetTrack(UIElement element, bool cols, int index) {
        if (cols)
            Grid.SetColumn(element, index);
        else
            Grid.SetRow(element, index);
    }
    private GridSplitter NewSplitter(bool cols, Brush border, PaneSplit split) {
        // 見え方は Controls.xaml の RoomColumnSplitter / RoomRowSplitter：普段は透明で、板（ペイン）どうしの
        // すき間＝地の色がそのまま区切りに見える（板の角丸と縁は RoomBoard）。乗せた・掴んだときだけ中央に線が出る。
        var splitter = new GridSplitter {
            Style = (Style)FindResource(cols ? "RoomColumnSplitter" : "RoomRowSplitter"),
            Width = cols ? SplitterThickness : double.NaN, Height = cols ? double.NaN : SplitterThickness, ToolTip = "ドラッグでリサイズ／ダブルクリックで均等化"
        };
        splitter.DragStarted += (_, _) => {
            RoomTrail.BeginTrailLayoutChange();
            _paneSplitterDragging = true;
        };
        splitter.DragCompleted += (_, _) => {
            _paneSplitterDragging = false;
            PaneLayoutDebugLog.Log($"tile splitter DragCompleted cols={cols} splitWeights=[{string.Join(",", split.Children.Select(c => c.Weight.ToString("0.#")))}]");
            CaptureLayoutSizes();
            PaneLayoutDebugLog.Log($"  after CaptureLayoutSizes splitWeights=[{string.Join(",", split.Children.Select(c => c.Weight.ToString("0.#")))}]");
            MarkLayoutDirty();
            SaveActiveWorkspaceSnapshot();
            ScheduleLayoutWings();
        };
        splitter.MouseDoubleClick += (_, e) => { EqualizeSiblings(split); e.Handled = true; };
        return splitter;
    }
    private void EqualizeSiblings(PaneSplit split) {
        RoomTrail.BeginTrailLayoutChange();
        foreach (var child in split.Children)
            child.Weight = 1;
        MarkLayoutDirty();
        RebuildPaneLayout();
        SaveActiveWorkspaceSnapshot();
    }
    private void MarkLayoutDirty() => Tiles.MarkDirty();
    private void ToggleZoom() {
        if (_zoomedPane is not null) {
            ZoomPane(null);
            return;
        }
        var target = _focusedRegion?.Pane ?? AllLeaves().FirstOrDefault(l => !l.Hidden)?.Kind;
        if (target is { } kind)
            ZoomPane(kind);
    }
    private void ToggleZoomFor(PaneKind kind) => ZoomPane(_zoomedPane == kind ? null : kind);
    private void HideFocusedRegion() {
        if (_focusedRegion is { IsSidebar: true }) {
            // サイドバーは上段・中段の2区画。「いま居る領域を畳む」なら列ごと畳む。
            _vm.IsSidebarVisible = false;
            _vm.IsSecondarySidebarVisible = false;
            return;
        }
        // ドックでは「タイルからしまう」ではなく、いま居る領域を畳む（中央も同じ）。
        // ここで SetPaneVisible に流すと、見えているのは中央なのに畳まれるのは
        // 裏のタイルの木のほうで、押しても何も起きない操作になる。
        if (_dockActive) {
            if (DockShownPane(_focusedRegion?.Pane) is { } docked)
                TryCloseDockPane(docked);
            return;
        }
        var target = _focusedRegion?.Pane ?? AllLeaves().FirstOrDefault(l => !l.Hidden)?.Kind;
        if (target is { } kind)
            SetPaneVisible(kind, false);
    }
    private void ZoomPane(PaneKind? kind) {
        // ドックにズームは無い（中央は元から1枚で、大きく見せるのは F11 の仕事）。ここで
        // _zoomedPane を立てると、画面は何も変わらないのに分割へ戻った瞬間その1枚だけが
        // 描かれ、タイル配置が壊れたように見える——入口（EnterDockMode）で消すだけでは足りない。
        if (_dockActive)
            return;
        if (kind is { } k && (!IsPaneVisible(k) || VisibleLeafCount() <= 1))
            return; // 1枚だけ、または隠れているペインはズームしない
        if (_zoomedPane is null && kind is not null)
            CaptureLayoutSizes();
        _zoomedPane = kind;
        RebuildPaneLayout();
        if (kind is { } focus)
            FocusPane(focus);
        else if (_focusedRegion?.Pane is { } prev)
            FocusPane(prev);
    }
    private void CaptureLayoutSizes() => PaneLayoutSizeCapture.Capture(_root);
    private void ApplyPaneLayout(PaneNodeSnapshot? snapshot) {
        _zoomedPane = null;
        var built = snapshot is null ? null : BuildFromSnapshot(snapshot, new HashSet<PaneKind>());
        if (built is not null && AllLeaves(built).Any()) {
            _root = built;
            RebuildPaneLayout();
        } else {
            ApplyDefaultLayout();
        }
    }
    private PaneNode? BuildFromSnapshot(PaneNodeSnapshot snap, HashSet<PaneKind> seen)
        => PaneLayoutTree.BuildFromSnapshot(snap, seen, _paneElements.ContainsKey);
    private static PaneNodeSnapshot ToSnapshot(PaneNode node) => PaneLayoutTree.ToSnapshot(node);
    private static PaneNode? Normalize(PaneNode? node) => PaneLayoutTree.Normalize(node);
}
