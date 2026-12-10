using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace sk0ya.Loomo.Core.Harness;

/// <summary>強制の種類（§37.12）。文章の指示と違い、Claude Code そのものが守らせる仕組み。</summary>
public enum HarnessEnforcementKind
{
    /// <summary><c>hooks</c> のコマンド1つ（イベント＋matcher＋コマンド）。</summary>
    Hook,
    /// <summary><c>permissions.deny</c> の規則1つ。</summary>
    Deny,
    /// <summary><c>permissions.ask</c> の規則1つ（人間に確かめさせる）。</summary>
    Ask,
}

/// <summary>
/// 設定ファイルに書かれた強制1つ（設定されていること、§37.2）。
/// <see cref="Rule"/> はフックならコマンド、権限なら規則の文字列（<c>Bash(rm:*)</c>）。
/// <see cref="Line"/> は設定ファイルの中でそれが書かれた行（1始まり。見つからなければ null）。
/// </summary>
public sealed record HarnessEnforcement(
    string Id,
    HarnessEnforcementKind Kind,
    string? Event,
    string? Matcher,
    string Rule,
    string SettingsPath,
    bool UserScope,
    int? Line = null)
{
    /// <summary>ツール呼び出しごとに走るイベント（matcher がツール名に掛かる）。</summary>
    public bool IsToolEvent => Event is not null && HarnessEnforcementMatch.IsToolEvent(Event);
}

/// <summary>記録に残った、強制が効いた（または失敗した）跡の種類（観測、§37.12）。</summary>
public enum HarnessHookOutcomeKind
{
    /// <summary>PreToolUse 等のフックがツール呼び出しを止めた（tool_result が <c>&lt;Event&gt;:&lt;Tool&gt; hook error: …</c>）。</summary>
    Blocked,
    /// <summary><c>permissions.deny</c> が止めた（tool_result が <c>Permission to use … has been denied.</c>）。</summary>
    Denied,
    /// <summary>フックが exit 2 で Claude に返した（<c>hook_blocking_error</c>）。PostToolUse なら実行後の指摘、Stop なら終わらせずに続けさせた。</summary>
    Feedback,
    /// <summary>フックが失敗した（<c>hook_non_blocking_error</c>）。作業は止まらない。</summary>
    Error,
    /// <summary>フックが時間切れで打ち切られた（<c>hook_cancelled</c>）。</summary>
    TimedOut,
    /// <summary>Stop フックがセッションの続きを止めた（<c>stop_hook_summary</c> の <c>preventedContinuation</c>）。</summary>
    StopPrevented,
}

/// <summary>
/// 記録の中の強制の跡1つ。<see cref="Event"/>／<see cref="Tool"/> は記録の <c>hookName</c>（<c>PreToolUse:Write</c>）を割ったもの、
/// deny では Event が null。<see cref="Command"/> は記録に書かれていたときだけ（対話のセッションでは「command hook」のように伏せられる）。
/// </summary>
public sealed record HarnessHookOutcome(
    HarnessHookOutcomeKind Kind,
    string? Event,
    string? Tool,
    string? Command,
    string Message,
    string? ToolUseId,
    string TranscriptPath,
    int LineNumber,
    DateTimeOffset? At,
    bool FromSubagent)
{
    /// <summary>止めた／返した側の短い名前（「PreToolUse:Write のフック」「deny」）。</summary>
    public string SourceLabel => Kind == HarnessHookOutcomeKind.Denied
        ? "permissions.deny"
        : Tool is { Length: > 0 } ? $"{Event}:{Tool} のフック" : $"{Event} のフック";

    /// <summary>何が起きたかの短い言葉（イベントで言い方が変わる）。</summary>
    public string KindLabel => HarnessEnforcementMatch.OutcomeLabel(Kind, Event);
}

/// <summary>強制1つについて、期間内に観測したこと。<see cref="Targets"/> は掛かる呼び出しの数（ツールのイベント・Bash の規則だけ、それ以外は null）。</summary>
public sealed record HarnessEnforcementCounts(int? Targets, int Stopped, int Feedback, int Errors);

