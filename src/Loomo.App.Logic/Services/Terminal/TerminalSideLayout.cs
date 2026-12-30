using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using sk0ya.Loomo.App.ViewModels;

namespace sk0ya.Loomo.App.Services;

/// <summary>
/// Terminal ペインの中を、ターミナル｜境目｜ターミナルサポートの 3 列に割る（§39.6）。幅は割合で持つので、
/// ペインの幅が変わっても比率のまま。境目のドラッグは終わったところで割合へ写す。
/// </summary>
internal sealed class TerminalSideLayout
{
    private const double MinTerminalWidth = 160;
    private const double MinSideWidth = 240;

    private readonly TerminalSideViewModel _side;
    private readonly Grid _grid;
    private readonly GridSplitter _splitter;
    private readonly FrameworkElement _host;

    /// <param name="grid">列が 3 つ（ターミナル・境目・右側）の Grid。</param>
    public TerminalSideLayout(TerminalSideViewModel side, Grid grid, GridSplitter splitter, FrameworkElement host)
    {
        _side = side;
        _grid = grid;
        _splitter = splitter;
        _host = host;
        side.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(TerminalSideViewModel.IsOpen) or nameof(TerminalSideViewModel.Ratio))
                Apply();
        };
        grid.SizeChanged += (_, e) =>
        {
            if (e.WidthChanged)
                ApplyMinWidths();
        };
        splitter.DragCompleted += OnDragCompleted;
        splitter.MouseDoubleClick += (_, e) =>
        {
            side.Ratio = TerminalSideViewModel.DefaultRatio;
            Apply();   // 割合がもう半分のままでも、引きずった途中の幅を戻す
            e.Handled = true;
        };
        Apply();
    }

    /// <summary>両側の最小幅。ペインが狭くて両方は入らないときは、同じ割合で縮めてどちらも残す。</summary>
    public static (double Terminal, double Side) MinWidths(double available)
    {
        const double wanted = MinTerminalWidth + MinSideWidth;
        var scale = available >= wanted ? 1 : Math.Max(0, available) / wanted;
        return (MinTerminalWidth * scale, MinSideWidth * scale);
    }

    private void Apply()
    {
        var visibility = _side.IsOpen ? Visibility.Visible : Visibility.Collapsed;
        _splitter.Visibility = visibility;
        _host.Visibility = visibility;
        ApplyMinWidths();
        _grid.ColumnDefinitions[0].Width = new GridLength(_side.IsOpen ? 1 - _side.Ratio : 1, GridUnitType.Star);
        _grid.ColumnDefinitions[2].Width = _side.IsOpen ? new GridLength(_side.Ratio, GridUnitType.Star) : new GridLength(0);
    }

    private void ApplyMinWidths()
    {
        var (terminal, side) = _side.IsOpen ? MinWidths(_grid.ActualWidth - _splitter.Width) : (0, 0);
        _grid.ColumnDefinitions[0].MinWidth = terminal;
        _grid.ColumnDefinitions[2].MinWidth = side;
    }

    private void OnDragCompleted(object sender, DragCompletedEventArgs e)
    {
        var side = _grid.ColumnDefinitions[2].ActualWidth;
        var total = _grid.ColumnDefinitions[0].ActualWidth + side;
        if (total > 0)
            _side.Ratio = side / total;
    }
}
