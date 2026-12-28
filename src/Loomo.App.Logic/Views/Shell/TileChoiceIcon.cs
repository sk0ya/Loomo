using System.Windows;
using System.Windows.Media;
using sk0ya.Loomo.App.Layout;

namespace sk0ya.Loomo.App.Views;

/// <summary>並び方の候補の絵（§24.131）。実際の並びと同じ計算（<see cref="TileSpec.Arrange"/>）で描く。</summary>
public sealed class TileChoiceIcon : FrameworkElement
{
    public static readonly DependencyProperty SpecProperty = DependencyProperty.Register(
        nameof(Spec), typeof(TileSpec), typeof(TileChoiceIcon),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty FillProperty = DependencyProperty.Register(
        nameof(Fill), typeof(Brush), typeof(TileChoiceIcon),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public TileSpec? Spec { get => (TileSpec?)GetValue(SpecProperty); set => SetValue(SpecProperty, value); }
    public Brush? Fill { get => (Brush?)GetValue(FillProperty); set => SetValue(FillProperty, value); }

    protected override void OnRender(DrawingContext drawingContext)
    {
        if (Spec is null)
            return;
        foreach (var (_, rect) in Spec.Arrange(new Rect(RenderSize), 2))
            drawingContext.DrawRoundedRectangle(Fill, null, rect, 2, 2);
    }
}
