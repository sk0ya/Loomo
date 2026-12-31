using System.Windows;
using System.Windows.Media;

namespace sk0ya.Loomo.App.Views;

/// <summary>ツリーの行の型（Controls.xaml の <c>TreeRowItem</c>）へ、画面ごとの違いを渡す添付プロパティ。
/// 選んだ行の色は項目の <c>Background</c>、子の左のガイド線は <c>BorderThickness</c> がそのまま決める。</summary>
public static class TreeRow
{
    /// <summary>マウスを載せた行の色。</summary>
    public static readonly DependencyProperty HoverProperty = Register("Hover", typeof(Brush), null);
    /// <summary>矢印の列の幅。</summary>
    public static readonly DependencyProperty ArrowWidthProperty = Register("ArrowWidth", typeof(double), 13d);
    /// <summary>子の字下げ。</summary>
    public static readonly DependencyProperty IndentProperty = Register("Indent", typeof(Thickness), new Thickness(11, 0, 0, 0));
    /// <summary>子の無い行の矢印の列。Hidden＝空けておく（段がそろう）、Collapsed＝左へ詰める。</summary>
    public static readonly DependencyProperty LeafArrowProperty = Register("LeafArrow", typeof(Visibility), Visibility.Hidden);

    public static Brush? GetHover(DependencyObject o) => (Brush?)o.GetValue(HoverProperty);
    public static void SetHover(DependencyObject o, Brush? value) => o.SetValue(HoverProperty, value);
    public static double GetArrowWidth(DependencyObject o) => (double)o.GetValue(ArrowWidthProperty);
    public static void SetArrowWidth(DependencyObject o, double value) => o.SetValue(ArrowWidthProperty, value);
    public static Thickness GetIndent(DependencyObject o) => (Thickness)o.GetValue(IndentProperty);
    public static void SetIndent(DependencyObject o, Thickness value) => o.SetValue(IndentProperty, value);
    public static Visibility GetLeafArrow(DependencyObject o) => (Visibility)o.GetValue(LeafArrowProperty);
    public static void SetLeafArrow(DependencyObject o, Visibility value) => o.SetValue(LeafArrowProperty, value);

    private static DependencyProperty Register(string name, Type type, object? initial)
        => DependencyProperty.RegisterAttached(name, type, typeof(TreeRow), new PropertyMetadata(initial));
}
