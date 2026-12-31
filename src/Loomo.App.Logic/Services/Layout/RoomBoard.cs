using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace sk0ya.Loomo.App.Services;

/// <summary>部屋の板（ペイン・サイドバーの区画）の見え方：角を丸め、テーマの区切り線の色（Border）で 1px の縁を引く。
/// 板は地（ActivityBarBg）の上に置かれ、板どうしのすき間は地の色のまま。地と板の色が近いテーマ（半分以上が
/// コントラスト 1.12〜1.17）でも、縁と角で「1 枚ずつ置かれた板」と読める（2026-12-23、すき間の色を変える案・
/// 暗い受け皿の案と見比べて利用者が選んだ）。
/// ペインは分割・ドック・ズーム・袖・切り離しでたびたび付け替わるので、XAML に枠を持たせず、要素そのものに
/// 角丸と縁を AdornerLayer に載せる（載せ先は付け替わるたびに Loaded で取り直す）。
/// 角は切り抜かず、角の外側を地の色で塗って丸く見せる。角丸の Clip は WPF が板ごとに中間の描画先を作り、
/// それだけで GPU 描画用のメモリを約 10MB 使っていた（§31.22）。板は必ず地の上に置くので、見た目は変わらない。</summary>
public static class RoomBoard
{
    /// <summary>角の丸み。焦点の印（<see cref="PaneFocusMark"/>）も同じ丸みで描く。</summary>
    public const double CornerRadius = 6;

    private static readonly DependencyProperty FrameProperty = DependencyProperty.RegisterAttached(
        "Frame", typeof(FrameAdorner), typeof(RoomBoard));

    /// <summary><paramref name="board"/> を板にする。何度呼んでも 1 回だけ効く。</summary>
    public static void Attach(FrameworkElement board)
    {
        if (board.GetValue(FrameProperty) is not null)
            return;
        var adorner = new FrameAdorner(board);
        board.SetValue(FrameProperty, adorner);
        board.UseLayoutRounding = false;   // 丸めるのは板の置き場所だけ（中の並びは変えない）
        board.Loaded += (_, _) => Show(board, adorner);
        board.Unloaded += (_, _) => Hide(adorner);
        // 畳んだ板（Collapsed）の縁が前の大きさのまま残らないよう、見えている間だけ出す。
        board.IsVisibleChanged += (_, _) => adorner.Visibility = board.IsVisible ? Visibility.Visible : Visibility.Collapsed;
        if (board.IsLoaded)
            Show(board, adorner);
    }

    /// <summary>板の四隅の、丸みの外側（地の色で塗る所）。</summary>
    internal static Geometry CornerGeometry(Size size)
    {
        var r = Math.Min(CornerRadius, Math.Min(size.Width, size.Height) / 2);
        var geometry = new StreamGeometry();
        using (var context = geometry.Open())
        {
            Corner(new Point(0, 0), new Point(r, 0), new Point(0, r));
            Corner(new Point(size.Width, 0), new Point(size.Width, r), new Point(size.Width - r, 0));
            Corner(new Point(size.Width, size.Height), new Point(size.Width - r, size.Height), new Point(size.Width, size.Height - r));
            Corner(new Point(0, size.Height), new Point(0, size.Height - r), new Point(r, size.Height));

            void Corner(Point tip, Point from, Point to)
            {
                context.BeginFigure(tip, isFilled: true, isClosed: true);
                context.LineTo(from, isStroked: false, isSmoothJoin: false);
                context.ArcTo(to, new Size(r, r), 0, isLargeArc: false, SweepDirection.Counterclockwise, isStroked: false, isSmoothJoin: false);
            }
        }
        geometry.Freeze();
        return geometry;
    }

    private static void Show(FrameworkElement board, FrameAdorner adorner)
    {
        Hide(adorner);
        // 見えない置き場（袖の縮小の描画元 StageSourceArea など、不透明度 0 の親）に居る板には縁を出さない。
        // 縁は窓の AdornerLayer に載るので親の不透明度が効かず、何も無い所に枠だけ浮く（2026-12-26）。
        // 付け替わると Unloaded→Loaded でここへ戻るので、舞台へ出たときに出し直る。
        if (IsInInvisibleHost(board))
            return;
        var layer = AdornerLayer.GetAdornerLayer(board);
        if (layer is null)
            return;
        layer.Add(adorner);
        adorner.Layer = layer;
    }

    /// <summary>祖先に不透明度 0 の要素があるか（そこに置かれた中身は見えないが、AdornerLayer の飾りは見えてしまう）。</summary>
    public static bool IsInInvisibleHost(DependencyObject element)
    {
        for (var node = VisualTreeHelper.GetParent(element); node is not null; node = VisualTreeHelper.GetParent(node))
            if (node is UIElement { Opacity: <= 0 })
                return true;
        return false;
    }

    private static void Hide(FrameAdorner adorner)
    {
        adorner.Layer?.Remove(adorner);
        adorner.Layer = null;
    }

    private sealed class FrameAdorner : Adorner
    {
        private static readonly DependencyProperty GroundProperty = DependencyProperty.Register(
            "Ground", typeof(Brush), typeof(FrameAdorner), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

        private readonly Border _frame;

        public AdornerLayer? Layer { get; set; }

        public FrameAdorner(UIElement adorned) : base(adorned)
        {
            IsHitTestVisible = false;
            _frame = new Border
            {
                BorderThickness = new Thickness(1),
                CornerRadius = new System.Windows.CornerRadius(CornerRadius),
                IsHitTestVisible = false,
            };
            _frame.SetResourceReference(Border.BorderBrushProperty, "Border");
            AddVisualChild(_frame);
            SetResourceReference(GroundProperty, "ActivityBarBg");
        }

        protected override void OnRender(DrawingContext drawingContext)
        {
            if (GetValue(GroundProperty) is Brush ground && RenderSize is { Width: > 0, Height: > 0 })
                drawingContext.DrawGeometry(ground, null, CornerGeometry(RenderSize));
        }

        protected override int VisualChildrenCount => 1;
        protected override Visual GetVisualChild(int index) => _frame;

        protected override Size MeasureOverride(Size constraint)
        {
            _frame.Measure(AdornedElement.RenderSize);
            return AdornedElement.RenderSize;
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            _frame.Arrange(new Rect(AdornedElement.RenderSize));
            return finalSize;
        }
    }
}
