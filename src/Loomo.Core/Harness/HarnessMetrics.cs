using System;
using System.Collections.Generic;
using System.Linq;

namespace sk0ya.Loomo.Core.Harness;

/// <summary>会話の集まりの指標（§37.4）。画面には出さず、分析の材料として Claude Code に渡す。</summary>
public sealed record HarnessSummary(int RunCount, RunTokenUsage Usage, int ToolCalls, int ToolErrors, long? MedianStartupInput)
{
    public double? ToolErrorRate => ToolCalls == 0 ? null : (double)ToolErrors / ToolCalls;
}

public static class HarnessMetrics
{
    public static HarnessSummary Summarize(IEnumerable<HarnessRun> runs)
    {
        int count = 0, calls = 0, errors = 0;
        var usage = default(RunTokenUsage);
        var startups = new List<long>();
        foreach (var run in runs)
        {
            count++;
            usage += run.Usage;
            calls += run.ToolCallCountExcludingRejected;
            errors += run.ToolErrorCount;
            if (run.StartupInput is { } startup)
                startups.Add(startup);
        }
        return new HarnessSummary(count, usage, calls, errors, Median(startups));
    }

    /// <summary>
    /// 中央値（偶数個なら下側）。開始時の入力は再開したセッション（前の会話を丸ごと持ち込む）で桁違いに跳ねるので、
    /// 平均ではなく中央値で見る。空なら null。
    /// </summary>
    public static long? Median(IReadOnlyCollection<long> values)
    {
        if (values.Count == 0)
            return null;
        var sorted = values.OrderBy(v => v).ToList();
        return sorted[(sorted.Count - 1) / 2];
    }
}
