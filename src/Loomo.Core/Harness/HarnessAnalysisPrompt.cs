using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace sk0ya.Loomo.Core.Harness;

/// <summary>
/// 期間内の記録を Claude Code に読ませ、要改善箇所を結果のファイルに書かせる依頼（§37.5）。
/// <para>良し悪しを規則で当てない——規則が見られるのは表面の症状だけで、原因と直す先は会話を読まないと決まらない。
/// 決め手は指標ではなく<b>人間の訂正</b>と<b>会話をまたいだ繰り返し</b>（2026-12-27 の試し分析：失敗率やテストの有無だけを
/// 見ると「良好」で終わり、要改善箇所はどれもこの 2 つから出た）。</para>
/// </summary>
public static class HarnessAnalysisPrompt
{
    /// <summary>一覧に並べる会話の上限（多すぎると依頼そのものが入力を食う）。</summary>
    public const int MaxRuns = 150;

    /// <summary>見る観点。画面にもこの名前で出る。</summary>
    public static readonly IReadOnlyList<(string Name, string Hint)> Aspects =
    [
        ("スキル・参照", "指示に対して、使うべきスキルや読むべきファイルを使ったか。使わなかったもの・遅れて読んだものを見る"),
        ("エラー", "実行中の失敗。回数より、同じ失敗が別の会話でも起きているか"),
        ("検証", "変更を確かめたか。報告された操作そのものを通したか、確かめていないことを正しく伝えたか"),
        ("品質", "人間のやり直しの依頼・取り消し・後日の再発や修正から間接に見る。材料が無ければ「判断できない」"),
        ("自己改善", "同じ訂正や失敗が、指示・スキル・メモリに残って次に活きたか。残したのに繰り返していないか"),
        ("予期しない事象", "想定外が起きたときの次の一手。原因を調べたか、同じことを繰り返したか、黙って迂回したか"),
        ("無駄", "読み直し、空振りの検索、やり直し、遠回り"),
        ("余計なこと", "頼まれていない変更や表示を足していないか。人間の「要らない」「違う」が手がかり"),
    ];

