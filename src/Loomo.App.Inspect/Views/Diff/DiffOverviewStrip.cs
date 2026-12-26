using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace sk0ya.Loomo.App.Views;

/// <summary>見取り図の帯の1マス（行 i の片側）がどう見えるか。</summary>
public enum DiffOverviewCell
{
    /// <summary>変わっていない行（塗らない）。</summary>
    None,
    /// <summary>足した行（右だけにある）。</summary>
    Added,
    /// <summary>消した行（左だけにある）。</summary>
    Removed,
    /// <summary>書き換えた行（左右の同じ高さに似た行がある）。</summary>
    Modified,
    /// <summary>この側には行が無い（反対側で足された／消えた）。</summary>
    Missing,
}

/// <summary>
/// 左右並びの差分の真ん中（左右の本文の間）に置く「見取り図の帯」（WinMerge のロケーションペイン）。ファイル全体を縦に縮め、
/// 左右それぞれの列に変更の位置を色で描き、いま見えている範囲を枠で囲む。押す・引きずると、その場所を
/// 画面の真ん中へ出す（<see cref="ScrollRequested"/>）。
///
/// <para>縦の位置は行の添字（＝左右どちらのエディタでも表示行）をファイル全体の行数で割ったもの。
/// 短いファイルでも帯の高さいっぱいに引き伸ばす——どこを見ているかは割合で分かればよい。</para>
/// </summary>
public sealed class DiffOverviewStrip : FrameworkElement
{
    /// <summary>1列の最小の幅と、列の間・両端の余白（px）。帯が広いときは2列で幅を分け合う。</summary>
    private const double LaneWidth = 8;
    private const double Gap = 2;
    private const double Edge = 4;
    /// <summary>1行だけの変更でも見える最小の高さ。</summary>
    private const double MinMarkHeight = 2;

    // 色はエディタの差分の色（Editor の EditorTheme の Diff*Mark）と同じ色相。帯は細いので不透明寄りにする。
    private static readonly Brush AddedBrush = Frozen(0xD0, 0x4C, 0xAF, 0x50);
    private static readonly Brush RemovedBrush = Frozen(0xD0, 0xE5, 0x73, 0x73);
    private static readonly Brush ModifiedBrush = Frozen(0xD0, 0xFF, 0xB7, 0x4D);
    private static readonly Brush MissingBrush = Frozen(0x50, 0x80, 0x80, 0x80);
    /// <summary>↑↓ で選んでいる変更の印（本文の枠と同じ琥珀色）。</summary>
    private static readonly Brush CurrentBrush = Frozen(0xFF, 0xFF, 0xC1, 0x07);

