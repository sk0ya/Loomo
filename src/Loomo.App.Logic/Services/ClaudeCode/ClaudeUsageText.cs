using System.Globalization;
using sk0ya.Loomo.App.ViewModels;

namespace sk0ya.Loomo.App.Services;

/// <summary>Claude Code の使用量の文（純関数）。</summary>
public static class ClaudeUsageText
{
    /// <summary>ヘッダーの短い表示。5時間枠の%（無い応答なら週枠）。</summary>
    public static string FormatLabel(ClaudeUsage usage) =>
        (usage.FiveHour ?? usage.SevenDay) is { } window ? Percent(window.Percent) : "";

    /// <summary>ツールチップの行。枠の長さが分かっているので、リセット時刻から「枠のどこまで時間が経ったか」も出す。</summary>
    public static IReadOnlyList<ClaudeUsageRow> BuildRows(ClaudeUsage usage, DateTimeOffset now)
    {
        var rows = new List<ClaudeUsageRow>(2);
        if (usage.FiveHour is { } five) rows.Add(BuildRow("5時間", five, TimeSpan.FromHours(5), now));
        if (usage.SevenDay is { } week) rows.Add(BuildRow("週", week, TimeSpan.FromDays(7), now));
        return rows;
    }

    private static ClaudeUsageRow BuildRow(string name, ClaudeUsageWindow window, TimeSpan length, DateTimeOffset now)
    {
        double? elapsed = null;
        var remaining = "";
        var resetAt = "";
        if (window.ResetsAt is { } reset)
        {
            var left = reset - now;
            elapsed = Math.Clamp(100 * (1 - left / length), 0, 100);
            remaining = FormatRemaining(left);
            resetAt = FormatTime(reset, now);
        }
        return new ClaudeUsageRow($"{name}  {Percent(window.Percent)}", window.Percent, elapsed,
            remaining, resetAt, window.Percent >= ClaudeUsageViewModel.WarningPercent);
    }

    /// <summary>リセットまでの残り（「15分」「2時間34分」「4日15時間」）。過ぎていれば「まもなく」。</summary>
    public static string FormatRemaining(TimeSpan left) =>
        left <= TimeSpan.Zero ? "まもなく"
        : left.TotalHours >= 24 ? $"{(int)left.TotalDays}日{left.Hours}時間"
        : left.TotalMinutes >= 60 ? $"{(int)left.TotalHours}時間{left.Minutes}分"
        : $"{Math.Max(1, (int)Math.Ceiling(left.TotalMinutes))}分";

    /// <summary>ツールチップの末尾。保存した値を起動直後に出すので、前日以前の値なら日付も付ける。</summary>
    public static string FormatFooter(
        DateTimeOffset? fetchedAt, ClaudeUsageProblem problem, DateTimeOffset? retryAt, DateTimeOffset now)
    {
        var at = fetchedAt is { } t ? FormatTime(t, now) + " 時点" : "";
        var state = problem switch
        {
            ClaudeUsageProblem.TokenExpired => "・認証の期限切れで停止中（Claude Code を使うと再開）",
            ClaudeUsageProblem.RateLimited => retryAt is { } r
                ? $"・取得制限中（{FormatTime(r, now)} から再開）"
                : "・取得制限中",
            ClaudeUsageProblem.Failed => "・直近の取得に失敗",
            _ => "",
        };
        return $"{at}{state}　クリックで更新";
    }

    private static string FormatTime(DateTimeOffset time, DateTimeOffset now)
    {
        var local = time.ToLocalTime();
        return local.Date == now.ToLocalTime().Date
            ? local.ToString("HH:mm", CultureInfo.InvariantCulture)
            : local.ToString("M/d HH:mm", CultureInfo.InvariantCulture);
    }

    private static string Percent(double value) => $"{Math.Round(value).ToString(CultureInfo.InvariantCulture)}%";
}
