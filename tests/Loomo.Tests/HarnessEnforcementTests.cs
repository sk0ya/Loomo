using System.IO;
using System.Linq;
using System.Text.Json;
using sk0ya.Loomo.Core.Harness;

namespace sk0ya.Loomo.Tests;

/// <summary>
/// 強制（hooks・permissions.deny／ask、§37.12）：設定の読み方、記録に残る跡の読み方（2026-12 に claude -p で実測した形）、
/// 跡と設定の突き合わせ（1つに決まるときだけ結ぶ）、分析プロンプトの節。
/// </summary>
public sealed class HarnessEnforcementTests : IDisposable
{
    private readonly string _base = Path.Combine(Path.GetTempPath(), $"loomo-enforce-{Guid.NewGuid():N}");

    public HarnessEnforcementTests() => Directory.CreateDirectory(_base);

    public void Dispose()
    {
        try { Directory.Delete(_base, recursive: true); } catch (IOException) { }
    }

    private static string Use(string msgId, string id, string tool, object input) => JsonSerializer.Serialize(new
    {
        type = "assistant", timestamp = "2026-12-10T01:00:01Z",
        message = new { id = msgId, role = "assistant", content = new object[] { new { type = "tool_use", id, name = tool, input } } },
    });

    private static string Result(string id, string content, bool isError) => JsonSerializer.Serialize(new
    {
        type = "user", timestamp = "2026-12-10T01:00:02Z",
        message = new { role = "user", content = new object[] { new { type = "tool_result", tool_use_id = id, content, is_error = isError } } },
    });

    private static string Attachment(object attachment) => JsonSerializer.Serialize(new
    {
        type = "attachment", timestamp = "2026-12-10T01:00:03Z", attachment,
    });

    private static HarnessRun Parse(params string[] lines) => ClaudeTranscriptParser.Parse("run-1", @"C:\t\run-1.jsonl", lines);

    // ===== 記録の跡 =====

    [Fact]
    public void Calls_stopped_by_a_hook_or_a_deny_rule_carry_what_stopped_them()
    {
        var run = Parse(
            Use("m1", "t1", "Bash", new { command = "rm -f nothing.txt" }),
            Result("t1", "Permission to use Bash with command rm -f nothing.txt has been denied.", true),
            Use("m2", "t2", "Write", new { file_path = @"C:\ws\a.txt", content = "x" }),
            Result("t2", "PreToolUse:Write hook error: [echo BLOCKED-BY-HOOK >&2; exit 2]: BLOCKED-BY-HOOK\n", true),
            Use("m3", "t3", "Read", new { file_path = @"C:\ws\b.txt" }),
            Result("t3", "PreToolUse:Read hook error: JSON-DENY", true),
            // 設定の deny ではない拒否（don't ask モード）は強制の跡にしない
            Use("m4", "t4", "WebFetch", new { url = "https://example.com" }),
            Result("t4", "Permission to use WebFetch has been denied because Claude Code is running in don't ask mode.", true));

        var calls = run.ToolCalls;
        Assert.Equal((HarnessHookOutcomeKind.Denied, "Bash", "rm -f nothing.txt"),
            (calls[0].StoppedBy!.Kind, calls[0].StoppedBy!.Tool, calls[0].StoppedBy!.Command));
        Assert.Equal((HarnessHookOutcomeKind.Blocked, "PreToolUse", "Write", "echo BLOCKED-BY-HOOK >&2; exit 2", "BLOCKED-BY-HOOK"),
            (calls[1].StoppedBy!.Kind, calls[1].StoppedBy!.Event, calls[1].StoppedBy!.Tool, calls[1].StoppedBy!.Command, calls[1].StoppedBy!.Message));
        Assert.Equal((null, "JSON-DENY"), (calls[2].StoppedBy!.Command, calls[2].StoppedBy!.Message));
        Assert.Null(calls[3].StoppedBy);
        Assert.Equal(3, run.HookOutcomes.Count);
        Assert.Equal(4, run.HookOutcomes[1].LineNumber);   // 跡の行は結果の行（記録を開いて飛べる）
        Assert.Equal("t2", run.HookOutcomes[1].ToolUseId);
        Assert.Equal(4, run.ToolErrorCount);               // 止められた呼び出しは今までどおり失敗にも数える
    }