/// <summary>強制の設定と、記録の跡との突き合わせ（§37.12）。</summary>
public sealed record HarnessEnforcementUsage(
    IReadOnlyDictionary<string, HarnessEnforcementCounts> ById,
    IReadOnlyList<HarnessHookOutcome> Unattributed)
{
    public static HarnessEnforcementUsage Empty { get; } = new(new Dictionary<string, HarnessEnforcementCounts>(), []);

    public HarnessEnforcementCounts For(HarnessEnforcement e) => ById.TryGetValue(e.Id, out var c) ? c : new(null, 0, 0, 0);
}

/// <summary>
/// 設定ファイルから強制を読み、記録の跡と突き合わせる（§37.12）。
/// <para>どの跡がどの設定から来たかは記録に書かれていない（フックのコマンドは対話のセッションでは伏せられる）。
/// ここでは<b>イベント・matcher・規則の書き方から1つに決まるときだけ</b>結び、決まらないもの（プラグインのフック・
/// 同じツールに掛かる複数のフック）は「特定できない」に残す——当て推量で誰かの手柄にしない。</para>
/// </summary>
public static class HarnessEnforcementMatch
{
    private static readonly HashSet<string> ToolEvents = new(StringComparer.Ordinal)
    {
        "PreToolUse", "PostToolUse", "PostToolUseFailure", "PermissionRequest",
    };

    public static bool IsToolEvent(string hookEvent) => ToolEvents.Contains(hookEvent);

    public static string OutcomeLabel(HarnessHookOutcomeKind kind, string? hookEvent) => kind switch
    {
        HarnessHookOutcomeKind.Blocked or HarnessHookOutcomeKind.Denied => "止めた",
        HarnessHookOutcomeKind.Feedback when hookEvent is "Stop" or "SubagentStop" => "続けさせた",
        HarnessHookOutcomeKind.Feedback when hookEvent is "UserPromptSubmit" => "指示を止めた",
        HarnessHookOutcomeKind.Feedback => "指摘した",
        HarnessHookOutcomeKind.Error => "フックの失敗",
        HarnessHookOutcomeKind.TimedOut => "時間切れ",
        HarnessHookOutcomeKind.StopPrevented => "セッションを止めた",
        _ => kind.ToString(),
    };

    // ===== 設定を読む =====

