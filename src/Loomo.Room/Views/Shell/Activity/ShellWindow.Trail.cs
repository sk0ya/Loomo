namespace sk0ya.Loomo.App.Views;

/// <summary>ShellWindow: 軌跡（§27・<see cref="RoomTrail"/>）を組み立てる。配置と行き先は下の <see cref="ITrailRoomView"/> の実装。</summary>
public partial class ShellWindow : ITrailRoomView {
    private RoomTrail? _roomTrailFeature;
    private RoomTrail RoomTrail => _roomTrailFeature ??= new RoomTrail(this, _git, _trailBar, TrailBookmarkMenuItem, TrailDateTimePopup, TrailScroll, TrailDots, _tabs, _vm, Palette, _editorSupport, this, this, this, this);
    private void OnTrailWheel(object sender, MouseWheelEventArgs e) => RoomTrail.OnTrailWheel(sender, e);
    private void OnTrailBackToLatest(object sender, RoutedEventArgs e) => RoomTrail.OnTrailBackToLatest(sender, e);
    private void OnTrailBackToLatestFromPopup(object sender, RoutedEventArgs e) => RoomTrail.OnTrailBackToLatestFromPopup(sender, e);
    private void OnTrailDaySummaryFromPopup(object sender, RoutedEventArgs e) => RoomTrail.OnTrailDaySummaryFromPopup(sender, e);
    private void OnTrailShowDaySummary(object sender, RoutedEventArgs e) => RoomTrail.OnTrailShowDaySummary(sender, e);
    private void OnTrailReshowAwaySummary(object sender, RoutedEventArgs e) => RoomTrail.OnTrailReshowAwaySummary(sender, e);
    private void OnTrailDateTimeClick(object sender, RoutedEventArgs e) => RoomTrail.OnTrailDateTimeClick(sender, e);
    private void OnTrailCalendarSelected(object? sender, SelectionChangedEventArgs e) => RoomTrail.OnTrailCalendarSelected(sender, e);
    private void OnTrailHourSelected(object sender, RoutedEventArgs e) => RoomTrail.OnTrailHourSelected(sender, e);
    private void OnTrailDateTimeLostFocus(object sender, KeyboardFocusChangedEventArgs e) => RoomTrail.OnTrailDateTimeLostFocus(sender, e);
    private void OnTrailContextMenuOpened(object sender, RoutedEventArgs e) => RoomTrail.OnTrailContextMenuOpened(sender, e);
    private void OnTrailBookmarkEntry(object sender, RoutedEventArgs e) => RoomTrail.OnTrailBookmarkEntry(sender, e);
    private void OnTrailShowBookmarks(object sender, RoutedEventArgs e) => RoomTrail.OnTrailShowBookmarks(sender, e);

    DisplayMode ITrailRoomView.CurrentDisplayMode => CurrentDisplayMode;
    PaneNodeSnapshot? ITrailRoomView.LayoutSnapshot => _root is null ? null : ToSnapshot(_root);
    string? ITrailRoomView.CurrentDockKey => CurrentDockKey();
    bool ITrailRoomView.HasPane(PaneKind kind) => _paneElements.ContainsKey(kind);
    void ITrailRoomView.ApplyLayout(PaneNodeSnapshot snapshot) {
        TileGroups.ForgetOutside();
        ApplyPaneLayout(snapshot);
    }
    TrailFilePosition? ITrailRoomView.ExcerptSourcePosition(EditorTab tab) => ExcerptTabs.ExcerptSourcePosition(tab);
    void ITrailRoomView.OpenPreview(EditorTab tab) => SupportPane.OpenEditorSupport(tab);
    void ITrailRoomView.NavigateBrowser(string url) => BrowserRoom.NavigateBrowser(url);
    void ITrailRoomView.ShowTrailDay() => Away.ShowTrailDay();
    void ITrailRoomView.ReshowAwaySummary() => Away.Reshow();
}
