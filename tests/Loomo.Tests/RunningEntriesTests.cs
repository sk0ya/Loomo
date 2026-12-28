using System;
using System.Linq;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.Services.Lsp;
using Xunit;

namespace sk0ya.Loomo.Tests;

/// <summary>動いているもの面（§24.54）——何を拾い何を捨てるか、並び（人の番 → 実行中 → 常駐）、
/// 引き直しで行のインスタンスを使い回すこと。</summary>
public class RunningEntriesTests
{
    private static readonly DateTime Now = new(2026, 10, 19, 3, 0, 0, DateTimeKind.Utc);

    private static RunningTerminalSource Idle(Guid id) => new(id, "pwsh", TerminalTabStatus.Empty, null);

    private static RunningTerminalSource Running(Guid id, string command)
        => new(id, "pwsh", new TerminalTabStatus(RunningCommand: command, RunningSinceUtc: Now.AddMinutes(-2)), null);

    [Fact]
    public void Idle_terminals_and_stopped_servers_are_skipped()
    {
        var entries = RunningEntries.Build(
            [Idle(Guid.NewGuid())],
            [new LspServerRuntimeStatus("marksman.exe", @"C:\w", LspServerRuntimeState.Stopped, null, 0)]);

        Assert.Empty(entries);
    }

    [Fact]
    public void Attention_comes_first_then_running_then_resident()
    {
        var claudeTab = Guid.NewGuid();
        var entries = RunningEntries.Build(
            [Running(Guid.NewGuid(), "npm run dev"),
             new RunningTerminalSource(claudeTab, "claude", TerminalTabStatus.Empty, ClaudeAgentState.NeedsApproval)],
            [new LspServerRuntimeStatus(@"C:\tools\csharp-ls.exe", @"C:\work\app", LspServerRuntimeState.Ready, null, 0)]);

        Assert.Equal(
            [RunningEntryKind.Claude, RunningEntryKind.Terminal, RunningEntryKind.LanguageServer],
            entries.Select(e => e.Kind));
        Assert.Equal(RunningEntries.AttentionGroup, entries[0].Group);
        Assert.Equal(RunningEntryTone.Attention, entries[0].Tone);
        Assert.False(entries[0].CanStop);          // 承認待ちの Claude に Ctrl+C は送らない
        Assert.Equal("npm run dev", entries[1].Title);
        Assert.True(entries[1].CanStop);
        Assert.Equal("csharp-ls", entries[2].Title);
        Assert.Equal("app · 準備完了", entries[2].Detail);
        Assert.Equal(RunningEntries.ResidentGroup, entries[2].Group);
    }

    [Fact]
    public void Failed_server_is_marked_failed_with_error_in_tooltip()
    {
        var entries = RunningEntries.Build([],
            [new LspServerRuntimeStatus("pyright.exe", @"C:\w", LspServerRuntimeState.Failed, "not found", 0)]);

        var entry = Assert.Single(entries);
        Assert.Equal(RunningEntryTone.Failed, entry.Tone);
        Assert.Contains("not found", entry.ToolTip);
    }

    [Fact]
    public void View_model_reuses_rows_by_key_and_counts()
    {
        var vm = new RunningViewModel();
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();

        vm.Apply(RunningEntries.Build([Running(a, "make"), Running(b, "test")], []), Now);
        var rowA = vm.Items.Single(i => i.Key == $"terminal:{a}");
        Assert.Equal(2, vm.RunningCount);
        Assert.Equal("2分00秒", rowA.Elapsed);

        vm.Apply(RunningEntries.Build([Running(a, "make all")], []), Now.AddSeconds(5));
        Assert.Same(rowA, Assert.Single(vm.Items));
        Assert.Equal("make all", rowA.Title);
        Assert.Equal("2分05秒", rowA.Elapsed);

        vm.Apply([], Now);
        Assert.True(vm.IsEmpty);
    }

    [Fact]
    public void Reused_row_moves_to_its_new_group_even_without_a_move()
    {
        // 1 行だけだと並びは変わらず Items.Move が起きない。それでも見出しは「あなたの番」へ移ること。
        var vm = new RunningViewModel();
        var tab = Guid.NewGuid();
        vm.Apply(RunningEntries.Build(
            [new RunningTerminalSource(tab, "claude", TerminalTabStatus.Empty, ClaudeAgentState.Working)],
            []), Now);
        vm.Apply(RunningEntries.Build(
            [new RunningTerminalSource(tab, "claude", TerminalTabStatus.Empty, ClaudeAgentState.NeedsApproval)],
            []), Now);

        var group = Assert.IsAssignableFrom<System.Windows.Data.CollectionViewGroup>(Assert.Single(vm.View.Groups!));
        Assert.Equal(RunningEntries.AttentionGroup, group.Name);
    }

    [Fact]
    public void Stop_command_is_ignored_for_rows_that_cannot_stop()
    {
        var vm = new RunningViewModel();
        // 承認待ちの Claude の行は止められない（Ctrl+C を送らない）。
        vm.Apply(RunningEntries.Build(
            [new RunningTerminalSource(Guid.NewGuid(), "claude", TerminalTabStatus.Empty, ClaudeAgentState.NeedsApproval)],
            []), Now);
        var stopped = false;
        vm.StopRequested += (_, _) => stopped = true;

        vm.StopCommand.Execute(vm.Items[0]);

        Assert.False(stopped);
    }

    [Fact]
    public void Claude_whose_turn_ended_shows_the_start_of_its_last_reply()
    {
        var reply = new sk0ya.Loomo.Services.ClaudeCode.ClaudeReplyPreview("直しました。テストは全部通っています。", "直しました。テストは全部通っています。\n次はどうしますか？");
        var ended = Guid.NewGuid();
        var working = Guid.NewGuid();
        var entries = RunningEntries.Build(
            [new RunningTerminalSource(ended, "claude", TerminalTabStatus.Empty, ClaudeAgentState.TurnEnded, Reply: reply),
             new RunningTerminalSource(working, "claude", TerminalTabStatus.Empty, ClaudeAgentState.Working, Reply: reply)],
            []);

        var turnEnded = entries.Single(e => e.Key == $"claude:{ended}");
        Assert.EndsWith(" · 直しました。テストは全部通っています。", turnEnded.Detail);
        Assert.StartsWith("最後の返事:", turnEnded.ToolTip);
        Assert.Contains("次はどうしますか？", turnEnded.ToolTip);
        // 質問で終わったなら、書き出しでなくその質問を出す
        var asked = RunningEntries.Build(
            [new RunningTerminalSource(ended, "claude", TerminalTabStatus.Empty, ClaudeAgentState.MaybeReply, Reply: reply with { Question = "次はどうしますか？" })], []).Single();
        Assert.Equal("? 返事待ちかも · 次はどうしますか？", asked.Detail);
        Assert.Equal(RunningEntries.AttentionGroup, asked.Group);
        // 作業中は前の返事を出さない（新しいターンの途中）
        Assert.DoesNotContain("直しました", entries.Single(e => e.Key == $"claude:{working}").Detail);
    }
}