    [Fact]
    public void Hook_feedback_failure_timeout_and_stop_prevention_are_read_from_attachments()
    {
        var run = Parse(
            Use("m1", "t1", "Bash", new { command = "echo hi" }),
            Result("t1", "hi", false),
            Attachment(new
            {
                type = "hook_blocking_error", hookName = "PostToolUse:Bash", toolUseID = "t1", hookEvent = "PostToolUse",
                blockingError = new { blockingError = "[echo POST-FEEDBACK >&2; exit 2]: POST-FEEDBACK\n", command = "echo POST-FEEDBACK >&2; exit 2" },
            }),
            Attachment(new { type = "hook_success", hookName = "PostToolUse:Bash", toolUseID = "t1", hookEvent = "PostToolUse", exitCode = 0 }),
            Attachment(new { type = "hook_cancelled", hookName = "UserPromptSubmit", toolUseID = "x", hookEvent = "UserPromptSubmit", command = "command hook 2", timedOut = true, timeoutMs = 10000 }),
            Attachment(new { type = "hook_non_blocking_error", hookName = "PreToolUse:Bash", toolUseID = "t1", hookEvent = "PreToolUse", stderr = "boom", exitCode = 1 }),
            JsonSerializer.Serialize(new { type = "system", subtype = "stop_hook_summary", preventedContinuation = true, stopReason = "テストが赤い", timestamp = "2026-12-10T01:00:04Z" }),
            JsonSerializer.Serialize(new { type = "system", subtype = "stop_hook_summary", preventedContinuation = false, timestamp = "2026-12-10T01:00:05Z" }));

        Assert.Collection(run.HookOutcomes,
            o => Assert.Equal((HarnessHookOutcomeKind.Feedback, "PostToolUse", "Bash", "echo POST-FEEDBACK >&2; exit 2", "POST-FEEDBACK", "t1"),
                (o.Kind, o.Event, o.Tool, o.Command, o.Message, o.ToolUseId)),
            o => Assert.Equal((HarnessHookOutcomeKind.TimedOut, "UserPromptSubmit", (string?)null, "10 秒で打ち切り"), (o.Kind, o.Event, o.Tool, o.Message)),
            o => Assert.Equal((HarnessHookOutcomeKind.Error, "boom"), (o.Kind, o.Message)),
            o => Assert.Equal((HarnessHookOutcomeKind.StopPrevented, "Stop", "テストが赤い"), (o.Kind, o.Event, o.Message)));
        Assert.Null(run.ToolCalls[0].StoppedBy); // 実行後の指摘は「止めた」ではない
    }

    // ===== 設定 =====

