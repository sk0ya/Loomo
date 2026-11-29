namespace sk0ya.Loomo.App.Services;

/// <summary>経過時間を「たった今／○分前／○時間前／○日前」で書く（一覧の更新時刻など）。</summary>
internal static class RelativeAgeText
{
    public static string Of(TimeSpan age)
        => age.TotalMinutes < 1 ? "たった今"
            : age.TotalHours < 1 ? $"{(int)age.TotalMinutes} 分前"
            : age.TotalDays < 1 ? $"{(int)age.TotalHours} 時間前"
            : $"{(int)age.TotalDays} 日前";
}
