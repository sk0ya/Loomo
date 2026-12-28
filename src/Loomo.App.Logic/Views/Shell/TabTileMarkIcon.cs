using System.Windows;
using System.Windows.Media;
using sk0ya.Loomo.App.Layout;

namespace sk0ya.Loomo.App.Views;

/// <summary>TABS の行の、タイル表示の組の印（§24.131）。組の並びを枠で描き、このタブの場所だけを塗る。</summary>
public sealed class TabTileMarkIcon : FrameworkElement
{
    public static readonly DependencyProperty MarkProperty = DependencyProperty.Register(
        nameof(Mark), typeof(TabTileMark), typeof(TabTileMarkIcon),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty BrushProperty = DependencyProperty.Register(
        nameof(Brush), typeof(Brush), typeof(TabTileMarkIcon),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public TabTileMark? Mark { get => (TabTileMark?)GetValue(MarkProperty); set => SetValue(MarkProperty, value); }
    public Brush? Brush { get => (Brush?)GetValue(BrushProperty); set => SetValue(BrushProperty, value); }

    protected override Size MeasureOverride(Size availableSize) => TabTileMark.Size;

    protected override void OnRender(DrawingContext drawingContext)
    {
        if (Mark is not { } mark || Brush is not { } brush)
            return;
        drawingContext.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));   // 枠の隙間でもツールチップが出るように
        var pen = new Pen(brush, 1);
        for (var at = 0; at < mark.Cells.Count; at++)
        {
            var cell = mark.Cells[at];
            if (at == mark.Index)
                drawingContext.DrawRoundedRectangle(brush, null, cell, 1, 1);
            else
                drawingContext.DrawRoundedRectangle(null, pen, new Rect(cell.X + 0.5, cell.Y + 0.5, Math.Max(0, cell.Width - 1), Math.Max(0, cell.Height - 1)), 1, 1);
        }
    }
}
