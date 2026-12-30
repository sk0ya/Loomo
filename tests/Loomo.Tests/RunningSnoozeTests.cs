using System;
using System.Collections.Generic;
using System.Linq;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.App.ViewModels;
using Xunit;

namespace sk0ya.Loomo.Tests;

/// <summary>§24.71 動いているものの行を「あとで」に回す——下へ退けて人の番から外し、状態が変わったら戻す。</summary>
public sealed class RunningSnoozeTests
{
    private static readonly DateTime Now = new(2026, 10, 25, 3, 0, 0, DateTimeKind.Utc);

    private static RunningEntry Claude(string tab, string label, bool attention)
        => new($"claude:{tab}", RunningEntryKind.Claude, $"Claude Code — {tab}", label, Now,
            attention ? RunningEntryTone.Attention : RunningEntryTone.Normal, CanStop: !attention,
            attention ? RunningEntries.AttentionGroup : RunningEntries.RunningGroup);

    [Fact]
    public void Snoozed_row_moves_below_everything_and_leaves_the_attention_count()
    {
        var model = new RunningViewModel();
        model.Apply([Claude("a", "入力待ち", true), Claude("b", "入力待ち", true), Claude("c", "作業中", false)], Now);
        Assert.Equal(2, model.TabAttentionCount);

        model.Snooze("claude:a");

        Assert.Equal(1, model.TabAttentionCount);
        var last = model.Entries.Last();
        Assert.Equal("claude:a", last.Key);
        Assert.Equal(RunningEntries.SnoozedGroup, last.Group);
    }

    [Fact]
    public void 作業中とみなすのは_動いている_Claude_だけ()
    {
        var model = new RunningViewModel();
        model.Apply([Claude("a", "待機", false) with { CanStop = false }], Now);
        Assert.False(model.IsClaudeWorking);
        model.Apply([Claude("a", "作業中", false)], Now);
        Assert.True(model.IsClaudeWorking);
        model.Apply([Claude("a", "入力待ち", true)], Now);
        Assert.False(model.IsClaudeWorking);
    }

    [Fact]
    public void A_changed_state_brings_the_row_back()
    {
        var model = new RunningViewModel();
        model.Apply([Claude("a", "入力待ち", true)], Now);
        model.Snooze("claude:a");

        model.Apply([Claude("a", "入力待ち", true)], Now.AddMinutes(5));   // 同じ状態のまま（時間だけ経った）
        Assert.Equal(RunningEntries.SnoozedGroup, model.Entries.Single().Group);

        model.Apply([Claude("a", "作業中", false)], Now.AddMinutes(6));    // 動き出した
        Assert.NotEqual(RunningEntries.SnoozedGroup, model.Entries.Single().Group);

        model.Apply([Claude("a", "入力待ち", true)], Now.AddMinutes(9));   // また待っている＝新しい知らせ
        Assert.NotEqual(RunningEntries.SnoozedGroup, model.Entries.Single().Group);
        Assert.Equal(1, model.TabAttentionCount);
    }

    [Fact]
    public void Unsnooze_and_vanished_rows_forget_the_snooze()
    {
        var snoozed = new Dictionary<string, string>();
        var entry = Claude("a", "入力待ち", true);
        snoozed[entry.Key] = RunningEntries.SnoozeSignature(entry);

        var rows = RunningEntries.ApplySnooze([Claude("b", "作業中", false)], snoozed);   // 「あとで」にした行はもう居ない
        Assert.Equal("claude:b", Assert.Single(rows).Key);
        Assert.Empty(snoozed);

        var model = new RunningViewModel();
        model.Apply([entry], Now);
        model.Snooze("claude:a");
        model.Unsnooze("claude:a");
        Assert.NotEqual(RunningEntries.SnoozedGroup, model.Entries.Single().Group);
        Assert.Equal(1, model.TabAttentionCount);
    }


}
