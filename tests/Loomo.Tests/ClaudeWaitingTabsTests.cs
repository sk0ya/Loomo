using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.App.ViewModels;
using Terminal.Tabs;

namespace sk0ya.Loomo.Tests;

/// <summary>自分の番のターミナルを TABS の行で見分け、1 打で移る（§38.10）。</summary>
public sealed class ClaudeWaitingTabsTests
{
    private static readonly Guid Tab = Guid.NewGuid();

    private static ProgramStatusRecord Claude(ProgramStatusState state)
        => new("", state, ProgramStatusKind.None, null, "claude-code", null, null, DateTimeOffset.Now);

    private static ClaudeAgentTab Agent(Guid id, ClaudeAgentState state) => new(id, state, null, null, null, 0);

    [Fact]
    public void ペインを見ていても裏のタブで終わったターンは入力待ちになる()
    {
        var sut = new PaneActivityTracker();
        sut.TerminalTitleChanged(Tab, "◐ Fix", paneWatched: true, tabWatched: false);
        var ended = sut.TerminalTitleChanged(Tab, "✳ Fix", paneWatched: true, tabWatched: false);

        Assert.True(ended.ShouldRefresh);
        Assert.Equal(ClaudeAgentState.TurnEnded, sut.AgentTabs().Single().State);
        Assert.Equal(PaneActivityKind.None, sut.AggregateTerminal(out _));   // 袖のバッジはペイン単位のまま

        sut.MarkSeen(PaneKind.Terminal);   // ペインが出ただけでは、裏のタブは見ていない
        Assert.Equal(ClaudeAgentState.TurnEnded, sut.AgentTabs().Single().State);
        Assert.True(sut.MarkTabSeen(Tab));
        Assert.Equal(ClaudeAgentState.Waiting, sut.AgentTabs().Single().State);
        Assert.False(sut.MarkTabSeen(Tab));
    }

    [Fact]
    public void 申告のある承認待ちは見ても答えるまで残る()
    {
        var sut = new PaneActivityTracker();
        sut.TerminalProgramStatusChanged(Tab, [Claude(ProgramStatusState.Working)], paneWatched: true, tabWatched: true);
        var blocked = sut.TerminalProgramStatusChanged(Tab, [Claude(ProgramStatusState.Blocked)], paneWatched: true, tabWatched: true);
        Assert.True(blocked.Claude.ShouldRefresh);
        Assert.False(sut.MarkTabSeen(Tab));
        Assert.Equal(ClaudeAgentState.NeedsApproval, sut.AgentTabs().Single().State);

        sut.TerminalProgramStatusChanged(Tab, [Claude(ProgramStatusState.Working)], paneWatched: true, tabWatched: true);
        Assert.Equal(ClaudeAgentState.Working, sut.AgentTabs().Single().State);
    }

    [Fact]
    public void フックだけの承認待ちは裏のタブにも残りタブを見たら流れる()
    {
        var sut = new PaneActivityTracker();
        sut.TerminalTitleChanged(Tab, "✳ Fix", paneWatched: true, tabWatched: false);
        Assert.True(sut.TerminalAgentNeedsApproval(Tab, paneWatched: true, tabWatched: false));
        Assert.False(sut.TerminalAgentNeedsApproval(Tab, paneWatched: true, tabWatched: false));
        Assert.Equal(ClaudeAgentState.NeedsApproval, sut.AgentTabs().Single().State);

        Assert.True(sut.MarkTabSeen(Tab));
        Assert.Equal(ClaudeAgentState.Waiting, sut.AgentTabs().Single().State);
    }

    [Fact]
    public void 待ちを順に巡り端で先頭へ戻る()
    {
        Guid approval = Guid.NewGuid(), ended = Guid.NewGuid(), idle = Guid.NewGuid();
        ClaudeAgentTab[] agents = [Agent(approval, ClaudeAgentState.NeedsApproval), Agent(ended, ClaudeAgentState.TurnEnded), Agent(idle, ClaudeAgentState.Waiting)];

        Assert.Equal(approval, ClaudeAgentsFeature.NextWaiting(agents, idle));
        Assert.Equal(approval, ClaudeAgentsFeature.NextWaiting(agents, null));
        Assert.Equal(ended, ClaudeAgentsFeature.NextWaiting(agents, approval));
        Assert.Equal(approval, ClaudeAgentsFeature.NextWaiting(agents, ended));
        Assert.Null(ClaudeAgentsFeature.NextWaiting([Agent(approval, ClaudeAgentState.NeedsApproval)], approval));
        Assert.Null(ClaudeAgentsFeature.NextWaiting([Agent(idle, ClaudeAgentState.Waiting)], approval));
    }

    [Fact]
    public void 行は状態と場所を出し見出しの印は外す()
    {
        var row = new TabEntryViewModel(Tab, TabEntryKind.Terminal, "✳ Diff の色を直す", false)
        {
            TerminalSummary = "Loomo (main) · ▶ claude · 12分",
            TerminalPlace = "Loomo (main)",
        };
        Assert.Equal("Loomo (main) · ▶ claude · 12分", row.RowSummary);
        Assert.Equal("✳ Diff の色を直す", row.RowTitle);

        row.AgentState = ClaudeAgentState.NeedsApproval;
        Assert.Equal("● 承認待ち", row.AgentLabel);
        Assert.Equal(" · Loomo (main)", row.RowSummary);
        Assert.Equal("Diff の色を直す", row.RowTitle);

        row.AgentState = null;
        Assert.Equal("Loomo (main) · ▶ claude · 12分", row.RowSummary);
    }
}
