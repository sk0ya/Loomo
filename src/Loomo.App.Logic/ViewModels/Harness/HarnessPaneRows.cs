using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using sk0ya.Loomo.Core.Harness;

namespace sk0ya.Loomo.App.ViewModels;

/// <summary>ハーネスペインの表示用の短い書式（数字の出し方を1か所にまとめる）。</summary>
internal static class HarnessFormat
{
    public static string Tokens(long tokens) => HarnessAnalysisPrompt.FormatTokens(tokens);

    public static string Percent(double? ratio) => ratio is { } r ? (r * 100).ToString("0.0", CultureInfo.InvariantCulture) + "%" : "—";

    public static string Date(DateTimeOffset at) => at.ToLocalTime().ToString("MM/dd", CultureInfo.InvariantCulture);

    public static string Time(DateTimeOffset? at) => at is { } t ? t.ToLocalTime().ToString("MM/dd HH:mm", CultureInfo.InvariantCulture) : "—";

    public static string Duration(TimeSpan? duration)
    {
        if (duration is not { } d)
            return "—";
        if (d.TotalHours >= 1)
            return $"{(int)d.TotalHours}時間{d.Minutes}分";
        return d.TotalMinutes >= 1 ? $"{(int)d.TotalMinutes}分" : $"{(int)d.TotalSeconds}秒";
    }

    public static string Kind(HarnessComponentKind kind) => kind switch
    {
        HarnessComponentKind.Instructions => "指示",
        HarnessComponentKind.Skill => "Skill",
        HarnessComponentKind.Agent => "エージェント",
        HarnessComponentKind.Command => "コマンド",
        HarnessComponentKind.Hook => "Hook",
        HarnessComponentKind.Workflow => "ワークフロー",
        HarnessComponentKind.Rule => "ルール",
        HarnessComponentKind.Evaluation => "評価",
        HarnessComponentKind.Settings => "設定",
        _ => kind.ToString(),
    };

    public static string Version(HarnessVersion? version)
        => version is null ? "最初の記録より前" : $"{version.ShortCommit} {version.Subject}";
}

public sealed class HarnessRunRow(HarnessRun run, HarnessVersion? version, HarnessVerdict? verdict, IReadOnlyList<HarnessTaskLink> links)
{
    private readonly IReadOnlyList<HarnessTask> tasks = links.Select(l => l.Task).ToList();

    public HarnessRun Run => run;
    public string Title => run.Title;
    public string Started => HarnessFormat.Time(run.StartedAt);
    public string Duration => HarnessFormat.Duration(run.Duration);
    public string TokensLabel => HarnessFormat.Tokens(run.Usage.Total);
    public string ErrorsLabel => run.ToolErrorCount == 0 ? "" : $"失敗 {run.ToolErrorCount}";
    public string VersionLabel => version?.ShortCommit ?? "—";
    public string VerdictLabel => verdict?.Verdict switch
    {
        HarnessVerdictKind.Accepted => "受け入れ",
        HarnessVerdictKind.Rejected => "差し戻し",
        _ => "",
    };
    public bool IsAccepted => verdict?.Verdict == HarnessVerdictKind.Accepted;
    public bool IsRejected => verdict?.Verdict == HarnessVerdictKind.Rejected;
    /// <summary>一覧に出すタスクの短い名前。タスクファイルにチケットがあればチケットの鍵を添える。</summary>
    public string TasksLabel => links.Count == 0 ? "" : string.Join(", ", links.Select(l => l.Task switch
    {
        // チケット型タスクは tickets.tsv の Status（定義の今の値）を併記する（§37.11）。作業の跡だけで結んだものは
        // 「跡」と添えて、指示に書かれたものと見分ける（§37.11.3）。
        { LocalTicket: { } local } t => WithNotes(t.Id, local.Status, l.Basis == HarnessTaskLinkBasis.Observed ? "跡" : null),
        { Ticket: { } ticket, IsTicketOnly: false } t => $"{t.Id}（{ticket.Key}）",
        var t => t.Id,
    }));

