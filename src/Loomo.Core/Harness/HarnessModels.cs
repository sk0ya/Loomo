using System;
using System.Collections.Generic;

namespace sk0ya.Loomo.Core.Harness;

/// <summary>ハーネスの構成要素の種類（§37.2）。<c>.harness/</c> の宣言と、Claude Code が読む構成要素の両方を並べる。</summary>
public enum HarnessComponentKind
{
    /// <summary>エージェントへの指示（<c>CLAUDE.md</c> / <c>AGENTS.md</c>）。</summary>
    Instructions,
    Skill,
    /// <summary>サブエージェント定義（<c>.claude/agents/</c>）または <c>.harness/agents/</c>。</summary>
    Agent,
    /// <summary>スラッシュコマンド（<c>.claude/commands/</c>）。</summary>
    Command,
    /// <summary><c>.claude/settings*.json</c> の hooks（イベント名ごとに1要素）。</summary>
    Hook,
    Workflow,
    Rule,
    Evaluation,
    /// <summary>Claude Code の設定ファイル（<c>.claude/settings*.json</c>・<c>.mcp.json</c>）。hooks の有無によらず並べる。</summary>
    Settings,
}

/// <summary>構成要素1つ。<see cref="Id"/> は種類つきで一意（例 <c>skill:review</c>）。
/// <see cref="UserScope"/> はユーザー全体（<c>~/.claude</c>）のもので、どのワークスペースにも効く。
/// <see cref="Lines"/> は毎回読み込まれる指示（<see cref="HarnessComponentKind.Instructions"/>）の行数——指示の長さは
/// 毎回の入力に乗るので、数えた事実として並べる（長すぎるかどうかの判定はしない）。それ以外は null。
/// <see cref="NotLoaded"/> は置いてあっても Claude Code が読まない指示（CLAUDE.md と並んだ AGENTS.md）。</summary>
public sealed record HarnessComponent(string Id, HarnessComponentKind Kind, string Name, string Path, bool UserScope = false, int? Lines = null,
    bool NotLoaded = false)
{
    /// <summary>Claude Code がセッションの開始で必ず読み込む指示（CLAUDE.md・AGENTS.md・自動メモリ）。</summary>
    public bool AlwaysLoaded => Kind == HarnessComponentKind.Instructions && !NotLoaded;
}

/// <summary>
/// タスク1つ（§37.3・§37.3.2）。<c>.harness/tasks/</c> のファイルなら ID は拡張子を除いたファイル名で、
/// <c>ticket:</c> を書いていれば <see cref="Ticket"/> を持つ。指示に書かれたチケットに対応するファイルが無いときは
/// <b>チケットそのものがタスク</b>になる（<see cref="Path"/> が null、ID・題ともチケットの鍵）。
/// <c>tickets/&lt;群&gt;/&lt;ID&gt;/&lt;ID&gt;-detail.md</c> のチケット型タスク（§37.11）は <see cref="LocalTicket"/> を持ち、
/// <see cref="Path"/> は detail を指す。
/// </summary>
public sealed record HarnessTask(string Id, string Title, string? Path, HarnessTicketRef? Ticket = null, HarnessLocalTicket? LocalTicket = null)
{
    /// <summary>タスクファイルを持たない、チケットだけのタスク。</summary>
    public bool IsTicketOnly => Path is null;

    public static HarnessTask FromTicket(HarnessTicketRef ticket) => new(ticket.Key, ticket.Key, null, ticket);
}

/// <summary>ワークスペースのハーネス定義（フォルダーごとに読んだものを束ねたもの）。</summary>
public sealed record HarnessDefinition(
    IReadOnlyList<string> HarnessFolders,
    string? HarnessId,
    string? DeclaredVersion,
    IReadOnlyList<HarnessComponent> Components,
    IReadOnlyList<HarnessTask> Tasks)
{
    public static HarnessDefinition Empty { get; } = new([], null, null, [], []);

    /// <summary>設定ファイルに書かれた強制（hooks・permissions.deny／ask、§37.12）。</summary>
    public IReadOnlyList<HarnessEnforcement> Enforcements { get; init; } = [];

    /// <summary><c>.harness/</c> がどこかのフォルダーにあるか。</summary>
    public bool HasHarnessFolder => HarnessFolders.Count > 0;
}

