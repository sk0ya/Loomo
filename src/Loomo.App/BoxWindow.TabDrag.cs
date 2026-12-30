using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using sk0ya.Loomo.App.Detach;
using sk0ya.Loomo.App.Layout;
using sk0ya.Loomo.App.Services;
using static sk0ya.Loomo.App.Views.WindowNative;

namespace sk0ya.Loomo.App.Views;

/// <summary>BoxWindow: 帯のタブのドラッグ。帯の中ではその場で並び替わり、部屋の左右へ落とすと並び、窓の外なら別の窓になり、別の
/// Loomo の上ならそこへ移る（決まりは <see cref="BoxTabDrop"/>）。部屋はよそのプロセスの窓なので OLE のドラッグは使わず、
/// 離すまでこの窓がマウスを捕まえておく。Esc で取りやめる。</summary>
internal sealed partial class BoxWindow
{
    private BoxRoom? _pressed, _dragged;
    private Point _pressedAt;
    private int _draggedFrom;
    private BoxTabDropKind _drop;
    private int _dropBox;
    private TabDragGhost? _ghost;
    private Window? _zone;
    private Dictionary<int, int?> _boxOf = [];
    private int[] _otherBoxes = [];

    private void OnTabPressed(object sender, MouseButtonEventArgs e)
    {
        // × の上から始まる動きはドラッグにしない。
        for (var at = e.OriginalSource as DependencyObject; at is not null && at != sender; at = VisualTreeHelper.GetParent(at))
            if (at is FrameworkElement { Name: "Close" })
                return;
        (_pressed, _pressedAt) = (RoomOf(sender), e.GetPosition(this));
    }

    protected override void OnPreviewMouseMove(MouseEventArgs e)
    {
        base.OnPreviewMouseMove(e);
        if (_dragged is not null)
        {
            FollowTab(e);
            e.Handled = true;
        }
        else if (_pressed is { } room && e.LeftButton == MouseButtonState.Pressed)
        {
            var moved = e.GetPosition(this) - _pressedAt;
            if (Math.Abs(moved.X) < SystemParameters.MinimumHorizontalDragDistance * 2 && Math.Abs(moved.Y) < SystemParameters.MinimumVerticalDragDistance * 2)
                return;
            _pressed = null;
            (_dragged, _draggedFrom, _drop) = (room, _box.Rooms.IndexOf(room), BoxTabDropKind.Reorder);
            _otherBoxes = BoxNeighbours.All().Select(b => b.ProcessId).ToArray();
            _boxOf = [];
            CaptureMouse();   // ボタンが放すので、離しても Click（選ぶ・一覧を開く）にはならない
            FollowTab(e);
            e.Handled = true;
        }
        else
            _pressed = null;
    }

    private void FollowTab(MouseEventArgs e)
    {
        if (_dragged is not { } room || !GetCursorPos(out var cursor))
            return;
        if (!_box.Rooms.Contains(room))
        {
            EndTabDrag();   // 運んでいる間に部屋が終わった
            return;
        }
        var body = RectOf(Body);
        var split = body.Left + (int)((body.Right - body.Left) * _box.Ratio);
        var kind = BoxTabDrop.Decide(cursor.X, cursor.Y, RectOf(Bar), body, split, _box.Rooms.Count, () =>
        {
            _dropBox = OtherBoxAt(cursor.X, cursor.Y) ?? 0;
            return _dropBox != 0;
        });
        _drop = kind;
        if (kind == BoxTabDropKind.Reorder)
            _box.MoveTab(room, TabIndexAt(room, e.GetPosition(Tabs).X));

        ShowZone(kind switch
        {
            BoxTabDropKind.TileLeft => body with { Right = split },
            BoxTabDropKind.TileRight => body with { Left = split },
            _ => null,
        });
        if (kind == BoxTabDropKind.Reorder)
        {
            _ghost?.Dispose();
            _ghost = null;
        }
        else
        {
            _ghost ??= TabDragGhost.Show(this, room.Label, null);   // 色の窓より後に出して、その上に見せる
            _ghost.Say(BoxTabDrop.Hint(kind));
        }
    }

