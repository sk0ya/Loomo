using System;
using System.Linq;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.App.ViewModels;
using Xunit;

namespace sk0ya.Loomo.Tests;

/// <summary>動いているもの（§24.54）——何を拾い何を捨てるか、並び（人の番 → 実行中）、送り直すとき。</summary>
public class RunningEntriesTests
{
    private static readonly DateTime Now = new(2026, 10, 19, 3, 0, 0, DateTimeKind.Utc);

    private static RunningTerminalSource Idle(Guid id) => new(id, "pwsh", TerminalTabStatus.Empty, null);

    private static RunningTerminalSource Running(Guid id, string command)
        => new(id, "pwsh", new TerminalTabStatus(RunningCommand: command, RunningSinceUtc: Now.AddMinutes(-2)), null);

    [Fact]
    public void Idle_terminals_are_skipped() => Assert.Empty(RunningEntries.Build([Idle(Guid.NewGuid())]));

    [Fact]
    public void Attention_comes_first_then_running()
    {
        var claudeTab = Guid.NewGuid();
        var entries = RunningEntries.Build(
            [Running(Guid.NewGuid(), "npm run dev"),
             new RunningTerminalSource(claudeTab, "claude", TerminalTabStatus.Empty, ClaudeAgentState.NeedsApproval)]);

        Assert.Equal(
            [RunningEntryKind.Claude, RunningEntryKind.Terminal],
            entries.Select(e => e.Kind));
        Assert.Equal(RunningEntries.AttentionGroup, entries[0].Group);
        Assert.Equal(RunningEntryTone.Attention, entries[0].Tone);
        Assert.False(entries[0].CanStop);          // 承認待ちの Claude に Ctrl+C は送らない
        Assert.Equal("npm run dev", entries[1].Title);
        Assert.True(entries[1].CanStop);
    }

    [Fact]
    public void 中身が同じなら知らせず_開始時刻の無い行は最初に見た時刻から数える()
    {
        var vm = new RunningViewModel();
        var raised = 0;
        vm.PropertyChanged += (_, e) => raised += e.PropertyName == nameof(vm.Entries) ? 1 : 0;
        var source = new RunningTerminalSource(Guid.NewGuid(), "claude", TerminalTabStatus.Empty, ClaudeAgentState.Working);

        vm.Apply(RunningEntries.Build([source]), Now);
        vm.Apply(RunningEntries.Build([source]), Now.AddMinutes(3));

        Assert.Equal(1, raised);
        Assert.Equal(Now, Assert.Single(vm.Entries).SinceUtc);
        vm.Apply([], Now);
        Assert.Empty(vm.Entries);
        Assert.Equal(2, raised);
    }

    [Fact]
    public void Claude_whose_turn_ended_shows_the_start_of_its_last_reply()
    {
        var reply = new sk0ya.Loomo.Services.ClaudeCode.ClaudeReplyPreview("直しました。テストは全部通っています。", "直しました。テストは全部通っています。\n次はどうしますか？");
        var ended = Guid.NewGuid();
        var working = Guid.NewGuid();
        var entries = RunningEntries.Build(
            [new RunningTerminalSource(ended, "claude", TerminalTabStatus.Empty, ClaudeAgentState.TurnEnded, Reply: reply),
             new RunningTerminalSource(working, "claude", TerminalTabStatus.Empty, ClaudeAgentState.Working, Reply: reply)]);

        var turnEnded = entries.Single(e => e.Key == $"claude:{ended}");
        Assert.EndsWith(" · 直しました。テストは全部通っています。", turnEnded.Detail);
        // 質問で終わったなら、書き出しでなくその質問を出す
        var asked = RunningEntries.Build(
            [new RunningTerminalSource(ended, "claude", TerminalTabStatus.Empty, ClaudeAgentState.MaybeReply, Reply: reply with { Question = "次はどうしますか？" })]).Single();
        Assert.Equal("? 返事待ちかも · 次はどうしますか？", asked.Detail);
        Assert.Equal(RunningEntries.AttentionGroup, asked.Group);
        // 作業中は前の返事を出さない（新しいターンの途中）
        Assert.DoesNotContain("直しました", entries.Single(e => e.Key == $"claude:{working}").Detail);
    }
}

