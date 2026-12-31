using System.Windows;
using System.Windows.Controls;
using sk0ya.Loomo.App.Services;

namespace sk0ya.Loomo.App.Views;

/// <summary>ペインのヘッダーのタブを左詰めで並べ、幅に収まらないぶんは最近使っていないものから出さない（§21.4）。
/// 見ているタブ（<see cref="RankProperty"/> が一番小さいもの）だけは、どんなに狭くても縮めて残す。
/// 収まった枚数は <see cref="ShownCount"/> に出す（「+4 ▾」の数に使う）。</summary>
public sealed class PaneHeaderTabPanel : Panel
{
    /// <summary>タブ 1 枚の幅の上限（文字 13px のとき。文字サイズに合わせて伸びる）。</summary>
    private const double MaxTabWidth = 130;

    public static readonly DependencyProperty RankProperty = DependencyProperty.RegisterAttached(
        "Rank", typeof(int), typeof(PaneHeaderTabPanel),
        new FrameworkPropertyMetadata(0, FrameworkPropertyMetadataOptions.AffectsParentMeasure));

    public static int GetRank(DependencyObject element) => (int)element.GetValue(RankProperty);
    public static void SetRank(DependencyObject element, int value) => element.SetValue(RankProperty, value);

    public static readonly DependencyProperty ShownCountProperty = DependencyProperty.Register(
        nameof(ShownCount), typeof(int), typeof(PaneHeaderTabPanel), new PropertyMetadata(0));

    public int ShownCount
    {
        get => (int)GetValue(ShownCountProperty);
        set => SetValue(ShownCountProperty, value);
    }

    private readonly HashSet<UIElement> _shown = [];

    protected override Size MeasureOverride(Size availableSize)
    {
        var max = UiFontManager.Scaled(MaxTabWidth);
        _shown.Clear();
        double width = 0, height = 0;
        var full = false;
        foreach (var child in InternalChildren.Cast<UIElement>().OrderBy(GetRank).ToList())
        {
            var first = _shown.Count == 0;
            child.Measure(new Size(first ? Math.Min(max, availableSize.Width) : max, availableSize.Height));
            // 1 枚入らなければ、それより古いタブも出さない（短い名前だけが飛び越えて残ると、選び方が読めない）。
            if (full || (!first && width + child.DesiredSize.Width > availableSize.Width))
            {
                full = true;
                continue;
            }
            _shown.Add(child);
            width += child.DesiredSize.Width;
            height = Math.Max(height, child.DesiredSize.Height);
        }
        SetCurrentValue(ShownCountProperty, _shown.Count);
        return new Size(width, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        double x = 0;
        foreach (UIElement child in InternalChildren)
        {
            var shown = _shown.Contains(child);
            // 幅 0 に置くだけだと、見えないタブが読み上げ（UIA）に残る。Hidden なら測り直しは走らない。
            child.Visibility = shown ? Visibility.Visible : Visibility.Hidden;
            var width = shown ? child.DesiredSize.Width : 0;
            child.Arrange(new Rect(x, 0, width, width > 0 ? finalSize.Height : 0));
            x += width;
        }
        return finalSize;
    }
}
