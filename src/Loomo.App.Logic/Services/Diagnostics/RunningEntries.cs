using sk0ya.Loomo.Services.Lsp;
using sk0ya.Loomo.Core.Files;

namespace sk0ya.Loomo.App.Services;

/// <summary>動いているもの面（§24.54）の 1 行の種類。</summary>
public enum RunningEntryKind { Terminal, Claude, LanguageServer }

/// <summary>行の色合い。<see cref="Attention"/> は人の番（承認待ち・質問・返事待ち・終わった Claude）。</summary>
public enum RunningEntryTone { Normal, Attention, Failed, Quiet }

/// <summary>動いているもの 1 つ。<see cref="Key"/> は種類＋出所の ID で、引き直しても同じものは同じ鍵になる
/// （行のインスタンスを使い回して、選択やスクロールを壊さない）。
/// <see cref="IsSeen"/> は、人がもう見た「返事待ちかも」。一覧には残すが、箱のタブの数（§21.6.1）には入れない。</summary>
public sealed record RunningEntry(
    string Key,
    RunningEntryKind Kind,
    string Title,
    string Detail,
    DateTime? SinceUtc,
    RunningEntryTone Tone,
    bool CanStop,
    string Group,
    string? ToolTip = null,
    bool IsSeen = false);

/// <summary>ターミナルタブ 1 つの材料。<paramref name="Agent"/> は Claude Code が居るタブだけ。
/// <paramref name="Programs"/> は Claude 以外のプログラムが OSC 7501 で申告している、いま動いているもの（§24.61）。
/// <paramref name="Reply"/> は Claude の最後の返事の書き出し（ターンが終わってから次の頼みごとまで）。</summary>
internal sealed record RunningTerminalSource(
    Guid TabId, string TabTitle, TerminalTabStatus Status, ClaudeAgentState? Agent,
    IReadOnlyList<Terminal.Tabs.ProgramStatusRecord>? Programs = null,
    Loomo.Services.ClaudeCode.ClaudeReplyPreview? Reply = null,
    bool Unseen = false);

/// <summary>
/// 部屋の中で動いているものを 1 列に並べる（純ロジック・テスト対象・§24.54）。
/// <para>並びは「人の番（承認待ち）→ 実行中 → 常駐（言語サーバー）」。袖のバッジ（§24.1）は「どのペインで」、
/// 留守中のまとめ（§24.22）は「終わったこと」——ここは「いま部屋全体で何が走っているか」だけを持つ。</para>
/// </summary>
internal static class RunningEntries
{
    public const string AttentionGroup = "あなたの番";
    public const string RunningGroup = "実行中";
    public const string ResidentGroup = "常駐";
    /// <summary>人が「あとで」に回した行（§24.71）。区切りの下・一番最後に薄く並ぶ。</summary>
    public const string SnoozedGroup = "あとで";