/// <summary>トークン使用量。値は記録に書かれた数（推定ではない）。</summary>
public readonly record struct RunTokenUsage(long Input, long Output, long CacheRead, long CacheCreation)
{
    public long Total => Input + Output + CacheRead + CacheCreation;

    /// <summary>入力側（input + cache_read + cache_creation）に占める cache_read の割合。入力が無ければ null。</summary>
    public double? CacheReadRatio
    {
        get
        {
            var prompt = Input + CacheRead + CacheCreation;
            return prompt == 0 ? null : (double)CacheRead / prompt;
        }
    }

    public static RunTokenUsage operator +(RunTokenUsage a, RunTokenUsage b)
        => new(a.Input + b.Input, a.Output + b.Output, a.CacheRead + b.CacheRead, a.CacheCreation + b.CacheCreation);
}

/// <summary>頼みごと1つの記録の中の位置（本体の記録の1始まりの行番号）と時刻。</summary>
public readonly record struct RunPromptMark(int LineNumber, DateTimeOffset? At);

/// <summary>ツール呼び出し1回とその結果。</summary>
public sealed record RunToolCall
{
    /// <summary>Run 内の通し番号（本体→サブエージェントの順）。</summary>
    public required int Index { get; init; }
    /// <summary>記録ファイル（<see cref="TranscriptPath"/>）の中の1始まりの行番号（tool_use の行）。</summary>
    public required int LineNumber { get; init; }
    public required string TranscriptPath { get; init; }
    public DateTimeOffset? At { get; init; }
    public required string Tool { get; init; }
    /// <summary>一覧に出す短い説明（コマンドの1行目・ファイルパス・検索語）。</summary>
    public required string Summary { get; init; }
    /// <summary>Read/Edit/Write 等の対象ファイル（絶対パス）。</summary>
    public string? FilePath { get; init; }
    /// <summary>Read の <c>offset</c>（範囲を変えた読み直しを「同じ読込」と数えないため）。</summary>
    public long? ReadOffset { get; init; }
    /// <summary>Bash/PowerShell のコマンド全文。</summary>
    public string? Command { get; init; }
    /// <summary>Edit／MultiEdit の置換前の文字列（上限つき）。それ以外は null。</summary>
    public string? EditOld { get; init; }
    /// <summary>Edit／MultiEdit の置換後の文字列（上限つき）。それ以外は null。</summary>
    public string? EditNew { get; init; }
    /// <summary>入力（arguments）の JSON の文字数。</summary>
    public int InputChars { get; init; }
    public bool HasResult { get; init; }
    /// <summary>結果が <c>is_error</c>（人間の拒否は含まない）。</summary>
    public bool IsError { get; init; }
    /// <summary>人間がツールの実行を拒否した。失敗には数えない（§37.2.1）。</summary>
    public bool IsRejected { get; init; }
    /// <summary>結果の文字数。<see cref="OutputPersisted"/> のときは CLI が書いた元の大きさから換算した値。</summary>
    public int ResultChars { get; init; }
    /// <summary>結果が大きすぎて別ファイルへ逃がされた（<c>persisted-output</c>）。</summary>
    public bool OutputPersisted { get; init; }
    /// <summary>失敗時の結果の先頭（1行に畳んだもの）。</summary>
    public string? ErrorHead { get; init; }
    public bool FromSubagent { get; init; }
    /// <summary>tool_use の id。記録から結果・入力の全文を引き直すときの鍵（§39.9）。</summary>
    public string? ToolUseId { get; init; }
    /// <summary>結果（tool_result）の行番号（同じファイルの1始まり）。結果がまだ無ければ 0。</summary>
    public int ResultLineNumber { get; init; }
    /// <summary>Agent／Task に渡した頼みごと（上限つき）。サブエージェントの記録と結ぶため（§39.9）。</summary>
    public string? AgentPrompt { get; init; }
    /// <summary>Agent／Task の結果に記録された起動したサブエージェントの id（<c>toolUseResult.agentId</c>）。</summary>
    public string? AgentId { get; init; }
    /// <summary>フック・<c>permissions.deny</c> がこの呼び出しを止めた跡（§37.12）。止められていなければ null。</summary>
    public HarnessHookOutcome? StoppedBy { get; init; }
}

