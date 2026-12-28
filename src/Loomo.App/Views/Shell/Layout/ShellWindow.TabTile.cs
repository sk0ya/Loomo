namespace sk0ya.Loomo.App.Views;

/// <summary>ShellWindow: 選んだタブを並べる（タイル表示・§24.131）の部屋の側。手順は <see cref="TabTileFeature"/>、
/// 並び方とペインの置き方は <see cref="TabTilePlan"/>／<see cref="TilePanePlacement"/>。ここは実測の場所と、決まった並びの反映。</summary>
public partial class ShellWindow : ITabTileRoomView {
    /// <summary>まだ一度も描いていないペインの、見出しの高さの見積もり。</summary>
    private const double UnmeasuredHeader = 34;
    private TabTileFeature? _tabTile;
    private TabTileFeature TabTile {
        get {
            if (_tabTile is null) {
                var view = new TabTilePreviewView();
                TabTileHost.Children.Add(view);
                _tabTile = new TabTileFeature(this, view, () => _vm.Tabs.ClearSelection());
            }
            return _tabTile;
        }
    }

    private static PaneKind? PaneOfTab(TabEntryKind kind) => kind switch {
        TabEntryKind.Editor => PaneKind.Editor, TabEntryKind.Terminal => PaneKind.Terminal, TabEntryKind.Browser => PaneKind.Browser, _ => null
    };

    private void OnSidebarTabTileRequested(object? sender, IReadOnlyList<TabEntryViewModel> tabs) => StartTabTile(tabs);
    private void TileSelectedTabs() => StartTabTile(_vm.Tabs.SelectedTabs);
    private void StartTabTile(IReadOnlyList<TabEntryViewModel> tabs) {
        CaptureFocusReturnOrigin();
        TabTile.Start(tabs.Where(tab => PaneOfTab(tab.Kind) is not null)
            .Select(tab => new TabTileTab(tab.Id, PaneOfTab(tab.Kind)!.Value, tab.Title)).ToList());
    }

    private bool IsTabTiled(TabEntryViewModel tab)
        => PaneOfTab(tab.Kind) is { } pane && ViewsFor(pane) is { LeafCount: > 1 } views && views.IsShown(tab.Id);

    private void OnSidebarTabUntileRequested(object? sender, TabEntryViewModel tab) {
        if (PaneOfTab(tab.Kind) is { } pane)
            UntileTabs(pane, tab.Id);
    }

    private static readonly PaneKind[] TabPanes = [PaneKind.Terminal, PaneKind.Editor, PaneKind.Browser];
    /// <summary>パレットの「タイル表示をやめる」の対象：いま居るペイン、そこが 1 枚なら並べている最初のペイン。</summary>
    private PaneKind? TiledPane()
        => TabPanes.OrderByDescending(pane => pane == _focusedRegion?.Pane).Cast<PaneKind?>()
            .FirstOrDefault(pane => ViewsFor(pane!.Value) is { LeafCount: > 1 });
    private void UntileFocusedTabs() {
        if (TiledPane() is { } pane && ViewsFor(pane)?.FocusedTabId is { } id)
            UntileTabs(pane, id);
    }

    /// <summary>並べて映すのをやめ、<paramref name="id"/> だけをそのペインいっぱいに映す。ほかのタブは閉じない。</summary>
    private void UntileTabs(PaneKind pane, Guid id) {
        if (ViewsFor(pane) is not { LeafCount: > 1 } views || !views.MarkFocused(id))
            return;
        SyncActiveFromViewport(pane);
        views.CloseOthers();
        SaveActiveWorkspaceSnapshot();
    }

    // ===== ITabTileRoomView =====

    string? ITabTileRoomView.WhyUnavailable() => _paneFullscreen ? "全画面表示を終えてから並べてください（F11）" : null;

    IReadOnlyDictionary<PaneKind, Rect> ITabTileRoomView.ContentRects(TabTileChoice choice) {
        var panes = choice.Groups.Select(group => group.Pane).ToList();
        // もう見えている 1 枚の中を分けるだけなら、今の場所そのもの。
        if (panes.Count == 1 && ContentHostOf(panes[0]) is { IsVisible: true, ActualWidth: > 0 } shown && IsPaneMaterialized(panes[0]))
            return new Dictionary<PaneKind, Rect> { [panes[0]] = BoundsInTileHost(shown) };
        var rects = _dockActive ? DockRectsFor(choice) : TileRectsFor(choice);
        return rects.Where(entry => panes.Contains(entry.Pane)).ToDictionary(entry => entry.Pane, entry => WithoutHeader(entry.Pane, entry.Rect));
    }
    private IEnumerable<(PaneKind Pane, Rect Rect)> TileRectsFor(TabTileChoice choice) {
        CaptureLayoutSizes();   // 仕切りを動かした後の比率で
        return _root is { } root
            ? TilePanePlacement.RectsInTree(TilePanePlacement.InTree(root, choice), BoundsInTileHost(PaneHost), SplitterThickness)
            : [];
    }
    private IEnumerable<(PaneKind Pane, Rect Rect)> DockRectsFor(TabTileChoice choice) {
        var rects = MeasureDock(choice);
        return TilePanePlacement.InDock(choice, _dockMode.RegionOf).Select(entry => (entry.Pane, rects.Of(entry.Region)));
    }
    private DockTileRects MeasureDock(TabTileChoice choice)
        => TilePanePlacement.DockRects(choice, _dockMode.RegionOf, TabTileHost.RenderSize,
            _dockMode.RightPane is null ? 0 : DockRightColumn.ActualWidth, _dockMode.BottomPane is null ? 0 : DockBottomRow.ActualHeight,
            _dockMode.RightWidth, _dockMode.BottomHeight, DockSplitterThickness);