    [Fact]
    public void Settings_hooks_and_permission_rules_are_read_with_their_lines()
    {
        var ws = Path.Combine(_base, "ws");
        Directory.CreateDirectory(Path.Combine(ws, ".claude"));
        File.WriteAllText(Path.Combine(ws, ".claude", "settings.json"), """
            {
              "permissions": { "deny": ["Bash(rm:*)", "Read(./secrets/**)"], "ask": ["Bash(git push:*)"], "allow": ["Read"] },
              "hooks": {
                "PreToolUse": [ { "matcher": "Write|Edit", "hooks": [ { "type": "command", "command": "check.ps1" } ] } ],
                "Stop": [ { "hooks": [ { "type": "command", "command": "dotnet test" } ] } ],
                "Notification": [ { "hooks": [ { "type": "command", "command": "\"C:\\Tools\\notify.exe\" hook" } ] } ]
              }
            }
            """);

        var e = HarnessDefinitionReader.Read([ws]).Enforcements;

        Assert.Equal(6, e.Count);
        Assert.Contains(e, x => x is { Event: "Notification", Rule: @"""C:\Tools\notify.exe"" hook", Line: 6 }); // " を含むコマンドも行が引ける
        Assert.Contains(e, x => x is { Kind: HarnessEnforcementKind.Hook, Event: "PreToolUse", Matcher: "Write|Edit", Rule: "check.ps1", Line: 4 });
        Assert.Contains(e, x => x is { Kind: HarnessEnforcementKind.Hook, Event: "Stop", Matcher: null, Rule: "dotnet test" });
        Assert.Contains(e, x => x is { Kind: HarnessEnforcementKind.Deny, Rule: "Bash(rm:*)", Line: 2 });
        Assert.Contains(e, x => x is { Kind: HarnessEnforcementKind.Ask, Rule: "Bash(git push:*)" });
        Assert.DoesNotContain(e, x => x.Rule == "Read"); // allow は強制ではない
    }

    [Theory]
    [InlineData("Bash(rm:*)", "Bash", "rm -f x", true)]
    [InlineData("Bash(rm:*)", "Bash", "rmdir x", false)]
    [InlineData("Bash(git push*)", "Bash", "git push origin main", true)]
    [InlineData("Bash", "Bash", "ls", true)]
    [InlineData("Bash(rm:*)", "PowerShell", "rm x", false)]
    [InlineData("Read(./secrets/**)", "Read", null, null)] // ファイルのパターンは確かめられない
    public void Permission_rules_match_bash_commands_by_prefix_or_wildcard(string rule, string tool, string? command, bool? expected)
        => Assert.Equal(expected, HarnessEnforcementMatch.RuleApplies(rule, tool, command));

    // ===== 突き合わせ =====

    private static HarnessEnforcement Hook(string id, string ev, string? matcher, string command)
        => new(id, HarnessEnforcementKind.Hook, ev, matcher, command, @"C:\ws\.claude\settings.json", false);

    private static HarnessEnforcement Deny(string id, string rule)
        => new(id, HarnessEnforcementKind.Deny, null, null, rule, @"C:\ws\.claude\settings.json", false);

    [Fact]
    public void Outcomes_are_attributed_only_when_a_single_setting_fits()
    {
        var run = Parse(
            Use("m1", "t1", "Write", new { file_path = @"C:\ws\a.txt", content = "x" }),
            Result("t1", "PreToolUse:Write hook error: [guard.ps1]: 生成物は書かない", true),
            Use("m2", "t2", "Edit", new { file_path = @"C:\ws\b.txt", old_string = "a", new_string = "b" }),
            Result("t2", "PreToolUse:Edit hook error: JSON の理由", true),   // コマンドが無く、Edit に掛かるフックが2つ
            Use("m3", "t3", "Bash", new { command = "rm -rf obj" }),
            Result("t3", "Permission to use Bash with command rm -rf obj has been denied.", true),
            Use("m4", "t4", "Read", new { file_path = @"C:\ws\c.txt" }),
            Result("t4", "PreToolUse:Read hook error: [python3 \"${CLAUDE_PLUGIN_ROOT}/hooks/pretooluse.py\"]: プラグイン", true));
        HarnessEnforcement[] settings =
        [
            Hook("h1", "PreToolUse", "Write|Edit", "guard.ps1"),
            Hook("h2", "PreToolUse", "Edit", "other.ps1"),
            Hook("h3", "PreToolUse", "Grep", "never.ps1"),
            Deny("d1", "Bash(rm:*)"),
            Deny("d2", "Bash(git push:*)"),
        ];

        var usage = HarnessEnforcementMatch.Count(settings, [run]);

        Assert.Equal(new HarnessEnforcementCounts(2, 1, 0, 0), usage.For(settings[0]));   // Write＋Edit が対象、止めたのは Write の1回
        Assert.Equal(new HarnessEnforcementCounts(1, 0, 0, 0), usage.For(settings[1]));
        Assert.Equal("観測なし（掛かる呼び出しが無い）", HarnessEnforcementText.Usage(settings[2], usage.For(settings[2])));
        Assert.Equal("止めた 1", HarnessEnforcementText.Usage(settings[3], usage.For(settings[3])));
        Assert.Equal("観測なし", HarnessEnforcementText.Usage(settings[4], usage.For(settings[4])));
        // Edit の跡（どちらのフックか決まらない）とプラグインのフックの跡は、誰の手柄にもしない
        Assert.Equal(["Edit", "Read"], usage.Unattributed.Select(o => o.Tool ?? "").Order().ToArray());
    }

    [Fact]
    public void Analysis_prompt_lists_enforcements_with_their_observed_effect()
    {
        var run = Parse(
            Use("m1", "t1", "Bash", new { command = "rm -rf obj" }),
            Result("t1", "Permission to use Bash with command rm -rf obj has been denied.", true));
        HarnessEnforcement[] settings = [Deny("d1", "Bash(rm:*)") with { Line = 3 }, Hook("h1", "PostToolUse", "Edit", "dotnet format")];

        var text = HarnessAnalysisPrompt.Build([run], new Dictionary<string, HarnessVerdict>(), _ => null, [],
            DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, p => p, settings);

        Assert.Contains("## 強制（hooks・permissions）", text);
        Assert.Contains(@"禁止（deny） Bash(rm:*) — `C:\ws\.claude\settings.json`:3: 止めた 1", text);
        Assert.Contains("フック PostToolUse（Edit） `dotnet format`", text);
        Assert.Contains("観測なし（掛かる呼び出しが無い）", text);
        Assert.Contains("強制に移せるもの", text); // 見る観点：文章の禁止を強制へ
    }

    [Fact]
    public void Analysis_prompt_says_so_when_nothing_is_enforced()
    {
        var text = HarnessAnalysisPrompt.Build([Parse(Use("m1", "t1", "Read", new { file_path = "a" }))],
            new Dictionary<string, HarnessVerdict>(), _ => null, [], DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, p => p);

        Assert.Contains("hooks・`permissions.deny`／`ask` は無い", text);
    }
}