    private static string WithNotes(string id, params string?[] notes)
        => notes.OfType<string>().ToList() is { Count: > 0 } n ? $"{id}（{string.Join("・", n)}）" : id;

    /// <summary>この Run に結び付いたチケット（タスクファイル経由のものも含む）。</summary>
    public IReadOnlyList<HarnessTicketRef> Tickets { get; } = links.Select(l => l.Task.Ticket).OfType<HarnessTicketRef>()
        .DistinctBy(t => t.Key, StringComparer.OrdinalIgnoreCase).ToList();

    public bool HasTicket => Tickets.Count > 0;

    public string Detail
    {
        get
        {
            var lines = new List<string>
            {
                $"題: {run.Title}",
                $"開始: {HarnessFormat.Time(run.StartedAt)}   所要: {HarnessFormat.Duration(run.Duration)}",
                $"版: {HarnessFormat.Version(version)}（未コミットの変更は区別できない）",
                $"モデル: {(run.Models.Count == 0 ? "—" : string.Join(", ", run.Models))}",
                $"トークン: 計 {HarnessFormat.Tokens(run.Usage.Total)}（入力 {HarnessFormat.Tokens(run.Usage.Input)} ・ 出力 {HarnessFormat.Tokens(run.Usage.Output)} ・ "
                + $"キャッシュ読込 {HarnessFormat.Tokens(run.Usage.CacheRead)} ・ キャッシュ書込 {HarnessFormat.Tokens(run.Usage.CacheCreation)}）",
                $"キャッシュ読込率: {HarnessFormat.Percent(run.Usage.CacheReadRatio)}",
                $"開始時の入力: {(run.StartupInput is { } su ? HarnessFormat.Tokens(su) : "—")}（最初の応答の入力。再開したセッションは前の会話を含む）",
                $"費用: {(run.CostUsd is { } c ? "$" + c.ToString("0.00", CultureInfo.InvariantCulture) + "（CLI の記録）" : "不明（記録なし）")}",
                $"ツール: {run.ToolCallCountExcludingRejected} 回 ・ 失敗 {run.ToolErrorCount} ・ サブエージェント {run.SubagentCount}",
            };
            // 強制（フック・deny）が効いた跡（§37.12）。ツール呼び出しに付かない跡（Stop・UserPromptSubmit）は中身も出す。
            if (run.HookOutcomes.Count > 0)
            {
                lines.Add("強制: " + string.Join("・", run.HookOutcomes.GroupBy(o => o.KindLabel).Select(g => $"{g.Key} {g.Count()}")));
                var callIds = run.ToolCalls.Select(c => c.ToolUseId).OfType<string>().ToHashSet(StringComparer.Ordinal);
                foreach (var o in run.HookOutcomes.Where(o => o.ToolUseId is null || !callIds.Contains(o.ToolUseId)).Take(5))
                    lines.Add($"  {o.SourceLabel}が{o.KindLabel}{(o.Message.Length > 0 ? ": " + o.Message : "")}");
            }
            if (run.SkillsUsed.Count > 0)
                lines.Add($"Skill: {string.Join(", ", run.SkillsUsed.Distinct())}");
            if (links.Any(l => l.Basis == HarnessTaskLinkBasis.Declared))
                lines.Add($"タスク（指示に記載）: {string.Join(", ", links.Where(l => l.Basis == HarnessTaskLinkBasis.Declared).Select(l => DescribeTask(l.Task)))}");
            foreach (var l in links.Where(l => l.Basis == HarnessTaskLinkBasis.Observed))
                lines.Add($"タスク（作業の跡・指示には無い）: {DescribeTask(l.Task)} ― {l.Evidence}");
            if (verdict is not null)
                lines.Add($"判定: {VerdictLabel}（{HarnessFormat.Time(verdict.At)}）");
            if (run.Prompts.Count > 0)
                lines.Add($"最初の指示: {ClaudeTranscriptParser.Shorten(run.Prompts[0], 300)}");
            return string.Join(Environment.NewLine, lines);
        }
    }