    private Grid? ContentHostOf(PaneKind pane) => pane switch {
        PaneKind.Editor => EditorContentHost, PaneKind.Terminal => TerminalContentHost, PaneKind.Browser => BrowserContentHost, _ => null
    };
    private Rect BoundsInTileHost(FrameworkElement element)
        => element.TransformToVisual(TabTileHost).TransformBounds(new Rect(element.RenderSize));
    /// <summary>ペインの場所から、タブの中身の場所（見出しやアウトラインを除く）。除く幅は今のペインの作りから測る。</summary>
    private Rect WithoutHeader(PaneKind pane, Rect rect) {
        var inset = new Thickness(0, UnmeasuredHeader, 0, 0);
        if (_paneElements.TryGetValue(pane, out var element) && ContentHostOf(pane) is { ActualWidth: > 0 } content
            && element.ActualWidth > 0 && element.IsAncestorOf(content)) {
            var inner = content.TransformToAncestor(element).TransformBounds(new Rect(content.RenderSize));
            inset = new Thickness(Math.Max(0, inner.Left), Math.Max(0, inner.Top),
                Math.Max(0, element.ActualWidth - inner.Right), Math.Max(0, element.ActualHeight - inner.Bottom));
        }
        return new Rect(rect.X + inset.Left, rect.Y + inset.Top,
            Math.Max(0, rect.Width - inset.Left - inset.Right), Math.Max(0, rect.Height - inset.Top - inset.Bottom));
    }

    bool ITabTileRoomView.Exists(TabTileTab tab) => tab.Pane switch {
        PaneKind.Editor => _editorTabs.Any(t => t.Id == tab.Id),
        PaneKind.Terminal => _terminalTabs.Any(t => t.Id == tab.Id),
        PaneKind.Browser => _browserTabs.Any(t => t.Id == tab.Id),
        _ => false,
    };

    void ITabTileRoomView.Apply(TabTileChoice choice, IReadOnlyList<TabTileTab> tabs) {
        var panes = choice.Groups.Select(group => group.Pane).ToList();
        FlushDeferredEditorActivation();   // 後回しにしていた前の分け方が、並べた後から戻ってこないように
        var alreadyShown = panes.Count == 1 && IsPaneMaterialized(panes[0]);
        if (_dockActive) {
            if (!alreadyShown) {
                var rects = MeasureDock(choice);
                DockMode.Arrange(TilePanePlacement.InDock(choice, _dockMode.RegionOf),
                    panes.Count > 1 && rects.Right.Width > 0 ? rects.Right.Width : null,
                    panes.Count > 1 && rects.Bottom.Height > 0 ? rects.Bottom.Height : null);
            }
        } else {
            var zoomInTheWay = _zoomedPane is { } zoomed && !(alreadyShown && zoomed == panes[0]);
            if (zoomInTheWay)
                _zoomedPane = null;
            if (!alreadyShown)
                Tiles.Transform(root => TilePanePlacement.InTree(root, choice));
            else if (zoomInTheWay)
                RebuildPaneLayout();
        }
        var ids = tabs.Select(tab => tab.Id).ToList();
        foreach (var group in choice.Groups)
            ViewsFor(group.Pane)?.Arrange(group.Inner, ids);
        foreach (var pane in Enumerable.Reverse(panes))   // 最後に焦点が残るのは 1 つ目
            SyncActiveFromViewport(pane);
        BrowserRoom.ScheduleBrowserRealize(_activeBrowserTab);
        FocusFirstTile();
        // 作りたてのエディタは Loaded で自分に焦点を取るので、全部が出来てから 1 つ目へ合わせ直す。
        Dispatcher.BeginInvoke(DispatcherPriority.Background, FocusFirstTile);
        SaveActiveWorkspaceSnapshot();

        void FocusFirstTile() {
            if (ViewsFor(panes[0]) is not { } views || !views.MarkFocused(ids[0]))
                return;
            _focusedRegion = PaneFocusTarget.Of(panes[0]);
            SyncActiveFromViewport(panes[0]);
            views.FocusFocused();
        }
    }

    void ITabTileRoomView.RestoreFocus() => RestoreFocusReturnOrigin();
}
