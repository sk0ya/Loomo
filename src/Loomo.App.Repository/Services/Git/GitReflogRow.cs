using System.Globalization;
using sk0ya.Loomo.Core.Git;

namespace sk0ya.Loomo.App.Services;

/// <summary>
/// 操作ログ（reflog）の1行。記録そのもの（<see cref="Entry"/>）に、一覧で読むための言い換え
/// （日付の見出し・時刻・種類の名前）と「どの ref からも辿れない」印を添える。
/// </summary>
public sealed class GitReflogRow
{
    public GitReflogRow(GitReflogEntry entry, bool isLost, DateTimeOffset now)
    {
        Entry = entry;
        IsLost = isLost;
        var local = entry.Time?.ToLocalTime();
        DayLabel = local is { } day ? GitReflogTimeFormat.Day(day, now) : "日時不明";
        TimeLabel = local?.ToString("HH:mm", CultureInfo.InvariantCulture) ?? "";
        AbsoluteTime = local?.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) ?? "";
        RelativeTime = local is { } time ? RelativeAgeText.Coarse(now - time) : "";
    }

    public GitReflogEntry Entry { get; }

    /// <summary>このコミットはどのブランチ・タグ・リモート追跡ブランチ・HEAD からも辿れない
    /// （放っておくと gc で消える＝取り戻すならいま）。</summary>
    public bool IsLost { get; }

    /// <summary>その ref のいまの位置（最新の記録）。</summary>
    public bool IsCurrent => Entry.Index == 0;

    /// <summary>日付の見出し（「今日」「昨日」「9月12日（金）」）。一覧はこれで区切る。</summary>
    public string DayLabel { get; }

    public string TimeLabel { get; }
    public string AbsoluteTime { get; }
    public string RelativeTime { get; }

    public string KindLabel => GitReflogTimeFormat.KindLabel(Entry.Kind);
    public GitReflogKind Kind => Entry.Kind;
    public string Description => Entry.Description;
    public string ShortHash => Entry.ShortHash;
    public string Selector => Entry.Selector;

    /// <summary>行のツールチップ：言い換える前の git の記録も添える（言い換えを疑えるように）。</summary>
    public string ToolTipText =>
        $"{Description}\n{AbsoluteTime}（{RelativeTime}）  {Selector}  {ShortHash}\ngit: {Entry.Message}"
        + (IsLost ? "\n\nこのコミットはどのブランチからも辿れません。ブランチを作れば取り戻せます。" : "");

    /// <summary>コミット一覧と同じ操作（ブランチ作成・チェックアウト・リセット）へ渡すための形。</summary>
    public GitLogRow ToLogRow() => new(
        "", Entry.Hash, Entry.ShortHash, Entry.Author, AbsoluteTime, null, Entry.Subject);
}

/// <summary>操作ログの時刻・種類の言い換え（純ロジック）。</summary>
public static class GitReflogTimeFormat
{
    private static readonly string[] Weekdays = { "日", "月", "火", "水", "木", "金", "土" };

    public static string Day(DateTimeOffset time, DateTimeOffset now)
    {
        var date = time.Date;
        var today = now.ToOffset(time.Offset).Date;
        if (date == today) return "今日";
        if (date == today.AddDays(-1)) return "昨日";
        var weekday = Weekdays[(int)date.DayOfWeek];
        return date.Year == today.Year
            ? $"{date.Month}月{date.Day}日（{weekday}）"
            : $"{date.Year}年{date.Month}月{date.Day}日（{weekday}）";
    }

    public static string KindLabel(GitReflogKind kind) => kind switch
    {
        GitReflogKind.Commit => "コミット",
        GitReflogKind.Amend => "修正",
        GitReflogKind.Merge => "マージ",
        GitReflogKind.Checkout => "切替",
        GitReflogKind.Reset => "リセット",
        GitReflogKind.Rebase => "リベース",
        GitReflogKind.Pull => "プル",
        GitReflogKind.CherryPick => "ピック",
        GitReflogKind.Revert => "リバート",
        GitReflogKind.Branch => "ブランチ",
        GitReflogKind.Clone => "クローン",
        GitReflogKind.Sync => "同期",
        GitReflogKind.Stash => "スタッシュ",
        _ => "その他",
    };
}