    /// <summary>チケットだけ：「AB#1234（題）」／題が引けなければ鍵だけ。ファイル：「id（題・チケット）」。</summary>
    private static string DescribeTask(HarnessTask t) => t switch
    {
        { LocalTicket: { } local } => $"{t.Id}（{t.Title}・{DescribeLocal(local)}）",
        { IsTicketOnly: true } => t.Title == t.Id ? $"{t.Id}（チケット）" : $"{t.Id}（{t.Title}）",
        { Ticket: { } ticket } => $"{t.Id}（{t.Title}・{ticket.Key}）",
        _ => $"{t.Id}（{t.Title}）",
    };

    /// <summary>チケット型タスクの定義側の値（tickets.tsv の今の値と detail のチェックリスト。推定は混ぜない）。</summary>
    private static string DescribeLocal(HarnessLocalTicket local)
    {
        var parts = new List<string>
        {
            local.Origin switch
            {
                HarnessTicketOrigin.Meta => $"meta/{local.Group}",
                HarnessTicketOrigin.Archive => $"archive/…/{local.Group}",
                _ => $"tickets/{local.Group}",
            },
            $"状態 {local.Status ?? "不明"}（tickets.tsv の現在値）",
        };
        if (local.Type is { } type)
            parts.Add($"種類 {type}");
        parts.Add(local.AcceptanceTotal is { } total ? $"受け入れ条件 {local.AcceptanceDone}/{total}" : "受け入れ条件の節なし");
        if (local.DependIds.Count > 0)
            parts.Add($"依存 {string.Join(", ", local.DependIds)}");
        return string.Join("・", parts);
    }
}

/// <summary>ツール呼び出しの1行。<paramref name="afterwards"/> は実行の後にフックが返した・失敗した跡（§37.12）。</summary>
public sealed class HarnessCallRow(RunToolCall call, IReadOnlyList<HarnessHookOutcome>? afterwards = null)
{
    /// <summary>結果の字数をアクセント色で目立たせる目安（Claude Code が逃がす大きさに近い）。</summary>
    public const int LargeOutputChars = 20_000;

    public RunToolCall Call => call;
    public string Time => call.At is { } t ? t.ToLocalTime().ToString("HH:mm:ss", CultureInfo.InvariantCulture) : "";
    public string Tool => call.FromSubagent ? "↳ " + call.Tool : call.Tool;
    /// <summary>
    /// 止められた・指摘された呼び出しは、理由をパスより先に出す（後ろに付けると長いパスに押されて見えない）。
    /// deny の本文は「Permission to use … has been denied.」でコマンドの繰り返しなので出さない。
    /// </summary>
    public string Summary
    {
        get
        {
            var marks = Marks.ToList();
            if (marks.Count == 0)
                return call.IsError && call.ErrorHead is { } e ? $"{call.Summary}  ⟶ {e}" : call.Summary;
            return string.Join("  ", marks.Select(Describe)) + "  ←  " + call.Summary;
        }
    }

    /// <summary>止めた・指摘したの短い印（列に出す）。無ければ空。</summary>
    public string MarkLabel => string.Join("・", Marks.Select(o => o.Kind switch
    {
        HarnessHookOutcomeKind.Blocked or HarnessHookOutcomeKind.Denied => "止めた",
        HarnessHookOutcomeKind.Feedback => "指摘",
        HarnessHookOutcomeKind.TimedOut => "時間切れ",
        _ => "フック失敗",
    }).Distinct());

    public string MarkTip => string.Join(Environment.NewLine, Marks.Select(o => $"{o.SourceLabel}が{o.KindLabel}"
        + (o.Message.Length > 0 && o.Kind != HarnessHookOutcomeKind.Denied ? ": " + o.Message : "")));

    public bool IsStopped => call.StoppedBy is not null;

    private IEnumerable<HarnessHookOutcome> Marks
        => (call.StoppedBy is { } s ? new[] { s } : []).Concat(afterwards ?? []);

