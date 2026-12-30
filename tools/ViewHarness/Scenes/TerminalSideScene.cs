using System.Windows;
using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.App.Views;

namespace ViewHarness.Scenes;

/// <summary>Terminal ペインの右側（§39.6）：タブの帯と、ペインの半分の幅に収めたハーネスの「分析」「構成」。
/// 中身は <see cref="HarnessPaneScene"/> と同じ材料を使う。</summary>
public sealed class TerminalSideScene : IScene
{
    private readonly HarnessPaneScene _harness = new();
    private TerminalSideViewModel? _side;

    public string Name => "terminal-side";
    public string Description => "Terminal ペインの右側：会話・出力・分析・構成のタブと、狭い幅での分析（上下に積む）・構成（2 行）";
    public Size Size => new(460, 640);

    public FrameworkElement Build()
    {
        var harness = (HarnessPaneView)_harness.Build();
        ((HarnessPaneViewModel)harness.DataContext).Restore(null);   // 期間を既定にする（本体ではワークスペースの復元がする）
        _side = new TerminalSideViewModel((HarnessPaneViewModel)harness.DataContext);
        var view = new TerminalSideView { DataContext = _side };
        view.SupportHost.Content = new TerminalSupportPaneView { DataContext = new TerminalSupportViewModel() };
        view.HarnessHost.Content = harness;
        return view;
    }

    public IEnumerable<SceneStep> Steps(FrameworkElement root) =>
    [
        new SceneStep("analysis", () => _side!.IsAnalysis = true),
        .. _harness.Steps(root),
    ];
}
