using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.App.ViewModels;

namespace sk0ya.Loomo.App.Views;

/// <summary>ペインのヘッダーのタブを左詰めで、空いている幅に収まるだけ並べる（§21.4）。
/// <list type="bullet">
/// <item>あふれたらホイールで 1 枚ずつ左右へ送る。途中で切れたタブは出さない。</item>
/// <item>別のタブへ切り替えたら、そのタブが見える所まで寄せる。どんなに狭くても 1 枚は縮めて残す。</item>
/// <item>タブを掴んで横へ動かすと並べ替える。動かしている間は隣が避けて見せるだけで、離したときに
/// <see cref="MoveCommand"/> を呼ぶ。端の外へ運ぶと、隠れているタブの側へ送る。</item>
/// </list></summary>
public sealed class PaneHeaderTabPanel : Panel
{
    /// <summary>タブ 1 枚の幅の上限（文字 13px のとき。文字サイズに合わせて伸びる）。</summary>
    private const double MaxTabWidth = 130;

    /// <summary>ホイールで送ったあと、見ているタブへ寄せ直すきっかけにする幅の変化。「+9 ▾」と「+10 ▾」の差では
    /// 寄せない（寄せると送った分が戻り、ホイールが効かなくなる）。</summary>
    private const double ResizeThreshold = 48;