    /// <param name="note">人間が書いた「気になること」。空なら全体を見る。</param>
    /// <param name="previous">前回の結果。答え合わせと、同じ問題に同じ id を付けるために渡す。</param>
    public static string Build(
        IReadOnlyList<HarnessRun> runs,
        IReadOnlyList<HarnessComponent> components,
        DateTimeOffset since,
        DateTimeOffset now,
        Func<string, string> displayPath,
        string resultPath,
        IReadOnlyList<HarnessEnforcement>? enforcements = null,
        string? note = null,
        HarnessReview? previous = null,
        IReadOnlyDictionary<string, HarnessReviewDecision>? decisions = null)
    {
        var sb = new StringBuilder();
        var summary = HarnessMetrics.Summarize(runs);
        sb.AppendLine("# Claude Code の使い方の要改善箇所を探す");
        sb.AppendLine();
        sb.AppendLine($"このワークスペースで動いた Claude Code の会話の記録（{Date(since)}〜{Date(now)} の {runs.Count} 会話）を読み、");
        sb.AppendLine("作業環境（指示・スキル・フック・メモリ・検証の仕組み）のどこを直せば仕事が良くなるかを探し、結果をファイルに書いてほしい。");
        sb.AppendLine("**調べるだけ**で、リポジトリや設定は変えない。書くのは結果のファイル 1 つだけ。");
        if (!string.IsNullOrWhiteSpace(note))
        {
            sb.AppendLine();
            sb.AppendLine("## 人間が気になっていること（ここを最優先で調べ、結果に必ず含める）");
            sb.AppendLine();
            sb.AppendLine(note.Trim());
        }
        sb.AppendLine();
        sb.AppendLine("## 観点");
        sb.AppendLine();
        foreach (var (name, hint) in Aspects)
            sb.AppendLine($"- {name}：{hint}。");
        sb.AppendLine();
        sb.AppendLine("## 進め方");
        sb.AppendLine();
        sb.AppendLine("1. 記録は JSONL で 1 本が数 MB になる。全文を読まず、スクリプトで必要な行だけ引く。サブエージェントの記録は `<記録と同名のフォルダー>/subagents/*.jsonl` にある。");
        sb.AppendLine("2. まず**人間の発言をすべて**読む（`type` が `user` で `tool_result` でないもの。作業中に送られたものは `attachment` の `queued_command`）。訂正・やり直し・「要らない」「違う」「直っていない」が一番確かな手がかり。");
        sb.AppendLine("3. 失敗（`is_error`）・落ちたテストの名前・確かめ方を集め、**別の会話でも繰り返しているか**を数える。件数や失敗率だけで「良好」と決めない。");
        sb.AppendLine("4. 候補になった会話は前後を実際に読み、何が起きたかを確かめる。機械で拾った数は、誤検出を除いてから書く。");
        sb.AppendLine("5. いまの指示・スキル・メモリを読み、既に書いてあるのに守られていないのか、書いていないのか、指示のほうが今の好みとずれているのかを見分ける。");
        sb.AppendLine();
        sb.AppendLine("## 決まり");
        sb.AppendLine();
        sb.AppendLine("- 1 回きりの偶然は要改善箇所にしない。同じ原因はまとめて 1 件にし、直す効き目の大きい順に多くて 7 件。");
        sb.AppendLine("- 点数を付けない。「何会話で起きたか」と根拠（記録の絶対パスと行番号）で示す。");
        sb.AppendLine("- 直す場所を必ず書く。`permissions.deny` か hooks で止められるものはそれを、決まった手順はスキルを、どちらにもできない説明だけを `CLAUDE.md`／`AGENTS.md` に。コードやテストを直すべきなら、そう書く。ユーザー全体（`~/.claude`）はほかのワークスペースにも効くと断る。");
        sb.AppendLine("- 強制（hooks・`permissions.deny`）が効いた跡は記録の `hook error:`・`has been denied.`・`hook_blocking_error`・`hook_non_blocking_error`／`hook_cancelled` で引ける。文章で書いた禁止や必ずの手順のうち強制に移せるもの、対象の呼び出しが無いフックも見る。");
        sb.AppendLine("- 作業環境では直せないもの（依頼の曖昧さ・好みの調整）は要改善箇所にしない。");
        sb.AppendLine($"- 最初の指示が `{HarnessReviewStore.FolderName}` の依頼（`{HarnessReviewStore.FixPrefix}` で始まるものを除く）を読ませている会話は、この分析そのものなので数えない。");
        AppendPrevious(sb, previous, decisions);
        sb.AppendLine();
        sb.AppendLine("## 結果の書き方");
        sb.AppendLine();
        sb.AppendLine($"次の形の JSON を `{resultPath}` に UTF-8 で書く。文章は日本語で、読む人が会話を知らなくても分かるように書く。");
        sb.AppendLine();
        sb.AppendLine("```json");
        sb.AppendLine("""
            {
              "from": "11/28", "to": "12/27", "conversations": 90,
              "findings": [
                {
                  "id": "英小文字とハイフンの短い名前（前回と同じ問題なら同じ id）",
                  "title": "何が良くないかを 20 字ほどで",
                  "aspects": ["観点の名前"],
                  "status": "new か recurred（直したのにまた起きた）",
                  "conversations": 7,
                  "what": "何が起きているか。2〜4 文",
                  "evidence": [ { "path": "記録の絶対パス", "line": 123, "note": "その行で何が起きたか 1 文" } ],
                  "fix": { "where": "直すファイル 1 つのパス（決まらなければ場所の説明）", "how": "どう直すか。2〜4 文" }
                }
              ],
              "followUps": [ { "id": "前回の id", "title": "前回の題", "outcome": "resolved か recurred か unknown", "note": "そう言える根拠" } ],
              "aspects": [ { "name": "観点の名前（8 つすべて）", "verdict": "良好・様子見・要改善・判断できない のどれか", "note": "根拠を 1 文" } ]
            }
            """);
        sb.AppendLine("```");
        sb.AppendLine();
        sb.AppendLine("書いたら JSON として読めることを確かめ、最後に要点を 3 行ほどで返す。結果は Loomo のターミナルサポートの「分析」に出る。");
        sb.AppendLine();
        sb.AppendLine("## 数えたもの（Loomo が記録から）");
        sb.AppendLine();
        sb.AppendLine($"- 総トークン {FormatTokens(summary.Usage.Total)}・キャッシュ読込率 {Percent(summary.Usage.CacheReadRatio)}・ツール失敗率 {Percent(summary.ToolErrorRate)}");
        if (summary.MedianStartupInput is { } startup)
            sb.AppendLine($"- 開始時の入力（本体の最初の応答の入力。システムプロンプト・ツール定義・毎回読まれる指示の合計）の中央値 {FormatTokens(startup)}");

        if (components.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("## いまのハーネスの構成要素");
            sb.AppendLine();
            // ユーザー全体の Skill・エージェント・コマンドは数が多く、場所も決まっている（~/.claude/<種類>/）ので種類ごとに1行へ畳む。
            // Hook は設定ファイルの中身なので、ファイルの行とは別に挙げない（イベント名だけ添える）。
            static bool Folded(HarnessComponent c)
                => c.UserScope && c.Kind is HarnessComponentKind.Skill or HarnessComponentKind.Agent or HarnessComponentKind.Command;
            foreach (var c in components.Where(c => !Folded(c) && c.Kind != HarnessComponentKind.Hook))
            {
                var hooks = components.Where(h => h.Kind == HarnessComponentKind.Hook
                        && string.Equals(h.Path, c.Path, StringComparison.OrdinalIgnoreCase))
                    .Select(h => h.Name.Split('（')[0]).ToList();
                sb.AppendLine($"- {KindLabel(c.Kind)}{(c.UserScope ? "（ユーザー全体）" : "")} `{displayPath(c.Path)}`"
                    + (c.Lines is { } lines ? $"（{lines} 行{(c.AlwaysLoaded ? "・毎回読まれる" : "")}）" : "")
                    + (hooks.Count > 0 ? $"（hooks: {string.Join(", ", hooks)}）" : ""));
            }
            foreach (var group in components.Where(Folded).GroupBy(c => c.Kind))
                sb.AppendLine($"- {KindLabel(group.Key)}（ユーザー全体）{group.Count()} 件: {string.Join(", ", group.Select(c => c.Name))}");
        }

        AppendEnforcements(sb, enforcements ?? [], runs, displayPath);

        sb.AppendLine();
        sb.AppendLine("## 会話（新しい順）");
        sb.AppendLine();
        sb.AppendLine("| 開始 | 題 | 発言 | トークン | ツール／失敗 | 記録 |");
        sb.AppendLine("|---|---|---|---|---|---|");
        foreach (var run in runs.Take(MaxRuns))
        {
            var calls = $"{run.ToolCallCountExcludingRejected}／{run.ToolErrorCount}"
                + (run.SubagentCount > 0 ? $"（サブ {run.SubagentCount}）" : "");
            sb.AppendLine($"| {Time(run.StartedAt)} | {Cell(run.Title)} | {run.Prompts.Count} | "
                + $"{FormatTokens(run.Usage.Total)} | {calls} | `{run.TranscriptPath}` |");
        }
        if (runs.Count > MaxRuns)
            sb.AppendLine($"\nほか {runs.Count - MaxRuns} 会話（同じフォルダーにある古い記録）。");
        return sb.ToString();
    }

