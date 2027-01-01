using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.App.ViewModels;
using Terminal.Tabs;

namespace sk0ya.Loomo.Tests;

/// <summary>自分の番のターミナルを TABS の行で見分け、1 打で移る（§38.10）。</summary>
public sealed class ClaudeWaitingTabsTests
{
    private static readonly Guid Tab = Guid.NewGuid();

    private static ProgramStatusRecord Claude(ProgramStatusState state, ProgramStatusKind kind = ProgramStatusKind.None)
        => new("", state, kind, null, "claude-code", null, null, DateTimeOffset.Now);

    private static ClaudeAgentTab Agent(Guid id, ClaudeAgentState state) => new(id, state, null, null, null, 0);

    [Fact]
    public void ペインを見ていても裏のタブで終わったターンは未読になる()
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
    public void 質問の申告は承認待ちと分け答えるまで残る()
    {
        var sut = new PaneActivityTracker();
        sut.TerminalProgramStatusChanged(Tab, [Claude(ProgramStatusState.Blocked, ProgramStatusKind.Question)], paneWatched: false);
        sut.TerminalAgentNeedsApproval(Tab, paneWatched: false);   // 同じダイアログでフックも来る。種類は申告のまま
        Assert.Equal(ClaudeAgentState.Asking, sut.AgentTabs().Single().State);
        Assert.Equal(PaneActivityKind.AgentAsking, sut.AggregateTerminal(out _));
        Assert.False(sut.MarkTabSeen(Tab));
        Assert.Equal(ClaudeAgentState.Asking, sut.AgentTabs().Single().State);

        // 答えた直後に別の道具の許可を求める：種類だけが変わっても引き直す
        Assert.True(sut.TerminalProgramStatusChanged(Tab, [Claude(ProgramStatusState.Blocked, ProgramStatusKind.Permission)], paneWatched: false).Claude.ShouldRefresh);
        Assert.Equal(ClaudeAgentState.NeedsApproval, sut.AgentTabs().Single().State);
        Assert.Equal(PaneActivityKind.AgentApproval, sut.AggregateTerminal(out _));

        sut.TerminalProgramStatusChanged(Tab, [Claude(ProgramStatusState.Done)], paneWatched: true);
        Assert.Equal(ClaudeAgentState.Waiting, sut.AgentTabs().Single().State);
    }

    [Fact]
    public void 質問で終わった返事は見ても次の頼みごとまで残る()
    {
        var asks = new sk0ya.Loomo.Services.ClaudeCode.ClaudeReplyPreview("案は 2 つです。", "案は 2 つです。", "どちらにしますか？");
        var sut = new PaneActivityTracker();
        sut.TerminalCommandChanged(Tab, commandExecuted: true, commandDone: false, null, paneWatched: false);
        sut.TerminalTitleChanged(Tab, "◐ Fix", paneWatched: false);
        sut.SetAgentReply(Tab, asks);
        Assert.Equal(ClaudeAgentState.Working, sut.AgentTabs().Single().State);   // Stop のフックは終わりの印より先に来る
        sut.TerminalTitleChanged(Tab, "✳ Fix", paneWatched: false);
        Assert.Equal(ClaudeAgentState.MaybeReply, sut.AgentTabs().Single().State);
        Assert.Equal(PaneActivityKind.AgentMaybeReply, sut.AggregateTerminal(out _));

        sut.MarkTabSeen(Tab);
        Assert.Equal(ClaudeAgentState.MaybeReply, sut.AgentTabs().Single().State);
        sut.SetAgentReply(Tab, null);   // 次の頼みごと
        Assert.Equal(ClaudeAgentState.Waiting, sut.AgentTabs().Single().State);

        // claude を抜けたら、次に起こした claude へ持ち越さない
        sut.SetAgentReply(Tab, asks);
        sut.TerminalCommandChanged(Tab, commandExecuted: false, commandDone: true, 0, paneWatched: true);
        sut.TerminalTitleChanged(Tab, "✳ Claude Code", paneWatched: true);
        Assert.Equal(ClaudeAgentState.Waiting, sut.AgentTabs().Single().State);
    }

    [Fact]
    public void 返事待ちかもは_見たら箱のタブの数から外れ_一覧には残る()
    {
        var asks = new sk0ya.Loomo.Services.ClaudeCode.ClaudeReplyPreview("案は 2 つです。", "案は 2 つです。", "どちらにしますか？");
        var sut = new PaneActivityTracker();
        var running = new RunningViewModel();
        void Refresh()
        {
            var agent = sut.AgentTabs().Single();
            running.Apply(RunningEntries.Build(
                [new RunningTerminalSource(Tab, "claude", TerminalTabStatus.Empty, agent.State, Reply: sut.AgentReplyOf(Tab), Unseen: agent.Unseen)]),
                DateTime.UtcNow);
        }
        sut.TerminalTitleChanged(Tab, "◐ Fix", paneWatched: false);
        sut.SetAgentReply(Tab, asks);
        sut.TerminalTitleChanged(Tab, "✳ Fix", paneWatched: false);
        Refresh();
        Assert.Equal((1, 1), (running.Entries.Count(e => e.Tone == RunningEntryTone.Attention), running.TabAttentionCount));

        Assert.True(sut.MarkTabSeen(Tab));
        Refresh();
        Assert.Equal((1, 0), (running.Entries.Count(e => e.Tone == RunningEntryTone.Attention), running.TabAttentionCount));

        // 承認待ちは、見ても答えるまで数える
        sut.TerminalProgramStatusChanged(Tab, [Claude(ProgramStatusState.Blocked)], paneWatched: true, tabWatched: true);
        sut.MarkTabSeen(Tab);
        Refresh();
        Assert.Equal((1, 1), (running.Entries.Count(e => e.Tone == RunningEntryTone.Attention), running.TabAttentionCount));
    }

