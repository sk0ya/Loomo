using System.Windows;
using sk0ya.Loomo.App.Layout;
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

    private readonly Guid _editor = Guid.NewGuid();

    public string Name => "tabs";
    public string Description => "TABS（Claude の承認待ち・質問あり・返事待ちかも・終わった・待機・作業中、長い名前、タイル表示の組、複数選択）";
    public Size Size => new(340, 470);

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
        // タイル表示の組（§24.131）：映している 2 枚と、映していない 3 枚。
        _vm.AddEditorTab(_editor, @"C:\Projects\Loomo\README.md", isModified: false, isActive: true);
        var pair = Guid.NewGuid();
        var three = Guid.NewGuid();
        Rect[] halves = [new(0, 0, 8, 11), new(9, 0, 8, 11)], big = [new(0, 0, 10, 11), new(11, 0, 6, 5), new(11, 6, 6, 5)];
        _vm.SetTileMarks(new Dictionary<Guid, TabTileMark>
        {
            [_editor] = new(pair, halves, 0, true), [_ids[0]] = new(pair, halves, 1, true),
            [_ids[2]] = new(three, big, 0, false), [_ids[3]] = new(three, big, 1, false), [_ids[5]] = new(three, big, 2, false),
        });
        return new TabsView { DataContext = _vm };
    }

    private ClaudeAgentTab Agent(int index, ClaudeAgentState state) => new(_ids[index], state, null, null, null, 0,
        SinceUtc: DateTime.UtcNow - (state == ClaudeAgentState.Working ? new TimeSpan(0, 3, 12) : new TimeSpan(index, 5, 0)));

    public IEnumerable<SceneStep> Steps(FrameworkElement root) =>
    [
        new SceneStep("asking", () => _vm.SetAgentStates(
        [
            Agent(0, ClaudeAgentState.Asking), Agent(1, ClaudeAgentState.MaybeReply), Agent(2, ClaudeAgentState.MaybeReply), Agent(3, ClaudeAgentState.TurnEnded),
        ])),
        new SceneStep("tile-lit", () => _vm.LightTileOf(_vm.TerminalTabs[3])),
        new SceneStep("selected", () => _vm.SelectRange(_vm.TerminalTabs[2])),
    ];
}
