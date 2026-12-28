using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.Services.ClaudeCode;

namespace sk0ya.Loomo.Tests;

/// <summary>終わったターンの返事を読ませ、人の答えを待っているかを覚える（§38.12）。</summary>
public sealed class ClaudeReplyReaderTests
{
    private static readonly Guid Tab = Guid.NewGuid();

    private static PaneActivityTracker Ended()
    {
        var tracker = new PaneActivityTracker();
        tracker.TerminalCommandChanged(Tab, commandExecuted: true, commandDone: false, null, paneWatched: true);
        tracker.TerminalTitleChanged(Tab, "✳ Fix", paneWatched: true);
        return tracker;
    }

    private static ClaudeAgentState State(PaneActivityTracker tracker) => tracker.AgentTabs().Single().State;

    [Fact]
    public async Task 書き出しはすぐ出し_判定が届いたら返事待ちにする()
    {
        var tracker = Ended();
        var verdict = new TaskCompletionSource<string?>();
        var asked = new TaskCompletionSource<string>();
        using var sut = new ClaudeReplyReader(tracker, _ => true, (text, _) => { asked.SetResult(text); return verdict.Task; });
        var changed = 0;
        sut.Changed += _ => changed++;

        var reading = sut.ReadAsync(Tab, "案は 2 つです。\n番号を教えてください。", null);
        Assert.Equal("案は 2 つです。\n番号を教えてください。", await asked.Task);   // 全文を渡す
        Assert.Equal("案は 2 つです。", tracker.AgentReplyOf(Tab)!.Line);
        Assert.Equal(ClaudeAgentState.Waiting, State(tracker));

        verdict.SetResult("どの番号にしますか？");
        await reading;
        Assert.Equal(ClaudeAgentState.MaybeReply, State(tracker));
        Assert.Equal("どの番号にしますか？", tracker.AgentReplyOf(Tab)!.Question);
        Assert.Equal(2, changed);
    }

    [Fact]
    public async Task 答えが要らない_判じられないときは終わったまま()
    {
        var tracker = Ended();
        using (var sut = new ClaudeReplyReader(tracker, _ => true, (_, _) => Task.FromResult<string?>(null)))
            await sut.ReadAsync(Tab, "直しました。", null);
        Assert.Equal(ClaudeAgentState.Waiting, State(tracker));
        using (var sut = new ClaudeReplyReader(tracker, _ => true, (_, _) => throw new InvalidOperationException()))
            await sut.ReadAsync(Tab, "直しました。2", null);
        Assert.Equal(ClaudeAgentState.Waiting, State(tracker));
        Assert.Equal("直しました。2", tracker.AgentReplyOf(Tab)!.Line);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task 遅れて届いた判定は次の頼みごとや終了のあとに出さない(bool nextPrompt)
    {
        var tracker = Ended();
        var verdict = new TaskCompletionSource<string?>();
        var asked = new TaskCompletionSource<CancellationToken>();
        using var sut = new ClaudeReplyReader(tracker, _ => true, (_, cancel) => { asked.SetResult(cancel); return verdict.Task; });
        var reading = sut.ReadAsync(Tab, "進めてよいですか？", null);
        var token = await asked.Task;

        if (nextPrompt)
        {
            sut.Forget(Tab);
            Assert.True(token.IsCancellationRequested);   // 裏の claude も止める
        }
        else
            tracker.TerminalCommandChanged(Tab, commandExecuted: false, commandDone: true, 0, paneWatched: true);
        verdict.SetResult("進めてよいですか？");
        await reading;
        Assert.Null(tracker.AgentReplyOf(Tab));
    }

    [Theory]
    [InlineData("""{"needs_reply":true,"question":"進めてよいですか？"}""", "進めてよいですか？")]
    [InlineData("```json\n{\"needs_reply\": true, \"question\": \"A\\nか B か\"}\n```", "A か B か")]
    [InlineData("""{"needs_reply":true}""", "答えを求めています")]
    [InlineData("""{"needs_reply":false,"question":"残り"}""", null)]
    [InlineData("分かりません", null)]
    [InlineData("} {", null)]
    [InlineData("{壊れた}", null)]
    [InlineData(null, null)]
    public void モデルの答えを読む(string? answer, string? expected) => Assert.Equal(expected, ClaudeReplyJudge.ParseQuestion(answer));

    [Fact]
    public void 末尾だけを秘密を伏せて渡す()
    {
        var prompt = ClaudeReplyJudge.PromptFor("はじめ" + new string('あ', 5000) + "ghp_abcdefghijklmnopqrstuvwxyz0123456789AB 進めてよいですか？");
        Assert.DoesNotContain("はじめ", prompt);
        Assert.DoesNotContain("ghp_abcdefghijklmnopqrstuvwxyz0123456789AB", prompt);
        Assert.EndsWith("進めてよいですか？\n</reply>", prompt);
    }
}
