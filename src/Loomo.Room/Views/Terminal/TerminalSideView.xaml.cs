using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace sk0ya.Loomo.App.Views;

/// <summary>Terminal ペインの右側（§39.6）。タブの帯と、「会話・出力」「分析・構成」の置き場だけを持つ。
/// 中身の View は初めて見えたときに外から据える（<see cref="SupportHost"/>・<see cref="HarnessHost"/>）。</summary>
public partial class TerminalSideView : UserControl
{
    public TerminalSideView()
    {
        InitializeComponent();
        Header.SizeChanged += (_, _) => PlaceHarnessTools();
        HarnessTools.SizeChanged += (_, _) => PlaceHarnessTools();
    }

    /// <summary>期間と読み直しを、タブと並べて入れば右端に、入らなければ下の段に置く。</summary>
    private void PlaceHarnessTools()
    {
        var tabs = Tabs.Children.OfType<FrameworkElement>()
            .Sum(tab => tab.ActualWidth + tab.Margin.Left + tab.Margin.Right);
        var fits = tabs + HarnessTools.ActualWidth + HarnessTools.Margin.Left <= Header.ActualWidth;
        DockPanel.SetDock(HarnessTools, fits ? Dock.Right : Dock.Bottom);
    }

    /// <summary>「会話・出力」の置き場。見えているかどうかが、そのまま引き直すかどうかになる。</summary>
    public ContentControl SupportHost => SupportContent;

    /// <summary>「分析」「構成」の置き場。</summary>
    public ContentControl HarnessHost => HarnessContent;
}