    private static string Describe(HarnessHookOutcome o)
        => o.Kind == HarnessHookOutcomeKind.Denied || o.Message.Length == 0 ? o.SourceLabel : $"{o.Message}（{o.SourceLabel}）";

    public string CharsLabel => call.ResultChars > 0 ? $"{call.ResultChars:N0} 字" : "";
    public bool IsError => call.IsError;
    public bool IsLarge => call.OutputPersisted || call.ResultChars >= LargeOutputChars;
}

/// <summary>
/// 構成タブの1行（設定されているもの＋観測された使用）。構成要素の行と、強制（フック・禁止・確認、§37.12）の行がある。
/// 強制の行は効く範囲ではなく「強制」の見出しの下にまとめる（守らせる仕組みを1か所で見られるように）。
/// </summary>
public sealed class HarnessConfigRow
{
    /// <summary>強制の行の見出し。一覧の先頭に出る。</summary>
    public const string EnforcementGroup = "強制（フック・禁止・確認）— 文章の指示ではなく Claude Code が守らせるもの";

    public HarnessConfigRow(HarnessComponent component, string usage, string displayPath)
    {
        Key = component.Id;
        KindLabel = HarnessFormat.Kind(component.Kind);
        Name = component.Name;
        ScopeLabel = component.UserScope ? "ユーザー全体（~/.claude）— どのワークスペースにも効く" : "このワークスペース";
        Usage = usage;
        PathLabel = displayPath;
        OpenPath = component.Path;
        Tip = component.Path;
    }

    /// <summary>強制の行（<paramref name="openPath"/> が null なら開くものが無い説明の行）。</summary>
    public HarnessConfigRow(string key, string kindLabel, string name, string usage, string pathLabel, string? openPath, int line, string tip)
    {
        Key = key;
        KindLabel = kindLabel;
        Name = name;
        ScopeLabel = EnforcementGroup;
        Usage = usage;
        PathLabel = pathLabel;
        OpenPath = openPath;
        OpenLine = line;
        Tip = tip;
    }

    /// <summary>更新を跨いで選択を戻すための鍵。</summary>
    public string Key { get; }
    public string KindLabel { get; }
    public string Name { get; }
    /// <summary>見出し：このワークスペース／ユーザー全体（<c>~/.claude</c>）／強制。</summary>
    public string ScopeLabel { get; }
    public string Usage { get; }
    public string PathLabel { get; }
    /// <summary>開くとエディタで開くファイルと行（1始まり、0 なら先頭）。</summary>
    public string? OpenPath { get; }
    public int OpenLine { get; }
    public string Tip { get; }
}

public sealed class HarnessVersionRowViewModel(HarnessVersionRow row)
{
    /// <summary>単発の良い結果で判断しないための目安（§37.6）。</summary>
    public const int FewRunsThreshold = 3;

    public string VersionLabel => HarnessFormat.Version(row.Version);
    public string DateLabel => row.Version is { } v ? v.At.ToLocalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : "";
    public string RunsLabel => row.Summary.RunCount.ToString(CultureInfo.InvariantCulture);
    public string VerdictsLabel => $"{row.Summary.Accepted} ／ {row.Summary.Rejected}";
    public string TokensPerAcceptedLabel => row.Summary.TokensPerAccepted is { } t ? HarnessFormat.Tokens(t) : "受け入れなし";
    public string TokensPerRunLabel => row.Summary.TokensPerRun is { } t ? HarnessFormat.Tokens(t) : "—";
    public string ErrorRateLabel => HarnessFormat.Percent(row.Summary.ToolErrorRate);
    public string StartupInputLabel => row.Summary.MedianStartupInput is { } t ? HarnessFormat.Tokens(t) : "—";
    public string Note => row.Summary.RunCount < FewRunsThreshold ? "試行が少ない" : "";
}

/// <summary>期間の選択肢。</summary>
public sealed record HarnessPeriodOption(int Days, string Label);
