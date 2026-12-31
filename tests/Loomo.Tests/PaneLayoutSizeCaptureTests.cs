using System.Windows;
using System.Windows.Controls;
using sk0ya.Loomo.App.Layout;
using sk0ya.Loomo.App.Services;

namespace sk0ya.Loomo.Tests;

/// <summary>画面の実寸を分割木の比率へ取り込む。しまってあるペインの比率も一緒に動かさないと、出し直すたびに細くなる。</summary>
public class PaneLayoutSizeCaptureTests
{
    [Fact]
    public void しまってあるペインの割合は_隣が広がっても変わらない()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var rows = new PaneSplit { Orientation = SplitKind.Rows };
                var grid = new Grid();
                rows.Children.Add(new PaneLeaf { Kind = PaneKind.Editor, Weight = 200, TrackIndex = 0 });
                rows.Children.Add(new PaneLeaf { Kind = PaneKind.Terminal, Weight = 200, TrackIndex = 1 });
                rows.Children.Add(new PaneLeaf { Kind = PaneKind.Grabble, Weight = 200, Hidden = true });
                grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(300, GridUnitType.Star) });
                grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(300, GridUnitType.Star) });
                rows.Host = grid;

                PaneLayoutSizeCapture.Capture(rows);
                Assert.Equal([300, 300, 300], rows.Children.Select(child => child.Weight));

                PaneLayoutSizeCapture.Capture(rows);   // 続けて取り込んでも増えない
                Assert.Equal(300, rows.Children[2].Weight);
            }
            catch (Exception ex) { failure = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        Assert.Null(failure);
    }
}