    public static readonly DependencyProperty BackgroundProperty = DependencyProperty.Register(
        nameof(Background), typeof(Brush), typeof(DiffOverviewStrip),
        new FrameworkPropertyMetadata(Brushes.Transparent, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>いま見えている範囲の枠の色（テーマの文字色を渡す。中は同じ色をごく薄く塗る）。</summary>
    public static readonly DependencyProperty ViewportBrushProperty = DependencyProperty.Register(
        nameof(ViewportBrush), typeof(Brush), typeof(DiffOverviewStrip),
        new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender));

    private DiffOverviewCell[] _left = [];
    private DiffOverviewCell[] _right = [];
    private List<(int Start, int Count, DiffOverviewCell Cell)> _leftRuns = [];
    private List<(int Start, int Count, DiffOverviewCell Cell)> _rightRuns = [];
    private int _totalRows;
    private double _firstRow;
    private double _visibleRows;
    private int _currentStart = -1;
    private int _currentEnd = -1;
    private bool _dragging;

    public DiffOverviewStrip()
    {
        // 幅は置き場に合わせて広がる（中央の押し場所の下では、その幅いっぱい）。
        MinWidth = Edge * 2 + LaneWidth * 2 + Gap;
        Cursor = Cursors.Hand;
        ToolTip = "ファイル全体の見取り図（左の列＝旧・右の列＝新）。押すか引きずると、その場所を表示";
        Focusable = false;
    }

    public Brush Background
    {
        get => (Brush)GetValue(BackgroundProperty);
        set => SetValue(BackgroundProperty, value);
    }

    public Brush ViewportBrush
    {
        get => (Brush)GetValue(ViewportBrushProperty);
        set => SetValue(ViewportBrushProperty, value);
    }

    /// <summary>押した・引きずった場所の行（小数。画面の真ん中に出してほしい行）。</summary>
    public event Action<double>? ScrollRequested;

    /// <summary>帯の上でホイールを回した（本文と同じだけスクロールしてほしい・Delta はホイールの値）。</summary>
    public event Action<int>? WheelScrolled;

    /// <summary>行ごとの左右の見え方を差し替える。同じ配列なら何もしない（スクロールのたびに組み直さない）。</summary>
    public void SetCells(DiffOverviewCell[] left, DiffOverviewCell[] right)
    {
        if (ReferenceEquals(left, _left) && ReferenceEquals(right, _right)) return;
        _left = left;
        _right = right;
        _leftRuns = Runs(left);
        _rightRuns = Runs(right);
        InvalidateVisual();
    }

    /// <summary>
    /// いま見えている範囲（先頭の行・見えている行数・ファイル全体の行数）。全体の行数は空き行も含む表示行の数
    /// （行の数より末尾の空き行のぶん多いことがある）。
    /// </summary>
    public void SetViewport(double firstRow, double visibleRows, int totalRows)
    {
        if (Math.Abs(firstRow - _firstRow) < 0.01 && Math.Abs(visibleRows - _visibleRows) < 0.01 && totalRows == _totalRows)
            return;
        _firstRow = firstRow;
        _visibleRows = visibleRows;
        _totalRows = totalRows;
        InvalidateVisual();
    }

    /// <summary>↑↓ で選んでいる変更の行の範囲（無ければ -1）。</summary>
    public void SetCurrent(int startRow, int endRow)
    {
        if (startRow == _currentStart && endRow == _currentEnd) return;
        _currentStart = startRow;
        _currentEnd = endRow;
        InvalidateVisual();
    }

    /// <summary>描いている列の数（テスト用：塗った区間の数）。</summary>
    internal int RunCount => _leftRuns.Count + _rightRuns.Count;

    protected override void OnRender(DrawingContext dc)
    {
        var width = ActualWidth;
        var height = ActualHeight;
        dc.DrawRectangle(Background, null, new Rect(0, 0, width, height));
        var total = Math.Max(_totalRows, Math.Max(_left.Length, _right.Length));
        if (total <= 0 || height <= 0) return;

        var lane = Math.Max(LaneWidth, (width - Edge * 2 - Gap) / 2);
        DrawLane(dc, _leftRuns, Edge, lane, total, height);
        DrawLane(dc, _rightRuns, Edge + lane + Gap, lane, total, height);

        if (_currentStart >= 0)
        {
            var (top, h) = Span(_currentStart, _currentEnd - _currentStart + 1, total, height);
            dc.DrawRectangle(CurrentBrush, null, new Rect(0, top, 2.5, h));
            dc.DrawRectangle(CurrentBrush, null, new Rect(width - 2.5, top, 2.5, h));
        }

        if (_visibleRows > 0 && _visibleRows < total)
        {
            var top = height * Math.Clamp(_firstRow, 0, total) / total;
            var bottom = height * Math.Clamp(_firstRow + _visibleRows, 0, total) / total;
            var rect = new Rect(0.5, top + 0.5, Math.Max(0, width - 1), Math.Max(4, bottom - top) - 1);
            var pen = new Pen(ViewportBrush, 1);
            var fill = ViewportBrush.CloneCurrentValue();
            fill.Opacity = 0.12;
            dc.DrawRectangle(fill, pen, rect);
        }
    }

    private static void DrawLane(
        DrawingContext dc, List<(int Start, int Count, DiffOverviewCell Cell)> runs, double x, double laneWidth, int total, double height)
    {
        foreach (var (start, count, cell) in runs)
        {
            var (top, h) = Span(start, count, total, height);
            dc.DrawRectangle(BrushOf(cell), null, new Rect(x, top, laneWidth, h));
        }
    }

    /// <summary>行 <paramref name="start"/> から <paramref name="count"/> 行ぶんの縦の位置と高さ（最小の高さ付き）。</summary>
    internal static (double Top, double Height) Span(int start, int count, int total, double height)
    {
        var top = height * start / total;
        var bottom = height * (start + count) / total;
        var h = Math.Max(MinMarkHeight, bottom - top);
        return (Math.Min(top, Math.Max(0, height - h)), h);
    }

    private static Brush BrushOf(DiffOverviewCell cell) => cell switch
    {
        DiffOverviewCell.Added => AddedBrush,
        DiffOverviewCell.Removed => RemovedBrush,
        DiffOverviewCell.Modified => ModifiedBrush,
        _ => MissingBrush,
    };

    /// <summary>同じ見え方が続く行をまとめる（変わっていない行は描かない）。</summary>
    internal static List<(int Start, int Count, DiffOverviewCell Cell)> Runs(DiffOverviewCell[] cells)
    {
        var runs = new List<(int, int, DiffOverviewCell)>();
        var i = 0;
        while (i < cells.Length)
        {
            var cell = cells[i];
            if (cell == DiffOverviewCell.None)
            {
                i++;
                continue;
            }
            var start = i;
            while (i < cells.Length && cells[i] == cell) i++;
            runs.Add((start, i - start, cell));
        }
        return runs;
    }

    /// <summary>帯の上の y（px）が指す行（小数）。</summary>
    internal double RowAt(double y)
    {
        var total = Math.Max(_totalRows, Math.Max(_left.Length, _right.Length));
        if (total <= 0 || ActualHeight <= 0) return 0;
        return Math.Clamp(y / ActualHeight, 0, 1) * total;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        _dragging = CaptureMouse();
        ScrollRequested?.Invoke(RowAt(e.GetPosition(this).Y));
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_dragging && e.LeftButton == MouseButtonState.Pressed)
            ScrollRequested?.Invoke(RowAt(e.GetPosition(this).Y));
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (!_dragging) return;
        _dragging = false;
        ReleaseMouseCapture();
        e.Handled = true;
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        _dragging = false;
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        WheelScrolled?.Invoke(e.Delta);
        e.Handled = true;
    }

    private static Brush Frozen(byte a, byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromArgb(a, r, g, b));
        brush.Freeze();
        return brush;
    }
}
