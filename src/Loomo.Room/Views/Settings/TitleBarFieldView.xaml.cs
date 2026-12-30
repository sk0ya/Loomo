using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using sk0ya.Loomo.App.ViewModels;

namespace sk0ya.Loomo.App.Views;

/// <summary>設定「タイトルバー」（§21.6.3）。上の列（本物の帯と同じ並び）と下の一覧の、どちらの項目からも引きずって置ける。
/// DataContext は <see cref="TitleBarViewModel"/>。引きずっている間はこの部品がマウスを捕まえ、離す・Esc（<see cref="SettingsWindow"/>）・ほかの窓へ移る、で終わる。</summary>
public partial class TitleBarFieldView : UserControl
{
    private TitleBarItem? _item;
    private FrameworkElement? _source;
    private Point _start;
    private bool _fromBar;
    private Landing? _drop;

    /// <summary>離したらどうなるか：その側の <paramref name="Before"/> の手前（null なら末尾）へ置く。<paramref name="Remove"/> なら帯から外す。</summary>
    private sealed record Landing(bool Right, string? Before, bool Remove = false);

    public TitleBarFieldView() => InitializeComponent();

    private TitleBarViewModel? Vm => DataContext as TitleBarViewModel;

    private bool IsDragging => ReferenceEquals(Mouse.Captured, this);

    private void OnCellPressed(object sender, MouseButtonEventArgs e) => Press((FrameworkElement)sender, e, fromBar: true);

    private void OnChipPressed(object sender, MouseButtonEventArgs e) => Press((FrameworkElement)sender, e, fromBar: false);

    private void Press(FrameworkElement source, MouseButtonEventArgs e, bool fromBar)
        => (_item, _source, _start, _fromBar) = (source.DataContext as TitleBarItem, source, e.GetPosition(this), fromBar);

    /// <summary>チェックの外側（囲みの余白）を押しても、チェックを押したのと同じにする。チェックの上の押下はここまで来ない。</summary>
    private void OnChipEdgeClicked(object sender, MouseButtonEventArgs e)
    {
        if (IsDragging || !ReferenceEquals(sender, _source) || _item is not { } item)
            return;
        item.IsShown = !item.IsShown;
        ((Border)sender).Child.Focus();   // 続けて ← → で動かせるように
    }

    protected override void OnPreviewMouseMove(MouseEventArgs e)
    {
        base.OnPreviewMouseMove(e);
        if (_item is null || IsDragging)
            return;
        if (e.LeftButton != MouseButtonState.Pressed)
        {
            _item = null;
            return;
        }
        var moved = e.GetPosition(this) - _start;
        if (Math.Abs(moved.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(moved.Y) < SystemParameters.MinimumVerticalDragDistance)
            return;
        // 捕まえるとチェックの押下は取り消しになる＝引きずってもチェックは変わらない。
        if (!CaptureMouse())
            return;
        _source!.Opacity = 0.4;
        Ghost.DataContext = _item;
        Ghost.Visibility = Visibility.Visible;
        Ghost.UpdateLayout();
        Follow(e.GetPosition(this));
    }

    private void OnDragMove(object sender, MouseEventArgs e)
    {
        if (IsDragging)
            Follow(e.GetPosition(this));
    }

    private void Follow(Point at)
    {
        Canvas.SetLeft(Ghost, Math.Clamp(at.X + 12, 0, Math.Max(0, ActualWidth - Ghost.ActualWidth)));
        Canvas.SetTop(Ghost, at.Y + 12);
        _drop = Hit(at, out var mark);
        Cursor = _drop is null ? Cursors.No : Cursors.Hand;
        Tray.SetResourceReference(Border.BorderBrushProperty, "Accent");
        if (_drop is not { Remove: true })
            Tray.BorderBrush = System.Windows.Media.Brushes.Transparent;
        InsertMark.Visibility = _drop is { Remove: false } ? Visibility.Visible : Visibility.Collapsed;
        var bar = Bounds(Bar);
        Canvas.SetLeft(InsertMark, mark - 1);
        Canvas.SetTop(InsertMark, bar.Top + 5);
        InsertMark.Height = Math.Max(0, bar.Height - 10);
    }

    private Landing? Hit(Point at, out double mark)
    {
        mark = 0;
        var bar = Bounds(Bar);
        var near = bar;
        near.Inflate(0, 10);
        if (!near.Contains(at))
            return _fromBar && Bounds(Tray).Contains(at) ? new Landing(false, null, Remove: true) : null;

        // タブの区画の真ん中で、左の並びと右の並びを分ける。
        var left = Bounds(LeftCells);
        var rightCells = Bounds(RightCells);
        var right = at.X >= (left.Right + rightCells.Left) / 2;
        var cells = right ? RightCells : LeftCells;
        mark = right ? rightCells.Right : left.Right;
        foreach (TitleBarItem item in cells.Items)
        {
            if (cells.ItemContainerGenerator.ContainerFromItem(item) is not FrameworkElement cell)
                continue;
            var bounds = Bounds(cell);
            if (at.X >= bounds.Left + bounds.Width / 2 || item == _item)
                continue;
            mark = bounds.Left;
            return new Landing(right, item.Id);
        }
        return new Landing(right, null);
    }

    private Rect Bounds(FrameworkElement element) => element.TransformToAncestor(this).TransformBounds(new Rect(element.RenderSize));

    private void OnDrop(object sender, MouseButtonEventArgs e)
    {
        if (!IsDragging)
        {
            _item = null;
            return;
        }
        var (item, drop) = (_item, _drop);
        e.Handled = true;
        ReleaseMouseCapture();
        if (item is null || drop is null)
            return;
        if (drop.Remove)
            item.IsShown = false;
        else
            Vm?.Place(item.Id, drop.Right, drop.Before);
    }

    private void OnLostCapture(object sender, MouseEventArgs e)
    {
        if (!ReferenceEquals(e.OriginalSource, this))
            return;   // 中の部品（チェック）が離しただけ
        if (_source is not null)
            _source.Opacity = 1;
        (_item, _source, _drop) = (null, null, null);
        Cursor = null;
        Tray.BorderBrush = System.Windows.Media.Brushes.Transparent;
        Ghost.Visibility = InsertMark.Visibility = Visibility.Collapsed;
    }

    private void OnChipKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Left or Key.Right) || Vm is not { } vm || (sender as FrameworkElement)?.DataContext is not TitleBarItem item)
            return;
        if (item.IsShown)
            vm.Move(item.Id, e.Key == Key.Left ? -1 : 1, id => vm.Items.First(i => i.Id == id).IsShown);
        e.Handled = true;
    }
}
