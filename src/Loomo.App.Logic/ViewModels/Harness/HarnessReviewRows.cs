using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using sk0ya.Loomo.Core.Harness;
using sk0ya.Loomo.Services;

namespace sk0ya.Loomo.App.ViewModels;

public enum HarnessReviewRowKind { Open, NotFixed, Requested, Fixed, Dismissed, FollowUp, Aspect }

/// <summary>会話の一言（根拠の前後のやり取り）。</summary>
public sealed class HarnessExcerptRow(HarnessExcerptLine line)
{
    public string Speaker => line.Speaker switch { HarnessSpeaker.Human => "あなた", HarnessSpeaker.Claude => "Claude", _ => "ツール" };
    public string Text => line.Text;
    public bool IsTarget => line.IsTarget;
}

/// <summary>根拠の 1 行。押すと、その場に前後のやり取りを出す。</summary>
public sealed partial class HarnessEvidenceRow(HarnessReviewEvidence evidence, string conversation, bool exists) : ObservableObject
{
    public HarnessReviewEvidence Evidence => evidence;
    /// <summary>会話の開始と題（記録がもう無ければファイル名）。</summary>
    public string Conversation => conversation;
    public string Note => evidence.Note;
    public bool Exists => exists;
    public string Tip => exists ? "前後のやり取り" : "この会話の記録はもう残っていない";

    [ObservableProperty] private bool _isOpen;
    [ObservableProperty] private IReadOnlyList<HarnessExcerptRow> _excerpt = [];
    /// <summary>やり取りを出せない理由。無ければ空。</summary>
    [ObservableProperty] private string _excerptProblem = "";
}

/// <summary>分析タブの左の一覧の 1 行と、右に出す中身。</summary>
public sealed class HarnessReviewRow
{
    public required string Key { get; init; }
    public required HarnessReviewRowKind Kind { get; init; }
    public required string Title { get; init; }
    /// <summary>行の右端の短い添え書き（再発・7会話）。</summary>
    public string Meta { get; init; } = "";
    /// <summary>右の題の下（観点・頼んだ日時）。</summary>
    public string SubTitle { get; init; } = "";
    public string What { get; init; } = "";
    public IReadOnlyList<HarnessEvidenceRow> Evidence { get; init; } = [];
    public string FixWhere { get; init; } = "";
    public string FixHow { get; init; } = "";
    /// <summary>直す場所がいま開けるファイルなら、その絶対パス。</summary>
    public string? FixPath { get; init; }
    public HarnessReviewFinding? Finding { get; init; }
    /// <summary>頼んだ結果（直した内容、直さなかった理由）。まだ無ければ null。</summary>
    public HarnessFixResult? Result { get; init; }
    /// <summary>頼んだ Claude Code のタブ。</summary>
    public Guid? TabId { get; init; }
    /// <summary>「直してもらう」「見送る」を覚える鍵（要改善箇所の id）。</summary>
    public string? DecisionId { get; init; }

    public string Group => Kind switch
    {
        HarnessReviewRowKind.Open => "要改善",
        HarnessReviewRowKind.NotFixed => "直さなかった",
        HarnessReviewRowKind.Requested => "直すよう頼んだ",
        HarnessReviewRowKind.Fixed => "直した",
        HarnessReviewRowKind.FollowUp => "前に頼んだことの確認",
        HarnessReviewRowKind.Aspect => "観点ごとの見立て",
        _ => "見送り",
    };

    public bool HasFix => FixWhere.Length > 0 || FixHow.Length > 0;
    public bool HasEvidence => Evidence.Count > 0;
    public bool CanOpenFix => FixPath is not null;
    /// <summary>主の操作が「直してもらう」。</summary>
    public bool CanRequest => Kind is HarnessReviewRowKind.Open or HarnessReviewRowKind.NotFixed;
    /// <summary>もう頼んである。頼み直しは従の操作。</summary>
    public bool CanRequestAgain => Kind is HarnessReviewRowKind.Requested or HarnessReviewRowKind.Fixed;
    /// <summary>まだ人間が決めていない（直さなかったものは、もう一度決めてもらう）。</summary>
    public bool IsOpen => CanRequest;
    public bool IsDismissed => Kind == HarnessReviewRowKind.Dismissed;
    public bool HasResult => Result is { Summary.Length: > 0 };
    public string ResultTitle => Result is { Fixed: true } ? "直した内容" : "直さなかった理由";
    public bool CanShowChanges => Result is { Commits.Count: > 0 };
    public bool CanShowFixTerminal => Kind == HarnessReviewRowKind.Requested && TabId is not null;

    /// <summary>画面の読み上げ用。</summary>
    public override string ToString() => Meta.Length == 0 ? $"{Group} {Title}" : $"{Group} {Title} {Meta}";
}

