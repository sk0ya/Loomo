using System.Windows;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.App.Views;

namespace ViewHarness.Scenes;

/// <summary>TABS（サイドバー）。Claude Code の状態の行（§38.10）と複数選択（§24.130）。実物の <see cref="TabsView"/> と
/// <see cref="TabsViewModel"/>。設定は渡さないので何も書かない。</summary>
public sealed class TabsScene : IScene
{
    private TabsViewModel _vm = new();
    private readonly Guid[] _ids = Enumerable.Range(0, 6).Select(_ => Guid.NewGuid()).ToArray();

    public string Name => "tabs";
    public string Description => "TABS（Claude の承認待ち・入力待ち・待機・作業中、長い名前、複数選択）";
    public Size Size => new(340, 420);

    public FrameworkElement Build()
    {
        _vm = new TabsViewModel();   // テーマ・文字サイズごとに作り直す
        string[] titles =
        [
            "◐ Loomo の使いやすさ", "✳ Diff の色を直す", "✳ とても長い名前のターミナルのタブで見出しが行に収まらないもの", "✳ 設計を読む", "PowerShell", "pwsh",
        ];
        for (var i = 0; i < titles.Length; i++)
            _vm.AddTerminalTab(_ids[i], titles[i], isActive: i == 0);
        var now = DateTime.UtcNow;
        foreach (var id in _ids[..4])
            _vm.SetTerminalStatus(id, new TerminalTabStatus(@"C:\Projects\Loomo", null, "claude", now.AddMinutes(-12)), [@"C:\Projects\Loomo"], now);
        _vm.SetTerminalStatus(_ids[4], new TerminalTabStatus(@"C:\Projects\Loomo", null, "dotnet build", now.AddSeconds(-20)), [@"C:\Projects\Loomo"], now);
        _vm.SetAgentStates(
        [
            Agent(0, ClaudeAgentState.Working), Agent(1, ClaudeAgentState.NeedsApproval), Agent(2, ClaudeAgentState.TurnEnded), Agent(3, ClaudeAgentState.Waiting),
        ]);
        return new TabsView { DataContext = _vm };
    }

    private ClaudeAgentTab Agent(int index, ClaudeAgentState state) => new(_ids[index], state, null, null, null, 0);

    public IEnumerable<SceneStep> Steps(FrameworkElement root) =>
    [
        new SceneStep("selected", () => _vm.SelectRange(_vm.TerminalTabs[2])),
    ];
}