    [Fact]
    public void 待ちを順に巡り端で先頭へ戻る()
    {
        Guid approval = Guid.NewGuid(), ended = Guid.NewGuid(), idle = Guid.NewGuid();
        Guid asking = Guid.NewGuid(), maybe = Guid.NewGuid();
        ClaudeAgentTab[] agents = [Agent(approval, ClaudeAgentState.NeedsApproval), Agent(asking, ClaudeAgentState.Asking), Agent(maybe, ClaudeAgentState.MaybeReply), Agent(ended, ClaudeAgentState.TurnEnded), Agent(idle, ClaudeAgentState.Waiting)];

        Assert.Equal(approval, ClaudeAgentsFeature.NextWaiting(agents, idle));
        Assert.Equal(approval, ClaudeAgentsFeature.NextWaiting(agents, null));
        Assert.Equal(asking, ClaudeAgentsFeature.NextWaiting(agents, approval));
        Assert.Equal(maybe, ClaudeAgentsFeature.NextWaiting(agents, asking));
        Assert.Equal(ended, ClaudeAgentsFeature.NextWaiting(agents, maybe));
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

    [Fact]
    public void 行は状態になってからの時間を出す_秒は作業中だけ()
    {
        var now = new DateTime(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var row = new TabEntryViewModel(Tab, TabEntryKind.Terminal, "Fix", false) { TerminalPlace = "Loomo (main)" };
        string? Summary(ClaudeAgentState state, TimeSpan? elapsed)
        {
            row.SetAgent(Agent(Tab, state) with { SinceUtc = now - elapsed }, now);
            return row.RowSummary;
        }

        Assert.Equal(" 3分12秒 · Loomo (main)", Summary(ClaudeAgentState.Working, new(0, 3, 12)));
        Assert.Equal(" 5分 · Loomo (main)", Summary(ClaudeAgentState.NeedsApproval, new(0, 5, 40)));
        Assert.Equal(" 2時間 · Loomo (main)", Summary(ClaudeAgentState.Waiting, new(2, 5, 40)));
        Assert.Equal(" 3日 · Loomo (main)", Summary(ClaudeAgentState.Waiting, new(75, 0, 0)));
        Assert.Equal(" · Loomo (main)", Summary(ClaudeAgentState.NeedsApproval, new(0, 0, 40)));
        Assert.Equal(" · Loomo (main)", Summary(ClaudeAgentState.Working, null));   // いつからか分からない
    }

    [Fact]
    public void 時間は状態が移ったときだけ数え直す()
    {
        var start = new DateTime(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var now = start;
        var sut = new PaneActivityTracker(() => now);
        int? Since() => sut.AgentTabs().Single().SinceUtc is { } since ? (int)(since - start).TotalMinutes : null;
        void At(int minute, Action act) { now = start.AddMinutes(minute); act(); }

        sut.TerminalCommandChanged(Tab, commandExecuted: true, commandDone: false, exitCode: null, paneWatched: true);
        At(1, () => sut.TerminalTitleChanged(Tab, "◐ Fix", paneWatched: false));
        At(2, () => sut.TerminalTitleChanged(Tab, "◑ Fix", paneWatched: false));   // 印が回っただけ
        Assert.Equal(1, Since());
        At(3, () => sut.TerminalProgramStatusChanged(Tab, [Claude(ProgramStatusState.Blocked)], paneWatched: false));
        Assert.Equal((ClaudeAgentState.NeedsApproval, 3), (sut.AgentTabs().Single().State, Since()));
        At(4, () => sut.TerminalProgramStatusChanged(Tab, [Claude(ProgramStatusState.Working)], paneWatched: false));
        Assert.Equal(4, Since());
        At(5, () => sut.TerminalProgramStatusChanged(Tab, [Claude(ProgramStatusState.Done)], paneWatched: false));
        Assert.Equal((ClaudeAgentState.TurnEnded, 5), (sut.AgentTabs().Single().State, Since()));
        At(6, () => sut.MarkTabSeen(Tab));   // 見ただけでは数え直さない
        Assert.Equal((ClaudeAgentState.Waiting, 5), (sut.AgentTabs().Single().State, Since()));
    }

    [Fact]
    public void 繋ぎ直したタブの時間は_Claude_の記録から取り_無ければ出さない()
    {
        var since = new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var sut = new PaneActivityTracker();
        sut.TerminalTitleChanged(Tab, "◐ Fix", paneWatched: false);   // claude を打つところは見ていない
        Assert.Null(sut.AgentTabs().Single().SinceUtc);

        sut.TerminalAgentDiscovered(Tab, "s1", null, ClaudeCodeStatus.Idle, since);   // 別の状態の時刻は使わない
        Assert.Null(sut.AgentTabs().Single().SinceUtc);
        Assert.True(sut.TerminalAgentDiscovered(Tab, "s1", null, ClaudeCodeStatus.Working, since).ShouldRefresh);
        Assert.Equal(since.UtcDateTime, sut.AgentTabs().Single().SinceUtc);

        var parsed = sk0ya.Loomo.Services.ClaudeCode.ClaudeLiveSessions.Parse(
            $$"""{"pid":1,"sessionId":"s1","cwd":"C:\\ws","status":"busy","statusUpdatedAt":{{since.ToUnixTimeMilliseconds()}}}""");
        Assert.Equal(since, parsed!.StatusSince);
    }
}