/// <summary>結果と人間の選択から一覧を組む（純ロジック）。</summary>
public static class HarnessReviewRows
{
    /// <param name="fixes">頼んだ結果（鍵は要改善箇所の id）。</param>
    /// <param name="conversationOf">記録のパスから会話の名前（開始と題）。読み込んでいなければ null。</param>
    /// <param name="fixPathOf">直す場所の文字列から開けるファイル。無ければ null。</param>
    public static (IReadOnlyList<HarnessReviewRow> Main, IReadOnlyList<HarnessReviewRow> Others) Build(
        HarnessReview review, IReadOnlyDictionary<string, HarnessReviewDecision> decisions,
        IReadOnlyDictionary<string, HarnessFixResult> fixes, Func<string, string?> conversationOf, Func<string, string?> fixPathOf)
    {
        var main = new List<HarnessReviewRow>();
        var others = new List<HarnessReviewRow>();
        foreach (var f in review.Findings)
        {
            decisions.TryGetValue(f.Id, out var decision);
            var result = decision is { Kind: HarnessDecisionKind.Requested } && decision.ReviewId == review.Id ? fixes.GetValueOrDefault(f.Id) : null;
            var kind = decision switch
            {
                { Kind: HarnessDecisionKind.Dismissed } => HarnessReviewRowKind.Dismissed,
                { Kind: HarnessDecisionKind.Requested } d when d.ReviewId == review.Id => result switch
                {
                    null => HarnessReviewRowKind.Requested,
                    { Fixed: true } => HarnessReviewRowKind.Fixed,
                    _ => HarnessReviewRowKind.NotFixed,
                },
                _ => HarnessReviewRowKind.Open,
            };
            var row = new HarnessReviewRow
            {
                Key = "finding:" + f.Id, DecisionId = f.Id, Kind = kind, Title = f.Title, Finding = f, What = f.What,
                Result = result, TabId = decision?.TabId,
                Meta = kind switch
                {
                    HarnessReviewRowKind.Requested when decision!.Stopped => "途中で終わった",
                    HarnessReviewRowKind.Requested when decision!.RequestId is not null => "作業中",
                    HarnessReviewRowKind.Fixed => "",
                    _ => string.Join("・", new[] { f.Recurred ? "再発" : null, f.Conversations is { } n ? $"{n}会話" : null }.Where(x => x is not null)),
                },
                SubTitle = string.Join("・", f.Aspects)
                    + (kind is HarnessReviewRowKind.Requested or HarnessReviewRowKind.Fixed or HarnessReviewRowKind.NotFixed ? $"　{HarnessFormat.Time(decision!.At)} に頼んだ" : ""),
                Evidence = f.Evidence.Select(e => new HarnessEvidenceRow(e,
                    (IsRecord(e.Path) ? conversationOf(e.Path) : null) ?? Path.GetFileNameWithoutExtension(e.Path), IsRecord(e.Path))).ToList(),
                FixWhere = f.FixWhere, FixHow = f.FixHow, FixPath = fixPathOf(f.FixWhere),
            };
            (kind == HarnessReviewRowKind.Dismissed ? others : main).Add(row);
        }
        main = main.OrderBy(r => r.Kind).ToList(); // 頼んだものは要改善の後ろへ（中の並びは結果のまま）
        // また起きたものは要改善の側に出ている。ここには直ったもの・まだ分からないものだけを並べる。
        others.InsertRange(0, review.Aspects.Select(a => new HarnessReviewRow
        {
            Key = "aspect:" + a.Name, Kind = HarnessReviewRowKind.Aspect, Title = a.Name, Meta = a.Verdict, SubTitle = a.Verdict, What = a.Note,
        }));
        others.InsertRange(0, review.FollowUps.Where(f => f.Outcome != HarnessFollowUpOutcome.Recurred || review.Findings.All(x => x.Id != f.Id))
            .Select(f => new HarnessReviewRow
            {
                Key = "follow:" + f.Id, Kind = HarnessReviewRowKind.FollowUp, Title = f.Title, Meta = OutcomeLabel(f.Outcome),
                SubTitle = OutcomeLabel(f.Outcome), What = f.Note,
            }));
        // 前の分析で見送ったもの（いまの結果には載らない）も、取り消せるように残す。
        others.AddRange(decisions.Where(d => d.Value.Kind == HarnessDecisionKind.Dismissed && review.Findings.All(f => f.Id != d.Key))
            .OrderByDescending(d => d.Value.At)
            .Select(d => new HarnessReviewRow
            {
                Key = "finding:" + d.Key, DecisionId = d.Key, Kind = HarnessReviewRowKind.Dismissed, Title = d.Value.Title,
                SubTitle = $"{HarnessFormat.Time(d.Value.At)} に見送り",
            }));
        return (main, others);
    }

    /// <summary>「直す場所」が開けるファイルなら絶対パス。文章の中のパスは探さない（丸ごとか、最初の語だけを見る）。</summary>
    internal static string? ResolveFixPath(string where, IReadOnlyList<string> folders)
    {
        var whole = where.Trim().Trim('`');
        foreach (var candidate in new[] { whole, whole.Split([' ', '　', '（', '(', '、', '＋', '`'], 2)[0] })
        {
            if (candidate.Length == 0 || candidate.IndexOfAny(Path.GetInvalidPathChars()) >= 0)
                continue;
            var path = candidate.StartsWith("~/", StringComparison.Ordinal) || candidate.StartsWith("~\\", StringComparison.Ordinal)
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), candidate[2..]) : candidate;
            var found = Path.IsPathFullyQualified(path)
                ? (File.Exists(path) ? path : null)
                : folders.Select(f => Path.Combine(f, path)).FirstOrDefault(File.Exists);
            if (found is not null)
                return Path.GetFullPath(found);
        }
        return null;
    }

    private static string OutcomeLabel(HarnessFollowUpOutcome outcome) => outcome switch
    {
        HarnessFollowUpOutcome.Resolved => "再発なし",
        HarnessFollowUpOutcome.Recurred => "再発",
        _ => "判断できない",
    };

    /// <summary>開いてよい根拠か。結果は Claude Code が書いたものなので、会話の記録（.jsonl）だけを相手にする。</summary>
    private static bool IsRecord(string path)
        => Path.IsPathFullyQualified(path) && path.EndsWith(".jsonl", StringComparison.OrdinalIgnoreCase) && File.Exists(path);
}
