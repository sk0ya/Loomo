using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace sk0ya.Loomo.Core.Harness;

/// <summary>要改善箇所の根拠 1 つ（会話の記録の行）。</summary>
public sealed record HarnessReviewEvidence(string Path, int Line, string Note);

/// <summary>要改善箇所 1 つ。<see cref="Id"/> は分析を跨いで同じ問題を指す（見送り・再発の突き合わせに使う）。</summary>
public sealed record HarnessReviewFinding(
    string Id, string Title, IReadOnlyList<string> Aspects, bool Recurred, int? Conversations, string What,
    IReadOnlyList<HarnessReviewEvidence> Evidence, string FixWhere, string FixHow);

public enum HarnessFollowUpOutcome { Unknown, Resolved, Recurred }

/// <summary>前に直してもらったことの答え合わせ。</summary>
public sealed record HarnessReviewFollowUp(string Id, string Title, HarnessFollowUpOutcome Outcome, string Note);

/// <summary>観点ごとの見立て（良好・様子見・要改善・判断できない）。</summary>
public sealed record HarnessReviewAspect(string Name, string Verdict, string Note);

/// <summary>Claude Code が書いた分析の結果 1 回ぶん（§37.5）。</summary>
public sealed record HarnessReview(
    string Id, DateTimeOffset At, string From, string To, int? Conversations,
    IReadOnlyList<HarnessReviewFinding> Findings,
    IReadOnlyList<HarnessReviewFollowUp> FollowUps,
    IReadOnlyList<HarnessReviewAspect> Aspects);

public enum HarnessDecisionKind { Requested, Dismissed }

/// <summary>要改善箇所を人間がどうしたか。<see cref="ReviewId"/> はそのとき見ていた分析
/// ——「頼んだ」はその分析の中だけで効き（次の分析で再発していればまた出す）、「見送り」は取り消すまで効く。</summary>
/// <param name="RequestId">「直してもらう」の依頼の名前。Claude Code は終わりに同じ名前の <c>.json</c> へ結果を書く。</param>
/// <param name="TabId">頼んだ Claude Code の居るターミナルのタブ。</param>
/// <param name="Stopped">結果を書かないまま Claude Code が終わった。</param>
public sealed record HarnessReviewDecision(HarnessDecisionKind Kind, DateTimeOffset At, string Title, string ReviewId,
    string? RequestId = null, Guid? TabId = null, bool Stopped = false);

/// <summary>「直してもらう」の結果（Claude Code が書く）。</summary>
/// <param name="Fixed">直した。false なら、見立てが合わない等で直さなかった。</param>
/// <param name="Commits">作ったコミット（古い順）。git の外だけを変えたなら空。</param>
/// <param name="Repository">コミットのあるリポジトリ。空ならワークスペースのフォルダー。</param>
public sealed record HarnessFixResult(bool Fixed, string Summary, IReadOnlyList<string> Commits, string Repository);

/// <summary>始めたがまだ結果を読めていない分析。</summary>
public sealed record HarnessPendingReview(string Id, DateTimeOffset StartedAt, Guid? TabId, string? Note);

/// <summary>結果のファイルが約束の形でない。<see cref="Exception.Message"/> は人間向け。</summary>
public sealed class HarnessReviewFormatException(string message) : Exception(message);

/// <summary>
/// 分析の依頼・結果・人間の選択の置き場（<c>%APPDATA%/Loomo/harness-reviews/&lt;フォルダー&gt;/</c>、§37.5）。リポジトリには何も書かない。
/// 依頼は <c>&lt;id&gt;.request.md</c>、結果は Claude Code が <c>&lt;id&gt;.json</c> に書く。古い結果は消さない。
/// </summary>
public sealed class HarnessReviewStore(string root)
{
    public const string FolderName = "harness-reviews";

    /// <summary>「直してもらう」の依頼のファイル名の頭。</summary>
    public const string FixPrefix = "fix-";