/// <summary>Run＝エージェントの1セッション（本体＋サブエージェント、§37.3.1）。</summary>
public sealed record HarnessRun
{
    public required string Id { get; init; }
    public required string TranscriptPath { get; init; }
    public required string Title { get; init; }
    public DateTimeOffset? StartedAt { get; init; }
    public DateTimeOffset? EndedAt { get; init; }
    public string? Cwd { get; init; }
    public IReadOnlyList<string> Models { get; init; } = [];
    public RunTokenUsage Usage { get; init; }
    /// <summary>
    /// 本体の最初の応答の入力（input + cache_read + cache_creation）。システムプロンプト・ツール定義・CLAUDE.md・
    /// 自動メモリなど<b>何もしないうちから毎回払う量</b>で、ハーネスを削ったり足したりした効き目が一番素直に出る。
    /// 記録に書かれた数（推定ではない）。応答が無ければ null。再開したセッションでは前の会話も含む。
    /// </summary>
    public long? StartupInput { get; init; }
    /// <summary>CLI が記録した料金（<c>cost-state</c>）。無ければ null＝不明（推計で埋めない）。</summary>
    public decimal? CostUsd { get; init; }
    public IReadOnlyList<RunToolCall> ToolCalls { get; init; } = [];
    /// <summary>人間の入力（本体のみ・メタ行は除く）。</summary>
    public IReadOnlyList<string> Prompts { get; init; } = [];
    /// <summary><see cref="Prompts"/> と同じ並びの、記録の中の位置（1始まりの行番号）と時刻。ツール呼び出しの
    /// <see cref="RunToolCall.LineNumber"/> と比べれば、どの頼みごとに応えた操作かで区切れる（ターン、§39.4）。</summary>
    public IReadOnlyList<RunPromptMark> PromptMarks { get; init; } = [];
    /// <summary>人間が打ったスラッシュコマンド（<c>/ticket-run VCI-001</c> 等。本体のみ）。指示とは別に持つ。</summary>
    public IReadOnlyList<HarnessCommandInvocation> Commands { get; init; } = [];
    /// <summary>呼ばれた Skill の名前（観測）。</summary>
    public IReadOnlyList<string> SkillsUsed { get; init; } = [];
    /// <summary>呼ばれたサブエージェントの種類（観測）。</summary>
    public IReadOnlyList<string> AgentsUsed { get; init; } = [];
    public int SubagentCount { get; init; }
    /// <summary>強制（フック・deny）が効いた・失敗した跡（観測、§37.12）。止めた呼び出しのぶんも含む。</summary>
    public IReadOnlyList<HarnessHookOutcome> HookOutcomes { get; init; } = [];

    public TimeSpan? Duration => StartedAt is { } s && EndedAt is { } e && e >= s ? e - s : null;
    public int ToolErrorCount { get; init; }
    public int ToolCallCountExcludingRejected { get; init; }
}

/// <summary>スラッシュコマンド1回（<c>Name</c> は <c>/</c> 付き、<c>Args</c> は打たれた引数のまま）。</summary>
public sealed record HarnessCommandInvocation(string Name, string Args)
{
    public override string ToString() => Args.Length == 0 ? Name : $"{Name} {Args}";
}

/// <summary>人間の判定（§37.3 <c>verdicts.json</c>）。</summary>
public enum HarnessVerdictKind
{
    Accepted,
    Rejected,
}

public sealed record HarnessVerdict(HarnessVerdictKind Verdict, DateTimeOffset At, string? Note);