    public static IReadOnlyList<RunningEntry> Build(
        IEnumerable<RunningTerminalSource> terminals,
        IEnumerable<LspServerRuntimeStatus> languageServers)
    {
        var entries = new List<RunningEntry>();

        foreach (var t in terminals)
        {
            // プログラムが自分で言う状態（OSC 7501・§24.61）：人を待っているものは「あなたの番」、作業中は「実行中」。
            foreach (var program in t.Programs ?? [])
            {
                var waiting = program.State == Terminal.Tabs.ProgramStatusState.Blocked;
                entries.Add(new RunningEntry(
                    $"program:{t.TabId}:{program.Id}", RunningEntryKind.Terminal,
                    ProgramStatusPresentation.Name(program),
                    $"{ProgramStatusPresentation.Detail(program)} · {t.TabTitle}",
                    t.Status.RunningSinceUtc,
                    waiting ? RunningEntryTone.Attention : RunningEntryTone.Normal,
                    CanStop: false, waiting ? AttentionGroup : RunningGroup,
                    program.Message));
            }
            if (t.Agent is { } agent)
            {
                var attention = ClaudeAgentTab.IsHumanTurn(agent);
                // ターンが終わっていれば最後の返事の書き出しを、答えを待っているならその問いを添える：何を聞かれているかが、開かずに分かる。
                var reply = agent is ClaudeAgentState.MaybeReply or ClaudeAgentState.TurnEnded or ClaudeAgentState.Waiting ? t.Reply : null;
                var detail = TerminalTabSummary.Detail(t.Status, DateTime.UtcNow);
                entries.Add(new RunningEntry(
                    $"claude:{t.TabId}", RunningEntryKind.Claude,
                    $"Claude Code — {t.TabTitle}",
                    reply is null ? ClaudeAgentTab.Label(agent) : $"{ClaudeAgentTab.Label(agent)} · {(agent == ClaudeAgentState.MaybeReply ? reply.Question : null) ?? reply.Line}",
                    t.Status.RunningSinceUtc,
                    attention ? RunningEntryTone.Attention : RunningEntryTone.Normal,
                    CanStop: agent == ClaudeAgentState.Working,
                    attention ? AttentionGroup : RunningGroup,
                    reply is null ? detail : $"最後の返事:{Environment.NewLine}{reply.Excerpt}{Environment.NewLine}{Environment.NewLine}{detail}",
                    IsSeen: agent == ClaudeAgentState.MaybeReply && !t.Unseen));
                continue;
            }
            if (!t.Status.IsRunning)
                continue;
            entries.Add(new RunningEntry(
                $"terminal:{t.TabId}", RunningEntryKind.Terminal,
                t.Status.RunningCommand is { } command ? TerminalTabSummary.Shorten(command) : "（コマンド）",
                TerminalTabSummary.Place(t.Status, null) is { Length: > 0 } place ? $"{t.TabTitle} · {place}" : t.TabTitle,
                t.Status.RunningSinceUtc, RunningEntryTone.Normal, CanStop: true, RunningGroup,
                t.Status.RunningCommand));
        }

        foreach (var server in languageServers)
        {
            if (server.State is LspServerRuntimeState.Stopped or LspServerRuntimeState.Unconfigured)
                continue;
            var name = Path.GetFileNameWithoutExtension(server.Executable);
            var folder = WorkspacePaths.FolderName(server.Root);
            entries.Add(new RunningEntry(
                $"lsp:{server.Executable}|{server.Root}", RunningEntryKind.LanguageServer,
                name, $"{folder} · {StateLabel(server)}",
                null, server.State == LspServerRuntimeState.Failed ? RunningEntryTone.Failed : RunningEntryTone.Quiet,
                CanStop: false, ResidentGroup,
                server.LastError is { Length: > 0 } error ? $"{server.Root}{Environment.NewLine}{error}" : server.Root));
        }

        return entries
            .OrderBy(e => GroupOrder(e.Group))
            .ToList();
    }

    public static int GroupOrder(string group) => group switch
    {
        AttentionGroup => 0,
        RunningGroup => 1,
        SnoozedGroup => 3,
        _ => 2,
    };

    /// <summary>「あとで」にした時点の状態の鍵。これが変わったら（終わった→作業中→また終わった、停止→再開…）自動で戻す。
    /// 経過は入れない（時間が経つだけでは戻さない）。</summary>
    public static string SnoozeSignature(RunningEntry entry) => $"{entry.Group}|{entry.Tone}|{entry.Detail}";

    /// <summary>
    /// 「あとで」に回した行を一番下の「あとで」へ移し、状態が変わった行は「あとで」から外す（§24.71・iTerm2 3.7 の Snooze）。
    /// <paramref name="snoozed"/> は鍵 → あとでにした時点の <see cref="SnoozeSignature"/>。外したもの・もう居ないものはここから消す。
    /// </summary>
    public static IReadOnlyList<RunningEntry> ApplySnooze(IReadOnlyList<RunningEntry> entries, IDictionary<string, string> snoozed)
    {
        if (snoozed.Count == 0)
            return entries;
        var present = new HashSet<string>(StringComparer.Ordinal);
        var result = new List<RunningEntry>(entries.Count);
        foreach (var entry in entries)
        {
            present.Add(entry.Key);
            if (snoozed.TryGetValue(entry.Key, out var signature))
            {
                if (signature == SnoozeSignature(entry))
                {
                    result.Add(entry with { Group = SnoozedGroup, Tone = RunningEntryTone.Quiet });
                    continue;
                }
                snoozed.Remove(entry.Key);
            }
            result.Add(entry);
        }
        foreach (var gone in snoozed.Keys.Where(k => !present.Contains(k)).ToList())
            snoozed.Remove(gone);
        return result.OrderBy(e => GroupOrder(e.Group)).ToList();
    }

    public static string StateLabel(LspServerRuntimeStatus server) => server.State switch
    {
        LspServerRuntimeState.Starting => "起動中",
        LspServerRuntimeState.Initializing => "初期化中",
        LspServerRuntimeState.ProjectLoading => "プロジェクト読み込み中",
        LspServerRuntimeState.Ready => "準備完了",
        LspServerRuntimeState.Reconnecting => $"再接続中（{server.ReconnectAttempt} 回目）",
        LspServerRuntimeState.Failed => "起動に失敗",
        _ => server.State.ToString(),
    };
}
