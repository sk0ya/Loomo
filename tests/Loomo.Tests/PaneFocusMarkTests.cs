using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using sk0ya.Loomo.App.Services;

namespace sk0ya.Loomo.Tests;

/// <summary>
/// 焦点のペインの印（<see cref="PaneFocusMark"/>）は、ペインを付け替えたあとも元の場所に取り残されない。
/// 2026-12-26：起動直後のレイアウトの組み直しでペインが別の親へ移ると、外すときに「いまペインのいる層」を
/// 引き直していたため、印を載せた元の層から外れず、何も無い所に赤い枠が残った。
/// </summary>
[Collection(WpfViewTests.Name)]
public class PaneFocusMarkTests
{
    private readonly WpfViewHost _host;

    public PaneFocusMarkTests(WpfViewHost host) => _host = host;

    [Fact]
    public void ペインを別の層へ付け替えても_前の層に印が残らない()
    {
        _host.Run(() =>
        {
            var oldHost = new Grid();
            var newHost = new Grid();
            var oldDecorator = new AdornerDecorator { Child = oldHost };
            var newDecorator = new AdornerDecorator { Child = newHost };
            var root = new StackPanel();
            root.Children.Add(oldDecorator);
            root.Children.Add(newDecorator);
            var window = new Window { Content = root, Width = 400, Height = 300 };
            window.ShowOffscreen();
            try
            {
                var pane = new Border { Width = 100, Height = 50 };
                oldHost.Children.Add(pane);
                window.UpdateLayout();
                Pump();

                var mark = new PaneFocusMark();
                mark.MoveTo(pane);
                var oldLayer = oldDecorator.AdornerLayer;
                Assert.NotNull(oldLayer.GetAdorners(pane));

                // レイアウトの組み直し：ペインが別の親（別の層）へ移る。
                oldHost.Children.Remove(pane);
                newHost.Children.Add(pane);
                window.UpdateLayout();
                Pump();

                mark.MoveTo(pane, force: true);

                Assert.Empty(AdornersIn(oldLayer));
                Assert.Single(AdornersIn(newDecorator.AdornerLayer));
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void 外すと_載せた層から消える()
    {
        _host.Run(() =>
        {
            var host = new Grid();
            var decorator = new AdornerDecorator { Child = host };
            var window = new Window { Content = decorator, Width = 300, Height = 200 };
            window.ShowOffscreen();
            try
            {
                var pane = new Border { Width = 100, Height = 50 };
                host.Children.Add(pane);
                window.UpdateLayout();
                Pump();

                var mark = new PaneFocusMark();
                mark.MoveTo(pane);
                Assert.Single(AdornersIn(decorator.AdornerLayer));
                host.Children.Remove(pane);   // 外す前にペインが木から外れていても
                mark.Remove();

                Assert.Empty(AdornersIn(decorator.AdornerLayer));
            }
            finally
            {
                window.Close();
            }
        });
    }

    /// <summary>袖の縮小の描画元（不透明度 0 の置き場）に居る板には縁を出さず、舞台へ出たら出す。
    /// 2026-12-26：置き場に居る Diff ペインの縁と焦点の印が、何も無い所に浮いて見えていた。</summary>
    [Fact]
    public void 不透明度0の置き場に居る板には縁を出さず_出たら出す()
    {
        _host.Run(() =>
        {
            var stage = new Grid();
            var parking = new Grid { Opacity = 0 };
            var root = new Grid();
            root.Children.Add(stage);
            root.Children.Add(parking);
            var decorator = new AdornerDecorator { Child = root };
            var window = new Window { Content = decorator, Width = 400, Height = 300 };
            window.ShowOffscreen();
            try
            {
                var board = new Border { Width = 100, Height = 50 };
                parking.Children.Add(board);
                window.UpdateLayout();
                Pump();
                RoomBoard.Attach(board);
                Assert.True(RoomBoard.IsInInvisibleHost(board));
                Assert.Empty(AdornersIn(decorator.AdornerLayer));

                parking.Children.Remove(board);
                stage.Children.Add(board);
                window.UpdateLayout();
                Pump();

                Assert.False(RoomBoard.IsInInvisibleHost(board));
                Assert.Single(AdornersIn(decorator.AdornerLayer));
            }
            finally
            {
                window.Close();
            }
        });
    }

    /// <summary>角丸の Clip は板ごとに中間の描画先を作り、メモリを約 10MB 使う（§31.22）。角は外側だけを塗る。</summary>
    [Fact]
    public void 板の角は切り抜かず_丸みの外側だけを塗る()
    {
        _host.Run(() =>
        {
            var board = new Border { Width = 100, Height = 50 };
            var window = new Window { Content = new AdornerDecorator { Child = board }, Width = 400, Height = 300 };
            window.ShowOffscreen();
            try
            {
                RoomBoard.Attach(board);
                Pump();
                Assert.Null(board.Clip);
            }
            finally
            {
                window.Close();
            }

            var corners = RoomBoard.CornerGeometry(new Size(100, 50));
            Assert.Equal(new Rect(0, 0, 100, 50), corners.Bounds);
            foreach (var (x, y) in new[] { (0.5, 0.5), (99.5, 0.5), (99.5, 49.5), (0.5, 49.5) })
                Assert.True(corners.FillContains(new Point(x, y)));
            foreach (var (x, y) in new[] { (3.0, 3.0), (97, 3), (97, 47), (3, 47), (50, 25), (50, 0.5) })
                Assert.False(corners.FillContains(new Point(x, y)));
        });
    }

    /// <summary>Loaded を通す（印は読み込み済みの要素にしか載らない）。</summary>
    private static void Pump()
    {
        var frame = new System.Windows.Threading.DispatcherFrame();
        System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(
            System.Windows.Threading.DispatcherPriority.Background, () => frame.Continue = false);
        System.Windows.Threading.Dispatcher.PushFrame(frame);
    }

    private static IEnumerable<Adorner> AdornersIn(AdornerLayer layer)
    {
        for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(layer); i++)
            if (System.Windows.Media.VisualTreeHelper.GetChild(layer, i) is Adorner adorner)
                yield return adorner;
    }
}