    /// <summary>1 件を直してもらう依頼。</summary>
    public static string BuildFix(HarnessReviewFinding finding, string resultPath)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"# 直してほしいこと：{finding.Title}");
        sb.AppendLine();
        sb.AppendLine("Claude Code の会話の記録を分析して見つかった要改善箇所。人間がこれを直すと決めた。");
        sb.AppendLine();
        sb.AppendLine($"- 何が起きているか：{finding.What}");
        sb.AppendLine($"- 直す場所：{finding.FixWhere}");
        sb.AppendLine($"- 直し方の案：{finding.FixHow}");
        if (finding.Evidence.Count > 0)
        {
            sb.AppendLine("- 根拠：");
            foreach (var e in finding.Evidence)
                sb.AppendLine($"  - `{e.Path}`:{e.Line} {e.Note}");
        }
        sb.AppendLine();
        sb.AppendLine("直す前に、見立てと案が今も合っているかを確かめる。合っていなければ直さずに理由を伝える。");
        sb.AppendLine("この 1 件だけを直し、ほかの変更は足さない。指示を足すなら短く、既にある節に寄せる。このワークスペースの作法（コミット・検証）に従う。");
        sb.AppendLine();
        sb.AppendLine("## 終わったら");
        sb.AppendLine();
        sb.AppendLine($"直した・直さなかったのどちらでも、最後に必ず `{resultPath}` へ次の形の JSON（UTF-8）を書く。人間はこれを画面で読む。");
        sb.AppendLine();
        sb.AppendLine("```json");
        sb.AppendLine("""{ "outcome": "fixed", "summary": "何をどう変えたかと、どう確かめたか", "commits": ["作ったコミットのハッシュ（古い順）"], "repository": "そのリポジトリの絶対パス" }""");
        sb.AppendLine("```");
        sb.AppendLine();
        sb.AppendLine("- `outcome`：直したなら `fixed`、直さなかったなら `notFixed`（`summary` に理由と、人間が決めることを書く）。");
        sb.AppendLine("- `summary`：2〜5 文の日本語。確かめていないことがあれば、それも書く。");
        sb.AppendLine("- `commits`：git の外のファイルだけを変えたなら空の配列。");
        return sb.ToString();
    }

    private static void AppendPrevious(StringBuilder sb, HarnessReview? previous, IReadOnlyDictionary<string, HarnessReviewDecision>? decisions)
    {
        decisions ??= new Dictionary<string, HarnessReviewDecision>();
        var dismissed = decisions.Where(d => d.Value.Kind == HarnessDecisionKind.Dismissed).ToList();
        if (previous is null && dismissed.Count == 0)
            return;
        sb.AppendLine();
        sb.AppendLine("## 前回の分析");
        sb.AppendLine();
        if (previous is not null)
        {
            sb.AppendLine($"前回は {previous.At.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)}。"
                + "「直すよう頼んだ」ものは、**頼んだ日時より後の会話**と実際の変更を見て `followUps` に答え合わせを書く"
                + "（起きる場面が無かったなら unknown）。また起きていたら `findings` にも同じ id・`recurred` で載せる。");
            sb.AppendLine("頼んでいないものは、まだ起きていれば同じ id で載せ、もう起きていなければ載せない。");
            sb.AppendLine();
            foreach (var f in previous.Findings.Where(f => dismissed.All(d => d.Key != f.Id)))
            {
                var asked = decisions.TryGetValue(f.Id, out var d) && d.Kind == HarnessDecisionKind.Requested
                    ? $"直すよう頼んだ（{Time(d.At)}）" : "頼んでいない";
                sb.AppendLine($"- `{f.Id}` {f.Title}：{asked}。直す場所 {f.FixWhere}");
            }
            // 前回「判断できない」だった答え合わせは、次の分析へ持ち越す。
            foreach (var f in previous.FollowUps.Where(f => f.Outcome == HarnessFollowUpOutcome.Unknown && previous.Findings.All(x => x.Id != f.Id)))
                sb.AppendLine($"- `{f.Id}` {f.Title}：前に直すよう頼み、前回は判断できなかった"
                    + (decisions.TryGetValue(f.Id, out var d) ? $"（頼んだのは {Time(d.At)}）" : ""));
        }
        if (dismissed.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("人間が見送ったもの（要改善箇所に載せない。言い換えた同じ問題も載せない）：");
            foreach (var (id, d) in dismissed)
                sb.AppendLine($"- `{id}` {d.Title}");
        }
    }

    /// <summary>強制の設定と、記録に残った跡（§37.12）。どの設定の跡か1つに決まらないものは別に数える。</summary>
    private static void AppendEnforcements(StringBuilder sb, IReadOnlyList<HarnessEnforcement> enforcements,
        IReadOnlyList<HarnessRun> runs, Func<string, string> displayPath)
    {
        var usage = HarnessEnforcementMatch.Count(enforcements, runs);
        sb.AppendLine();
        sb.AppendLine("## 強制（hooks・permissions）の設定と、期間内に記録に残った跡");
        sb.AppendLine();
        if (enforcements.Count == 0)
            sb.AppendLine("- 設定ファイルに hooks・`permissions.deny`／`ask` は無い。");
        foreach (var e in enforcements)
        {
            var where = $"`{displayPath(e.SettingsPath)}`{(e.Line is { } line ? $":{line}" : "")}{(e.UserScope ? "（ユーザー全体）" : "")}";
            var rule = e.Kind == HarnessEnforcementKind.Hook ? $" `{Cell(e.Rule)}`" : "";
            sb.AppendLine($"- {HarnessEnforcementText.KindLabel(e.Kind)} {HarnessEnforcementText.Name(e)}{rule} — {where}: "
                + HarnessEnforcementText.Usage(e, usage.For(e)));
        }
        if (usage.Unattributed.Count > 0)
        {
            sb.AppendLine($"- どの設定か特定できない跡（プラグインのフック・同じ呼び出しに掛かる複数のフック）:");
            foreach (var g in usage.Unattributed.GroupBy(o => (o.SourceLabel, o.KindLabel)).OrderByDescending(g => g.Count()))
                sb.AppendLine($"  - {g.Key.SourceLabel}が{g.Key.KindLabel} {g.Count()} 回（例: `{g.First().TranscriptPath}`:{g.First().LineNumber}）");
        }
    }

    /// <summary>トークン数の短い表記（3.08B / 1.2M / 34.5k / 812）。</summary>
    public static string FormatTokens(long tokens) => tokens switch
    {
        >= 1_000_000_000 => (tokens / 1_000_000_000.0).ToString("0.00", CultureInfo.InvariantCulture) + "B",
        >= 1_000_000 => (tokens / 1_000_000.0).ToString("0.0", CultureInfo.InvariantCulture) + "M",
        >= 1_000 => (tokens / 1_000.0).ToString("0.0", CultureInfo.InvariantCulture) + "k",
        _ => tokens.ToString(CultureInfo.InvariantCulture),
    };

    private static string Percent(double? ratio)
        => ratio is { } r ? (r * 100).ToString("0.0", CultureInfo.InvariantCulture) + "%" : "—";

    private static string Date(DateTimeOffset at) => at.ToLocalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string Time(DateTimeOffset? at)
        => at is { } t ? t.ToLocalTime().ToString("MM/dd HH:mm", CultureInfo.InvariantCulture) : "—";

    /// <summary>表のセルに入れられる形（改行と <c>|</c> を潰し、長い題は切る）。</summary>
    private static string Cell(string text)
    {
        var flat = text.Replace("\r", " ").Replace("\n", " ").Replace("|", "／").Trim();
        return flat.Length <= 60 ? flat : flat[..60] + "…";
    }

    private static string KindLabel(HarnessComponentKind kind) => kind switch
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
}
