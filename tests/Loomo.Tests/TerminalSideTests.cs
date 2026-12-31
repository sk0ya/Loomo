using System.IO;
using System.Text.Json;
using System.Windows;
using sk0ya.Loomo.App.Input;
using sk0ya.Loomo.App.Layout;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.App.Views;
using sk0ya.Loomo.Core.Harness;
using sk0ya.Loomo.Services;
using Xunit;

namespace sk0ya.Loomo.Tests;

/// <summary>Terminal ペインの右側に出すターミナルサポート（§39.6）：開閉・幅・タブの覚え方、狭いときの最小幅、
/// 方向キーでの行き来、廃止したペインがドックと袖に並ばないこと。</summary>
[Collection(WpfViewTests.Name)]
public class TerminalSideTests(WpfViewHost host)
{
    private static TerminalSideViewModel Side()
    {
        var root = Path.Combine(Path.GetTempPath(), "loomo-terminal-side-" + Guid.NewGuid().ToString("N"));
        var workspace = new FakeWorkspaceService(root);
        return new TerminalSideViewModel(new HarnessPaneViewModel(
            new HarnessAnalyzer(workspace, Path.Combine(root, "projects")), workspace, new HarnessReviewStore(Path.Combine(root, "data"))));
    }

    [Fact]
    public void Starts_closed_at_half_on_the_live_tab()
    {
        var side = Side();
        side.Restore(null);
        Assert.False(side.IsOpen);
        Assert.Equal(0.5, side.Ratio);
        Assert.True(side.IsLive);
    }

    [Fact]
    public void Exactly_one_tab_is_selected()
    {
        var side = Side();
        side.IsConfig = true;
        Assert.Equal((false, false, true), (side.IsLive, side.IsAnalysis, side.IsConfig));
        side.IsAnalysis = true;
        Assert.Equal((false, true, false), (side.IsLive, side.IsAnalysis, side.IsConfig));
        side.IsAnalysis = false;   // RadioButton が外れる側に書く値は、選択を変えない
        Assert.True(side.IsAnalysis);
        side.IsLive = true;
        Assert.Equal((true, false, false), (side.IsLive, side.IsAnalysis, side.IsConfig));
    }

    /// <summary>中身の DataContext は置き場ごとに差し替わる。それでもタブどおりに片方だけが見える。</summary>
    [Fact]
    public void Only_the_selected_content_is_visible_even_with_its_own_data_context() => host.Run(() =>
    {
        var side = Side();
        var view = new TerminalSideView { DataContext = side };
        view.SupportHost.DataContext = new TerminalSupportViewModel();
        view.HarnessHost.DataContext = side.Harness;
        var window = new Window { Content = view, Width = 500, Height = 400 };
        try
        {
            window.ShowOffscreen();
            Assert.Equal((true, false), (view.SupportHost.IsVisible, view.HarnessHost.IsVisible));
            side.IsAnalysis = true;
            Assert.Equal((false, true), (view.SupportHost.IsVisible, view.HarnessHost.IsVisible));
            side.IsLive = true;
            Assert.Equal((true, false), (view.SupportHost.IsVisible, view.HarnessHost.IsVisible));
        }
        finally { window.Close(); }
    });

    /// <summary>ハーネスの側でタブが変わったら、帯の印も付いてくる。</summary>
    [Fact]
    public void Tab_marks_follow_the_harness()
    {
        var side = Side();
        side.IsAnalysis = true;
        var changed = new List<string?>();
        side.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        side.Harness.SelectedTab = HarnessPaneViewModel.TabConfig;
        Assert.True(side.IsConfig);
        Assert.Contains(nameof(side.IsAnalysis), changed);
        Assert.Contains(nameof(side.IsConfig), changed);
    }

    [Fact]
    public void Opening_the_harness_returns_to_the_tab_seen_last()
    {
        var side = Side();
        side.IsConfig = true;
        side.Open(harness: false);
        side.Open(harness: true);
        Assert.True(side.IsOpen);
        Assert.True(side.IsConfig);
    }