    /// <summary>ほかのタブのうち、中央がカーソルより左にあるものの数＝入る位置。</summary>
    private int TabIndexAt(BoxRoom dragged, double x)
        => _box.Rooms.Count(r => r != dragged && Tabs.ItemContainerGenerator.ContainerFromItem(r) is FrameworkElement tab
            && tab.TranslatePoint(new Point(tab.ActualWidth / 2, 0), Tabs).X < x);

    private int? OtherBoxAt(int x, int y)
    {
        if (_otherBoxes.Length == 0)
            return null;
        var process = BoxNative.ProcessAt(x, y);
        if (!_boxOf.TryGetValue(process, out var box))
            _boxOf[process] = box = BoxNeighbours.BoxOf(process, _otherBoxes);
        return box;
    }

    private static ScreenRect RectOf(FrameworkElement element)
    {
        var a = element.PointToScreen(new Point());
        var b = element.PointToScreen(new Point(element.ActualWidth, element.ActualHeight));
        return new ScreenRect((int)a.X, (int)a.Y, (int)b.X, (int)b.Y);
    }

    /// <summary>並ぶ場所に色を付ける。部屋はよその窓なので、その上に小さな窓を重ねる。</summary>
    private void ShowZone(ScreenRect? at)
    {
        if (at is not { } rect)
        {
            _zone?.Hide();
            return;
        }
        if (_zone is null)
        {
            var fill = new Border { BorderThickness = new Thickness(2), Opacity = 0.35 };
            fill.SetResourceReference(Border.BackgroundProperty, "Accent");
            fill.SetResourceReference(Border.BorderBrushProperty, "Accent");
            _zone = new Window
            {
                Owner = this, WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent, ResizeMode = ResizeMode.NoResize,
                ShowInTaskbar = false, ShowActivated = false, Topmost = true, IsHitTestVisible = false, Focusable = false,
                WindowStartupLocation = WindowStartupLocation.Manual, Left = -10000, Top = -10000, Content = fill,
            };
        }
        if (!_zone.IsVisible)
        {
            _ghost?.Dispose();
            _ghost = null;
            _zone.Show();
        }
        BoxNative.Place(new WindowInteropHelper(_zone).Handle, rect, show: false);
    }

    ScreenRect? IBoxView.NewWindowBounds((int X, int Y)? at)
    {
        if ((_spanRestore ?? _normalBounds) is not { } mine)
            return null;
        var (x, y) = at ?? (mine.Left + 100, mine.Top + 58);   // タブが 40px ずつずれる
        var areas = MonitorAreas.All();
        var area = areas.Where(a => x >= a.Left && x < a.Right && y >= a.Top && y < a.Bottom).Cast<ScreenRect?>().FirstOrDefault() ?? MonitorAreas.Of(_handle);
        return area is { } on ? BoxTabDrop.WindowAt(x, y, mine.Right - mine.Left, mine.Bottom - mine.Top, on) : null;
    }

    protected override void OnPreviewMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseLeftButtonUp(e);
        _pressed = null;
        if (_dragged is not { } room)
            return;
        e.Handled = true;
        var (kind, box) = (_drop, _dropBox);
        var found = GetCursorPos(out var cursor);
        EndTabDrag();
        switch (kind)
        {
            case BoxTabDropKind.Reorder: _box.Select(room); break;
            case BoxTabDropKind.TileLeft: _box.Tile(room, right: false); break;
            case BoxTabDropKind.TileRight: _box.Tile(room, right: true); break;
            case BoxTabDropKind.OtherBox: _box.MoveToBox(room, box); break;
            case BoxTabDropKind.NewWindow when found: _box.MoveToNewWindow(room, (cursor.X, cursor.Y)); break;
        }
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (_dragged is null || e.Key != Key.Escape)
            return;
        e.Handled = true;
        CancelTabDrag();
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        if (_dragged is not null && !IsMouseCaptured && e.OriginalSource == this)
            CancelTabDrag();   // 別の窓に切り替わった
    }

    private void CancelTabDrag()
    {
        if (_dragged is { } room)
            _box.MoveTab(room, _draggedFrom);
        EndTabDrag();
    }

    private void EndTabDrag()
    {
        _dragged = null;
        _ghost?.Dispose();
        _ghost = null;
        _zone?.Close();
        _zone = null;
        ReleaseMouseCapture();
        _box.GiveForegroundSoon();
    }
}
