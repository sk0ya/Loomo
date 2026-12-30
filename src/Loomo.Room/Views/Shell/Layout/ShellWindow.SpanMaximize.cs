namespace sk0ya.Loomo.App.Views;
/// <summary>ShellWindow: 横に並んだモニタぜんぶへの最大化のとき、ペインをモニタごとの列へ分けて継ぎ目をまたがないようにする。窓を広げるのは箱（<see cref="IBoxedRoomView.ApplySpan"/>）。</summary>
public partial class ShellWindow {
    private bool _isSpanMaximized { get => _paneLayout.IsSpanMaximized; set => _paneLayout.IsSpanMaximized = value; }
    private PaneNode? _spanSavedRoot { get => _paneLayout.SpanSavedRoot; set => _paneLayout.SpanSavedRoot = value; }
    private void ApplySpanPaneLayout(IReadOnlyList<ScreenRect> areas, ScreenRect span) {
        _spanSavedRoot = null;
        if (areas.Count < 2 || _zoomedPane is not null)
            return;
        var visible = AllLeaves().Where(l => !l.Hidden).ToList();
        if (visible.Count < 2)
            return;
        var hostWidth = PaneHost.ActualWidth;
        var hostHeight = PaneHost.ActualHeight;
        if (hostWidth <= 0 || hostHeight <= 0)
            return;
        CaptureLayoutSizes();
        var hiddenLeaves = AllLeaves().Where(l => l.Hidden).ToList();
        _spanSavedRoot = _root is null ? null : BuildFromSnapshot(ToSnapshot(_root), new HashSet<PaneKind>());
        var infos = visible.Select(leaf => {
            if (TryGetPaneRect(leaf.Kind, out var r))
                return new SpanPanePosition(leaf.Kind, (r.X + r.Width / 2) / hostWidth,
                    (r.Y + r.Height / 2) / hostHeight, Math.Max(r.Height, 1.0));
            return new SpanPanePosition(leaf.Kind, 0.5, 0.5, 1.0);
        }).ToList();
        var dpi = VisualTreeHelper.GetDpi(this);
        var hostLeft = PaneHost.TransformToVisual(this).Transform(new Point(0, 0)).X * dpi.DpiScaleX;
        var hostRightGap = ActualWidth * dpi.DpiScaleX - hostLeft - hostWidth * dpi.DpiScaleX;
        var columns = SpanPaneLayoutPolicy.Plan(
            infos,
            hiddenLeaves.Select(leaf => leaf.Kind).ToList(),
            areas.Select(area => new SpanPaneArea(area.Left, area.Right)).ToList(),
            span.Left,
            span.Right - span.Left,
            hostLeft,
            hostRightGap);
        if (columns.Count < 2) {
            _spanSavedRoot = null; // 列分割が成立しないなら現状のまま
            return;
        }
        var leavesByKind = AllLeaves().ToDictionary(leaf => leaf.Kind);
        var root = SpanPaneLayoutPolicy.BuildTree(columns, leavesByKind);
        _zoomedPane = null;
        _root = root;
        RebuildPaneLayout();
    }
    private void ReapplySpanPaneLayout() {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero || MonitorAreas.Of(hwnd) is not { } current)
            return;
        var areas = MonitorAreas.SideBySide(current);
        PaneHost.UpdateLayout();
        ApplySpanPaneLayout(areas, SpanLayoutPlanner.MaximizeRect(current, areas));
    }
    private void ExitSpanState() {
        _isSpanMaximized = false;
        if (_spanSavedRoot is { } saved) {
            _spanSavedRoot = null;
            _zoomedPane = null;
            _root = saved;
            RebuildPaneLayout();
            SaveActiveWorkspaceSnapshot();
        }
    }
}