    [Fact]
    public void State_round_trips_and_restoring_does_not_ask_to_save()
    {
        var side = Side();
        side.Open(harness: true);
        side.Ratio = 0.35;
        var json = JsonSerializer.Serialize(new WorkspaceSnapshot { TerminalSide = side.Capture() });

        var restored = Side();
        var saves = 0;
        restored.StateChanged += (_, _) => saves++;
        restored.Restore(JsonSerializer.Deserialize<WorkspaceSnapshot>(json)!.TerminalSide);

        Assert.True(restored.IsOpen);
        Assert.True(restored.ShowsHarness);
        Assert.Equal(0.35, restored.Ratio);
        Assert.Equal(0, saves);
        restored.IsOpen = false;
        Assert.Equal(1, saves);
    }

    /// <summary>ブラウザサポート（§41.1.1）も同じ覚え方。前の版の保存データには無く、閉じた状態から始まる。</summary>
    [Fact]
    public void Browser_side_round_trips_and_old_data_starts_closed()
    {
        var side = new PaneSideViewModel { IsOpen = true, Ratio = 0.3 };
        var json = JsonSerializer.Serialize(new WorkspaceSnapshot { BrowserSide = side.Capture() });

        var restored = new PaneSideViewModel();
        var saves = 0;
        restored.StateChanged += (_, _) => saves++;
        restored.Restore(JsonSerializer.Deserialize<WorkspaceSnapshot>(json)!.BrowserSide);
        Assert.Equal((true, 0.3), (restored.IsOpen, restored.Ratio));

        restored.Restore(JsonSerializer.Deserialize<WorkspaceSnapshot>("{}")!.BrowserSide);
        Assert.Equal((false, 0.5), (restored.IsOpen, restored.Ratio));
        Assert.Equal(0, saves);
    }

    [Theory]
    [InlineData(0.0, 0.1)]
    [InlineData(1.0, 0.9)]
    [InlineData(double.NaN, 0.5)]
    public void Ratio_never_hides_either_side(double value, double expected)
    {
        var side = Side();
        side.Ratio = value;
        Assert.Equal(expected, side.Ratio);
    }

    [Theory]
    [InlineData(1000)]
    [InlineData(300)]
    [InlineData(0)]
    public void Minimum_widths_always_fit_in_the_pane(double available)
    {
        var (terminal, side) = PaneSideLayout.MinWidths(available);
        Assert.True(terminal + side <= available);
        Assert.True(terminal >= 0 && side >= 0);
        if (available > 0)
            Assert.True(terminal > 0 && side > 0);
    }

    [Fact]
    public void Arrow_focus_moves_between_the_terminal_and_its_side()
    {
        var side = PaneFocusTarget.Viewport(PaneKind.Terminal, Guid.NewGuid());
        var terminal = PaneFocusTarget.Of(PaneKind.Terminal);
        PaneFocusCandidate[] candidates =
        [
            new(PaneFocusTarget.Of(PaneKind.Editor), new PaneLayoutRect(0, 0, 400, 600)),
            new(terminal, new PaneLayoutRect(408, 0, 300, 600)),
            new(side, new PaneLayoutRect(716, 0, 300, 600)),
        ];
        // 1 枚だけのターミナルに居るときの現在地は、そのビューポートの ID を持つ（並びの側は持たない）。
        var here = PaneFocusTarget.Viewport(PaneKind.Terminal, Guid.NewGuid());

        Assert.Equal(side, PaneFocusNavigationPolicy.FindNeighbor(candidates, here, DropZone.Right));
        Assert.Equal(terminal, PaneFocusNavigationPolicy.FindNeighbor(candidates, side, DropZone.Left));
    }

    [Theory]
    [InlineData(PaneKind.Harness)]
    [InlineData(PaneKind.TerminalSupport)]
    [InlineData(PaneKind.BrowserSupport)]
    [InlineData(PaneKind.Grabble)]
    public void Retired_panes_are_not_offered(PaneKind kind)
    {
        Assert.False(DockLayoutCoordinator.IsDockable(kind));
        Assert.DoesNotContain(kind, StageModeCoordinator.StageOrder);
    }
}