    public static readonly DependencyProperty IsActiveProperty = DependencyProperty.RegisterAttached(
        "IsActive", typeof(bool), typeof(PaneHeaderTabPanel),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsParentMeasure));

    public static bool GetIsActive(DependencyObject element) => (bool)element.GetValue(IsActiveProperty);
    public static void SetIsActive(DependencyObject element, bool value) => element.SetValue(IsActiveProperty, value);

    public static readonly DependencyProperty ShownCountProperty = DependencyProperty.Register(
        nameof(ShownCount), typeof(int), typeof(PaneHeaderTabPanel), new PropertyMetadata(0));

    public int ShownCount
    {
        get => (int)GetValue(ShownCountProperty);
        set => SetValue(ShownCountProperty, value);
    }

    public static readonly DependencyProperty MoveCommandProperty = DependencyProperty.Register(
        nameof(MoveCommand), typeof(ICommand), typeof(PaneHeaderTabPanel));

    /// <summary>並べ替え。引数は <see cref="PaneHeaderTabMove"/>。</summary>
    public ICommand? MoveCommand
    {
        get => (ICommand?)GetValue(MoveCommandProperty);
        set => SetValue(MoveCommandProperty, value);
    }

    // 見えている範囲は「並び（_order）の何番目から何枚か」。ドラッグ中の _order は、運んでいるタブを仮の位置へ移した並び。
    private List<UIElement> _order = [];
    private int _first;
    private int _count;

    private UIElement? _active;
    private bool _followActive = true;
    private double _constraint;
    private double _scrolledWidth;
    private int _wheel;

    private Drag? _drag;
    private (UIElement Child, Point At)? _pressed;
    private DispatcherTimer? _edgeTimer;

    private sealed class Drag(UIElement child, int from, double grab)
    {
        public UIElement Child { get; } = child;
        public int From { get; } = from;
        /// <summary>タブの左端から掴んだ所まで。</summary>
        public double Grab { get; } = grab;
        public int To { get; set; } = from;
        public double Pointer { get; set; }
        public double Left => Pointer - Grab;
    }

    public PaneHeaderTabPanel()
    {
        Background = Brushes.Transparent;
        Cursor = Cursors.Arrow;   // 帯（SizeAll）の十字を継がない
    }

    // ===== 並べる =====

    protected override Size MeasureOverride(Size availableSize)
    {
        var max = UiFontManager.Scaled(MaxTabWidth);
        var width = _constraint = availableSize.Width;
        foreach (UIElement child in InternalChildren)
            child.Measure(new Size(max, availableSize.Height));

        _order = InternalChildren.Cast<UIElement>().ToList();
        if (_order.Count == 0)
        {
            _first = _count = 0;
            SetCurrentValue(ShownCountProperty, 0);
            return new Size();
        }
        if (_drag is { } drag)
            TabMovePolicy.Move(_order, drag.From, drag.To);

        var active = _order.FirstOrDefault(GetIsActive);
        var activeWasShown = active is not null && active.Visibility == Visibility.Visible;
        if (!ReferenceEquals(active, _active)
            || (!_followActive && activeWasShown && Math.Abs(width - _scrolledWidth) > ResizeThreshold))
            _followActive = true;
        _active = active;

        // 右に空きがあるのに左が隠れている、を作らない。
        var last = _order.Count - 1;
        var maxFirst = last;
        for (var sum = Width(last); maxFirst > 0 && sum + Width(maxFirst - 1) <= width; maxFirst--)
            sum += Width(maxFirst - 1);
        _first = Math.Clamp(_first, 0, maxFirst);

        var keep = _drag?.Child ?? (_followActive ? active : null);
        if (keep is not null)
        {
            var at = _order.IndexOf(keep);
            _first = Math.Min(_first, at);
            while (_first < at && Enumerable.Range(_first, at - _first + 1).Sum(Width) > width)
                _first++;
        }

        if (Width(_first) > width)
            _order[_first].Measure(new Size(width, availableSize.Height));
        var used = Width(_first);
        for (_count = 1; _first + _count <= last && used + Width(_first + _count) <= width; _count++)
            used += Width(_first + _count);

        SetCurrentValue(ShownCountProperty, _count);
        return new Size(Math.Min(used, width), _order.Max(c => c.DesiredSize.Height));

        double Width(int i) => _order[i].DesiredSize.Width;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        double x = 0;
        for (var i = 0; i < _order.Count; i++)
        {
            var child = _order[i];
            var shown = i >= _first && i < _first + _count;
            // 幅 0 に置くだけだと、見えないタブが読み上げ（UIA）に残る。Hidden なら測り直しは走らない。
            child.Visibility = shown ? Visibility.Visible : Visibility.Hidden;
            if (!shown)
            {
                child.Arrange(new Rect());
                continue;
            }
            var width = child.DesiredSize.Width;
            var left = _drag is { } drag && ReferenceEquals(drag.Child, child)
                ? Math.Clamp(drag.Left, 0, Math.Max(0, finalSize.Width - width))
                : x;
            child.Arrange(new Rect(left, 0, width, finalSize.Height));
            x += width;
        }
        return finalSize;
    }

    // ===== ホイールで送る =====

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        e.Handled = true;
        // タッチパッドは細かい値で来るので、1 目盛りぶん貯まってから 1 枚送る。
        _wheel -= e.Delta;
        var steps = _wheel / Mouse.MouseWheelDeltaForOneLine;
        _wheel -= steps * Mouse.MouseWheelDeltaForOneLine;
        ScrollBy(steps);
    }

    /// <summary>見せる範囲を <paramref name="tabs"/> 枚ずらす（正で右のタブへ）。端では止まる。</summary>
    public void ScrollBy(int tabs)
    {
        if (tabs == 0 || _drag is not null)
            return;
        _first = Math.Max(0, _first + tabs);
        _followActive = false;
        _scrolledWidth = _constraint;
        InvalidateMeasure();
    }

    // ===== 掴んで並べ替える =====

    protected override void OnPreviewMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseLeftButtonDown(e);
        var at = e.GetPosition(this);
        _pressed = InternalChildren.Count > 1 && ChildAt(at.X) is { } child ? (child, at) : null;
    }

    protected override void OnPreviewMouseMove(MouseEventArgs e)
    {
        base.OnPreviewMouseMove(e);
        var x = e.GetPosition(this).X;
        if (_drag is not null)
        {
            DragTo(x);
            e.Handled = true;
            return;
        }
        if (_pressed is not { } pressed)
            return;
        if (e.LeftButton != MouseButtonState.Pressed)
        {
            _pressed = null;
            return;
        }
        if (Math.Abs(x - pressed.At.X) < SystemParameters.MinimumHorizontalDragDistance)
            return;
        _pressed = null;
        // 押したボタンから捕捉を取り上げる——離してもクリック（切り替え・閉じる）にならない。
        if (BeginDrag(pressed.Child, pressed.At.X) && CaptureMouse())
            DragTo(x);
        else
            EndDrag(commit: false);
    }

    protected override void OnPreviewMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseLeftButtonUp(e);
        _pressed = null;
        if (_drag is null)
            return;
        e.Handled = true;
        EndDrag(commit: true);
        ReleaseMouseCapture();
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        if (ReferenceEquals(e.OriginalSource, this))
            EndDrag(commit: false);
    }

    protected override void OnVisualChildrenChanged(DependencyObject visualAdded, DependencyObject visualRemoved)
    {
        base.OnVisualChildrenChanged(visualAdded, visualRemoved);
        // 運んでいる間にタブが増減したら、番号が指す相手が変わるのでやめる。
        if (_drag is not null)
        {
            EndDrag(commit: false);
            ReleaseMouseCapture();
        }
    }

    private UIElement? ChildAt(double x)
        => _order.Skip(_first).Take(_count).FirstOrDefault(c => LeftOf(c) <= x && x < LeftOf(c) + c.RenderSize.Width);

    private static double LeftOf(UIElement child) => VisualTreeHelper.GetOffset(child).X;

    private static void MarkDragged(UIElement child, bool dragged)
    {
        if (child is FrameworkElement { DataContext: PaneHeaderTabViewModel item })
            item.IsDragged = dragged;
    }

    internal bool BeginDrag(UIElement child, double pointer)
    {
        var from = InternalChildren.IndexOf(child);
        if (from < 0 || InternalChildren.Count < 2)
            return false;
        _drag = new Drag(child, from, pointer - LeftOf(child)) { Pointer = pointer };
        MarkDragged(child, true);
        SetZIndex(child, 1);
        return true;
    }

    internal void DragTo(double pointer)
    {
        if (_drag is not { } drag)
            return;
        drag.Pointer = pointer;

        // 仮の並びでの、見えているタブの中心（見えていないものは NaN）。
        var centers = Enumerable.Repeat(double.NaN, _order.Count).ToArray();
        double x = 0;
        for (var i = _first; i < _first + _count; i++)
        {
            centers[i] = x + _order[i].DesiredSize.Width / 2;
            x += _order[i].DesiredSize.Width;
        }
        var width = drag.Child.DesiredSize.Width;
        var left = Math.Clamp(drag.Left, 0, Math.Max(0, x - width));
        var to = TabMovePolicy.DragTarget(centers, drag.To, left, left + width);
        if (to >= 0 && to != drag.To)
        {
            drag.To = to;
            InvalidateMeasure();
        }
        InvalidateArrange();
        UpdateEdgeTimer();
    }

    /// <summary>運んでいるタブが、隠れているタブのある側の端の外に居るか（-1＝左、+1＝右、0＝居ない）。</summary>
    private int EdgeDirection()
    {
        if (_drag is not { } drag)
            return 0;
        const double beyond = 8;
        if (drag.Left < -beyond && _first > 0)
            return -1;
        return drag.Left + drag.Child.DesiredSize.Width > ActualWidth + beyond && _first + _count < _order.Count ? 1 : 0;
    }

    private void UpdateEdgeTimer()
    {
        if (EdgeDirection() == 0)
        {
            _edgeTimer?.Stop();
            return;
        }
        if (_edgeTimer is null)
        {
            _edgeTimer = new DispatcherTimer(DispatcherPriority.Input, Dispatcher) { Interval = TimeSpan.FromMilliseconds(250) };
            _edgeTimer.Tick += (_, _) => StepAtEdge();
        }
        _edgeTimer.Start();
    }

    /// <summary>端の外に居る間、隠れている側へ 1 枚ずつ進む。</summary>
    internal void StepAtEdge()
    {
        var step = EdgeDirection();
        if (step == 0 || _drag is not { } drag)
        {
            _edgeTimer?.Stop();
            return;
        }
        // 見えている端を 1 つ越えた位置へ。見える範囲は、運んでいるタブを追って動く。
        drag.To = Math.Clamp(step < 0 ? _first - 1 : _first + _count, 0, _order.Count - 1);
        InvalidateMeasure();
    }

    internal void EndDrag(bool commit)
    {
        if (_drag is not { } drag)
            return;
        _drag = null;   // 先に下ろす（下の並べ替えで子が入れ替わっても、やめる側へ回らない）
        _edgeTimer?.Stop();
        MarkDragged(drag.Child, false);
        drag.Child.ClearValue(ZIndexProperty);
        _followActive = false;   // 落とした所を見せたまま。見ているタブへは寄せない
        _scrolledWidth = _constraint;
        InvalidateMeasure();
        if (commit && drag.To != drag.From)
            MoveCommand?.Execute(new PaneHeaderTabMove(drag.From, drag.To));
    }
}
