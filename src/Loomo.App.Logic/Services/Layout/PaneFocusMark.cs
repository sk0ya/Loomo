using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace sk0ya.Loomo.App.Services;

/// <summary>焦点のあるペイン（またはサイドバーの区画）の印：上辺の 2px の線と、薄い枠。
/// アクセントの色は画面のあちこちに使わず「いまここ」だけに使う、と決めた（2026-12-23）その唯一の置き場所。
/// ペインは分割・ドック・ズーム・袖でたびたび付け替わるので、ペインの XAML に枠を持たせず、
/// ウィンドウの AdornerLayer に 1 枚だけ載せて、焦点が動くたびに載せ替える。</summary>
public sealed class PaneFocusMark
{
    private MarkAdorner? _adorner;
    /// <summary>印を載せた層。外すときはここから外す——ペインが付け替わったあとに「いまペインのいる層」を
    /// 引き直すと、別の層か null が返り、元の層に載った印が何も無い所に取り残される（2026-12-26、起動直後の
    /// レイアウトの組み直しで赤い枠が浮いて残った）。</summary>
    private AdornerLayer? _layer;

    /// <summary>印を <paramref name="target"/> へ移す。null なら外す。同じ要素なら載せ直さない
    /// （ペインを付け替えたあとはレイヤーごと変わっていることがあるので <paramref name="force"/> で載せ直す）。</summary>
    public void MoveTo(FrameworkElement? target, bool force = false)
    {
        if (!force && _adorner?.AdornedElement == target && target is not null)
            return;
        Remove();
        if (target is null || !target.IsLoaded)
            return;
        var layer = AdornerLayer.GetAdornerLayer(target);
        if (layer is null)
            return;
        _adorner = new MarkAdorner(target);
        layer.Add(_adorner);
        _layer = layer;
    }

    public void Remove()
    {
        if (_adorner is null)
            return;
        _layer?.Remove(_adorner);
        _adorner = null;
        _layer = null;
    }

    private sealed class MarkAdorner : Adorner
    {
        private readonly Grid _visual;

        public MarkAdorner(UIElement adorned) : base(adorned)
        {
            IsHitTestVisible = false;
            // 枠は Accent を半分の濃さで（板の縁が「選ばれている」と分かる程度）、上辺だけ 2px の Accent。
            // 板の角丸（RoomBoard）に合わせて、どちらも同じ丸みで描く（上辺の線は角に沿って曲がる）。
            var radius = new CornerRadius(RoomBoard.CornerRadius);
            var outline = new Border { BorderThickness = new Thickness(1), CornerRadius = radius, Opacity = 0.55 };
            outline.SetResourceReference(Border.BorderBrushProperty, "Accent");
            var top = new Border { BorderThickness = new Thickness(0, 2, 0, 0), CornerRadius = radius };
            top.SetResourceReference(Border.BorderBrushProperty, "Accent");
            _visual = new Grid { IsHitTestVisible = false };
            _visual.Children.Add(outline);
            _visual.Children.Add(top);
            AddVisualChild(_visual);
        }

        protected override int VisualChildrenCount => 1;
        protected override Visual GetVisualChild(int index) => _visual;

        protected override Size MeasureOverride(Size constraint)
        {
            _visual.Measure(AdornedElement.RenderSize);
            return AdornedElement.RenderSize;
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            _visual.Arrange(new Rect(AdornedElement.RenderSize));
            return finalSize;
        }
    }
}