    /// <summary>分析そのものの会話か（指示に依頼のパスが必ず入る）。「直してもらう」の会話はふだんの作業なので含めない。</summary>
    public static bool IsReviewRun(HarnessRun run)
        => run.Prompts.FirstOrDefault() is { } prompt && prompt.Contains(FolderName, StringComparison.Ordinal)
           && prompt.Contains(".request.md", StringComparison.Ordinal) && !prompt.Contains(FixPrefix, StringComparison.Ordinal);

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        NumberHandling = JsonNumberHandling.AllowReadingFromString,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    /// <summary>ワークスペースの置き場。</summary>
    /// <param name="workspaceKey">記録フォルダーと同じ作りの名前（英数字以外を - にしたもの）。</param>
    /// <param name="workspaceFolder">プライマリフォルダー。別のフォルダーが同じ名前に潰れても混ざらないよう、パスの印を足す。</param>
    public string DirectoryFor(string workspaceKey, string workspaceFolder)
    {
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(workspaceFolder)).ToUpperInvariant();
        var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(full)))[..8];
        return Path.Combine(root, FolderName, $"{workspaceKey}-{hash}");
    }

    public static string NewId(DateTimeOffset now) => now.ToLocalTime().ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
    public static string RequestPath(string directory, string id) => Path.Combine(directory, id + ".request.md");
    public static string ResultPath(string directory, string id) => Path.Combine(directory, id + ".json");

    /// <summary>いちばん新しい読める結果。読めないものは飛ばす（書きかけ・壊れたものは、始めた分析の側で知らせる）。</summary>
    public static HarnessReview? LoadLatest(string directory)
    {
        if (!Directory.Exists(directory))
            return null;
        foreach (var file in Directory.EnumerateFiles(directory, "*.json")
                     .Where(f => IdTime(Path.GetFileNameWithoutExtension(f)) is not null)
                     .OrderByDescending(Path.GetFileName, StringComparer.Ordinal))
        {
            try { return Parse(Path.GetFileNameWithoutExtension(file), File.ReadAllText(file)); }
            catch (Exception ex) when (ex is HarnessReviewFormatException or IOException or UnauthorizedAccessException) { }
        }
        return null;
    }

    private static DateTimeOffset? IdTime(string id)
        => DateTime.TryParseExact(id, "yyyyMMdd-HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var t) ? t : null;

    /// <summary>結果を読む。約束の形でなければ <see cref="HarnessReviewFormatException"/>。余計な項目は無視し、欠けた項目は空にする。</summary>
    public static HarnessReview Parse(string id, string json)
    {
        ReviewDto? dto;
        try { dto = JsonSerializer.Deserialize<ReviewDto>(json, Json); }
        catch (JsonException ex) { throw new HarnessReviewFormatException($"JSON として読めない（{(ex.LineNumber ?? 0) + 1} 行目）"); }
        if (dto?.Findings is null)
            throw new HarnessReviewFormatException("要改善箇所の一覧（findings）が無い");

        var findings = new List<HarnessReviewFinding>();
        foreach (var f in dto.Findings)
        {
            if (f is null || string.IsNullOrWhiteSpace(f.Title))
                continue;
            var key = string.IsNullOrWhiteSpace(f.Id) ? f.Title.Trim() : f.Id.Trim();
            if (findings.Any(x => x.Id == key))
                continue;
            findings.Add(new HarnessReviewFinding(key, f.Title.Trim(), Texts(f.Aspects), f.Status?.Trim() == "recurred", f.Conversations,
                Text(f.What),
                (f.Evidence ?? []).Where(e => !string.IsNullOrWhiteSpace(e?.Path))
                    .Select(e => new HarnessReviewEvidence(e!.Path!.Trim(), Math.Max(0, e.Line ?? 0), Text(e.Note))).ToList(),
                Text(f.Fix?.Where), Text(f.Fix?.How)));
        }
        return new HarnessReview(id, IdTime(id) ?? DateTimeOffset.MinValue, Text(dto.From), Text(dto.To), dto.Conversations, findings,
            (dto.FollowUps ?? []).Where(f => !string.IsNullOrWhiteSpace(f?.Title))
                .Select(f => new HarnessReviewFollowUp(Text(f!.Id), Text(f.Title), f.Outcome?.Trim() switch
                {
                    "resolved" => HarnessFollowUpOutcome.Resolved,
                    "recurred" => HarnessFollowUpOutcome.Recurred,
                    _ => HarnessFollowUpOutcome.Unknown,
                }, Text(f.Note))).ToList(),
            (dto.Aspects ?? []).Where(a => !string.IsNullOrWhiteSpace(a?.Name))
                .Select(a => new HarnessReviewAspect(Text(a!.Name), Text(a.Verdict), Text(a.Note))).ToList());
    }

    private static string Text(string? value) => value?.Trim() ?? "";
    private static IReadOnlyList<string> Texts(IEnumerable<string?>? values)
        => (values ?? []).Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v!.Trim()).ToList();

    // ===== 始めた分析・人間の選択 =====

    public static HarnessPendingReview? LoadPending(string directory) => Read<HarnessPendingReview>(Path.Combine(directory, "pending.json"));

    public static void SavePending(string directory, HarnessPendingReview? pending)
    {
        var path = Path.Combine(directory, "pending.json");
        if (pending is null) File.Delete(path);
        else Write(path, pending);
    }

    public static Dictionary<string, HarnessReviewDecision> LoadDecisions(string directory)
        => Read<Dictionary<string, HarnessReviewDecision>>(Path.Combine(directory, "decisions.json")) ?? new(StringComparer.Ordinal);

    public static void SaveDecisions(string directory, IReadOnlyDictionary<string, HarnessReviewDecision> decisions)
        => Write(Path.Combine(directory, "decisions.json"), decisions);

    /// <summary>「直してもらう」の結果。まだ書かれていない・約束の形でないなら null。</summary>
    public static HarnessFixResult? LoadFix(string directory, string requestId)
        => Read<FixResultDto>(ResultPath(directory, requestId)) is { Outcome: { } outcome } dto && outcome.Trim() is ("fixed" or "notFixed")
            ? new HarnessFixResult(dto.Outcome!.Trim() == "fixed", Text(dto.Summary),
                Texts(dto.Commits).Where(c => c.Length is >= 7 and <= 64 && c.All(char.IsAsciiHexDigit)).ToList(), Text(dto.Repository))
            : null;

    /// <summary>頼んだものの結果（鍵は要改善箇所の id）。まだ無いものは入れない。</summary>
    public static Dictionary<string, HarnessFixResult> LoadFixes(string directory, IEnumerable<KeyValuePair<string, HarnessReviewDecision>> decisions)
    {
        var fixes = new Dictionary<string, HarnessFixResult>(StringComparer.Ordinal);
        foreach (var (id, decision) in decisions)
            if (decision is { Kind: HarnessDecisionKind.Requested, RequestId: { } request } && LoadFix(directory, request) is { } fix)
                fixes[id] = fix;
        return fixes;
    }

    /// <summary>始めた分析の結果。まだ書かれていなければ全部 null、読めなければ書かれていた中身と理由。</summary>
    public static (HarnessReview? Review, string? Text, string? Error) LoadResult(string directory, string id)
    {
        var path = ResultPath(directory, id);
        if (!File.Exists(path))
            return default;
        var text = File.ReadAllText(path);
        try { return (Parse(id, text), text, null); }
        catch (HarnessReviewFormatException ex) { return (null, text, ex.Message); }
    }

    private static T? Read<T>(string path) where T : class
    {
        try { return File.Exists(path) ? JsonSerializer.Deserialize<T>(File.ReadAllText(path), Json) : null; }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException) { return null; }
    }

    private static void Write<T>(string path, T value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(value, Json));
        File.Move(temp, path, overwrite: true);
    }

    private sealed record ReviewDto(string? From, string? To, int? Conversations, List<FindingDto?>? Findings,
        List<FollowUpDto?>? FollowUps, List<AspectDto?>? Aspects);
    private sealed record FindingDto(string? Id, string? Title, List<string?>? Aspects, string? Status, int? Conversations, string? What,
        List<EvidenceDto?>? Evidence, FixDto? Fix);
    private sealed record EvidenceDto(string? Path, int? Line, string? Note);
    private sealed record FixResultDto(string? Outcome, string? Summary, List<string?>? Commits, string? Repository);
    private sealed record FixDto(string? Where, string? How);
    private sealed record FollowUpDto(string? Id, string? Title, string? Outcome, string? Note);
    private sealed record AspectDto(string? Name, string? Verdict, string? Note);
}