    /// <summary>設定ファイル1つの hooks と permissions.deny／ask。壊れていれば何も返さない。</summary>
    public static IReadOnlyList<HarnessEnforcement> Read(string settingsPath, bool userScope)
    {
        string text;
        try
        {
            if (!File.Exists(settingsPath))
                return [];
            text = File.ReadAllText(settingsPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
        var result = new List<HarnessEnforcement>();
        try
        {
            using var doc = JsonDocument.Parse(text,
                new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return [];
            if (root.TryGetProperty("hooks", out var hooks) && hooks.ValueKind == JsonValueKind.Object)
            {
                foreach (var ev in hooks.EnumerateObject())
                {
                    if (ev.Value.ValueKind != JsonValueKind.Array)
                        continue;
                    foreach (var group in ev.Value.EnumerateArray())
                    {
                        if (group.ValueKind != JsonValueKind.Object)
                            continue;
                        var matcher = group.TryGetProperty("matcher", out var m) && m.ValueKind == JsonValueKind.String ? m.GetString() : null;
                        if (!group.TryGetProperty("hooks", out var list) || list.ValueKind != JsonValueKind.Array)
                            continue;
                        foreach (var hook in list.EnumerateArray())
                        {
                            if (hook.ValueKind != JsonValueKind.Object)
                                continue;
                            var rule = Str(hook, "command") ?? Str(hook, "prompt") ?? Str(hook, "url") ?? Str(hook, "type") ?? "?";
                            result.Add(new HarnessEnforcement(
                                $"hook:{settingsPath}#{result.Count}", HarnessEnforcementKind.Hook, ev.Name,
                                string.IsNullOrEmpty(matcher) ? null : matcher, rule, settingsPath, userScope, LineOf(text, rule)));
                        }
                    }
                }
            }
            if (root.TryGetProperty("permissions", out var perms) && perms.ValueKind == JsonValueKind.Object)
            {
                foreach (var (key, kind) in new[] { ("deny", HarnessEnforcementKind.Deny), ("ask", HarnessEnforcementKind.Ask) })
                {
                    if (!perms.TryGetProperty(key, out var rules) || rules.ValueKind != JsonValueKind.Array)
                        continue;
                    foreach (var r in rules.EnumerateArray())
                    {
                        if (r.ValueKind == JsonValueKind.String && r.GetString() is { Length: > 0 } rule)
                            result.Add(new HarnessEnforcement(
                                $"{key}:{settingsPath}#{result.Count}", kind, null, null, rule, settingsPath, userScope, LineOf(text, rule)));
                    }
                }
            }
        }
        catch (JsonException)
        {
            return [];
        }
        return result;
    }

    /// <summary>JSON の文字列として書かれた <paramref name="value"/> の行（1始まり）。</summary>
    private static int? LineOf(string text, string value)
    {
        // 既定のエンコーダーは " を " にするので、設定ファイルの書き方（\"）に合わせて緩いものを使う。
        var encoded = JsonSerializer.Serialize(value, RelaxedJson);
        var i = text.IndexOf(encoded, StringComparison.Ordinal);
        if (i < 0)
            i = text.IndexOf(value, StringComparison.Ordinal);
        return i < 0 ? null : 1 + text.AsSpan(0, i).Count('\n');
    }

    // ===== 記録の跡を読む =====

    private static readonly Regex HookErrorResult = new(
        @"^(?<event>[A-Za-z]+):(?<tool>\S+) hook error: (?:\[(?<cmd>.*?)\]: )?(?<msg>.*)$",
        RegexOptions.Compiled | RegexOptions.Singleline | RegexOptions.CultureInvariant);

    private static readonly Regex DeniedResult = new(
        @"^Permission to use (?<tool>\S+)(?: with command (?<cmd>.*?))? has been denied\.\s*$",
        RegexOptions.Compiled | RegexOptions.Singleline | RegexOptions.CultureInvariant);

    /// <summary>
    /// ツールの結果の本文から、フック・deny が止めた跡を読む（実測した形、2026-12：
    /// フック＝<c>PreToolUse:Write hook error: [コマンド]: 標準エラー</c>／JSON で deny したフック＝<c>PreToolUse:Read hook error: 理由</c>、
    /// deny 規則＝<c>Permission to use Bash with command rm -f x has been denied.</c>）。
    /// 自動モードの判定・don't ask モードの拒否は設定の規則ではないので拾わない（文の続きに because が付く）。
    /// </summary>
    public static (HarnessHookOutcomeKind Kind, string? Event, string? Tool, string? Command, string Message)? ParseStoppedResult(string text)
    {
        var trimmed = text.Trim();
        if (HookErrorResult.Match(trimmed) is { Success: true } h)
            return (HarnessHookOutcomeKind.Blocked, h.Groups["event"].Value, h.Groups["tool"].Value,
                h.Groups["cmd"].Success ? h.Groups["cmd"].Value : null, h.Groups["msg"].Value.Trim());
        if (DeniedResult.Match(trimmed) is { Success: true } d)
            return (HarnessHookOutcomeKind.Denied, null, d.Groups["tool"].Value,
                d.Groups["cmd"].Success ? d.Groups["cmd"].Value : null, trimmed);
        return null;
    }

    /// <summary>記録の <c>hookName</c>（<c>PreToolUse:Bash</c>／<c>Stop</c>）を割る。</summary>
    public static (string Event, string? Tool) SplitHookName(string hookName)
    {
        var i = hookName.IndexOf(':');
        return i < 0 ? (hookName, null) : (hookName[..i], hookName[(i + 1)..]);
    }

    // ===== 突き合わせる =====

    /// <summary>フックの matcher がツール名に掛かるか（空・<c>*</c> は全部。正規表現として読めなければ文字どおり比べる）。</summary>
    public static bool MatcherApplies(string? matcher, string tool)
    {
        if (string.IsNullOrEmpty(matcher) || matcher == "*")
            return true;
        try
        {
            return Regex.IsMatch(tool, $"^(?:{matcher})$", RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(50));
        }
        catch (Exception ex) when (ex is ArgumentException or RegexMatchTimeoutException)
        {
            return string.Equals(matcher, tool, StringComparison.Ordinal);
        }
    }

    /// <summary>権限の規則 <c>Tool</c>／<c>Tool(spec)</c> を割る。</summary>
    public static (string Tool, string? Spec) SplitRule(string rule)
    {
        var open = rule.IndexOf('(');
        return open > 0 && rule.EndsWith(')')
            ? (rule[..open].Trim(), rule[(open + 1)..^1])
            : (rule.Trim(), null);
    }

    /// <summary>
    /// 権限の規則がこの呼び出しに掛かるか。Loomo が確かめられるのは道具名だけの規則と、Bash／PowerShell のコマンドの規則
    /// （<c>rm:*</c> は前方一致、<c>*</c> はワイルドカード）だけ。ファイルのパターン（<c>Read(./secrets/**)</c>）は null＝分からない。
    /// </summary>
    public static bool? RuleApplies(string rule, string tool, string? command)
    {
        var (ruleTool, spec) = SplitRule(rule);
        if (!string.Equals(ruleTool, tool, StringComparison.Ordinal))
            return false;
        if (spec is null || spec is "*" or "")
            return true;
        if (tool is not ("Bash" or "PowerShell") || command is null)
            return null;
        var cmd = command.Trim();
        if (spec.EndsWith(":*", StringComparison.Ordinal))
        {
            var prefix = spec[..^2];
            return cmd == prefix || cmd.StartsWith(prefix + " ", StringComparison.Ordinal);
        }
        if (spec.Contains('*'))
            return Regex.IsMatch(cmd, "^" + string.Join(".*", spec.Split('*').Select(Regex.Escape)) + "$",
                RegexOptions.Singleline | RegexOptions.CultureInvariant);
        return cmd == spec;
    }

    /// <summary>期間内の Run の記録と、設定された強制を突き合わせる。</summary>
    public static HarnessEnforcementUsage Count(IReadOnlyList<HarnessEnforcement> enforcements, IReadOnlyList<HarnessRun> runs)
    {
        if (enforcements.Count == 0 && runs.All(r => r.HookOutcomes.Count == 0))
            return HarnessEnforcementUsage.Empty;
        var targets = new Dictionary<string, int?>(StringComparer.Ordinal);
        var stopped = new Dictionary<string, int>(StringComparer.Ordinal);
        var feedback = new Dictionary<string, int>(StringComparer.Ordinal);
        var errors = new Dictionary<string, int>(StringComparer.Ordinal);
        var calls = runs.SelectMany(r => r.ToolCalls).ToList();

        foreach (var e in enforcements)
        {
            targets[e.Id] = e.Kind switch
            {
                HarnessEnforcementKind.Hook when e.IsToolEvent => calls.Count(c => MatcherApplies(e.Matcher, c.Tool)),
                HarnessEnforcementKind.Ask => AskTargets(e, calls),
                _ => null,
            };
        }

        var unattributed = new List<HarnessHookOutcome>();
        foreach (var outcome in runs.SelectMany(r => r.HookOutcomes))
        {
            if (Attribute(outcome, enforcements) is not { } e)
            {
                unattributed.Add(outcome);
                continue;
            }
            var bucket = outcome.Kind switch
            {
                HarnessHookOutcomeKind.Blocked or HarnessHookOutcomeKind.Denied or HarnessHookOutcomeKind.StopPrevented => stopped,
                HarnessHookOutcomeKind.Feedback => feedback,
                _ => errors,
            };
            bucket[e.Id] = bucket.GetValueOrDefault(e.Id) + 1;
        }

        var byId = enforcements.ToDictionary(e => e.Id, e => new HarnessEnforcementCounts(
            targets.GetValueOrDefault(e.Id), stopped.GetValueOrDefault(e.Id), feedback.GetValueOrDefault(e.Id),
            errors.GetValueOrDefault(e.Id)), StringComparer.Ordinal);
        return new HarnessEnforcementUsage(byId, unattributed);
    }

    private static int? AskTargets(HarnessEnforcement e, IReadOnlyList<RunToolCall> calls)
    {
        var count = 0;
        foreach (var c in calls)
        {
            switch (RuleApplies(e.Rule, c.Tool, c.Command))
            {
                case null: return null; // ファイルのパターンは数えられない
                case true: count++; break;
            }
        }
        return count;
    }

    /// <summary>跡を設定の1つに結ぶ。1つに決まらなければ null。</summary>
    public static HarnessEnforcement? Attribute(HarnessHookOutcome outcome, IReadOnlyList<HarnessEnforcement> enforcements)
    {
        List<HarnessEnforcement> candidates;
        if (outcome.Kind == HarnessHookOutcomeKind.Denied)
        {
            candidates = enforcements.Where(e => e.Kind == HarnessEnforcementKind.Deny
                && outcome.Tool is { } tool && RuleApplies(e.Rule, tool, outcome.Command) != false).ToList();
            if (candidates.Count > 1)
                candidates = candidates.Where(e => outcome.Tool is { } tool && RuleApplies(e.Rule, tool, outcome.Command) == true).ToList();
            return candidates.Count == 1 ? candidates[0] : null;
        }
        candidates = enforcements.Where(e => e.Kind == HarnessEnforcementKind.Hook
            && string.Equals(e.Event, outcome.Event, StringComparison.Ordinal)
            && (outcome.Tool is null || !e.IsToolEvent || MatcherApplies(e.Matcher, outcome.Tool))).ToList();
        // コマンドが記録にあれば、それで絞る（無いもの＝プラグインのフックは特定できないに残る）。
        if (outcome.Command is { Length: > 0 } cmd && !cmd.StartsWith("command hook", StringComparison.Ordinal))
            candidates = candidates.Where(e => string.Equals(e.Rule.Trim(), cmd.Trim(), StringComparison.Ordinal)).ToList();
        return candidates.Count == 1 ? candidates[0] : null;
    }

    private static string? Str(JsonElement obj, string name)
        => obj.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static readonly JsonSerializerOptions RelaxedJson = new()
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };
}

/// <summary>強制の行の言い回し（構成タブと分析プロンプトで同じ言葉にする、§37.12）。</summary>
public static class HarnessEnforcementText
{
    public static string KindLabel(HarnessEnforcementKind kind) => kind switch
    {
        HarnessEnforcementKind.Hook => "フック",
        HarnessEnforcementKind.Deny => "禁止（deny）",
        HarnessEnforcementKind.Ask => "確認（ask）",
        _ => kind.ToString(),
    };

    /// <summary>行の名前：フックは「イベント（matcher）」、権限は規則そのもの。</summary>
    public static string Name(HarnessEnforcement e) => e.Kind == HarnessEnforcementKind.Hook
        ? e.Matcher is { } m ? $"{e.Event}（{m}）" : e.Event ?? "?"
        : e.Rule;

    /// <summary>観測した使用の短い言葉。0 件は「観測なし」と書く（効いていないフックを見つけるため）。</summary>
    public static string Usage(HarnessEnforcement e, HarnessEnforcementCounts c)
    {
        switch (e.Kind)
        {
            case HarnessEnforcementKind.Deny:
                return c.Stopped > 0 ? $"止めた {c.Stopped}" : "観測なし";
            case HarnessEnforcementKind.Ask:
                return c.Targets switch
                {
                    null => "—（ファイルの規則は数えない）",
                    0 => "観測なし",
                    var n => $"掛かった呼び出し {n}",
                };
        }
        var parts = new List<string>();
        if (e.IsToolEvent)
        {
            if (c.Targets is 0)
                return "観測なし（掛かる呼び出しが無い）";
            parts.Add($"対象 {c.Targets}");
        }
        if (c.Stopped > 0)
            parts.Add($"{(e.Event is "Stop" or "SubagentStop" ? "セッションを止めた" : "止めた")} {c.Stopped}");
        if (c.Feedback > 0)
            parts.Add($"{HarnessEnforcementMatch.OutcomeLabel(HarnessHookOutcomeKind.Feedback, e.Event)} {c.Feedback}");
        if (c.Errors > 0)
            parts.Add($"失敗 {c.Errors}");
        return parts.Count > 0 ? string.Join("・", parts) : "跡なし（効いたときだけ記録に残る）";
    }
}
