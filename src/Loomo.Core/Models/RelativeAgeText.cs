namespace sk0ya.Loomo.Core.Models;

/// <summary>経過時間を「たった今／○分前／○時間前／…」で書く。1 日より前の書き方は出す場所ごとに違うので、
/// 1 日以内（<see cref="WithinDay"/>）だけを共通に持つ。</summary>
public static class RelativeAgeText
{
    /// <summary>1 日以内なら「たった今／○分前／○時間前」。1 日以上前なら null。</summary>
    public static string? WithinDay(TimeSpan age, string space = "")
        => age.TotalMinutes < 1 ? "たった今"
            : age.TotalHours < 1 ? $"{(int)age.TotalMinutes}{space}分前"
            : age.TotalDays < 1 ? $"{(int)age.TotalHours}{space}時間前"
            : null;

    /// <summary>何日前でも日数で書く（一覧の更新時刻など。数字のあとに空白を入れる）。</summary>
    public static string Of(TimeSpan age) => WithinDay(age, " ") ?? $"{(int)age.TotalDays} 日前";

    /// <summary>1 か月より前は月・年に丸める（コミット・ブランチ・操作ログ）。</summary>
    public static string Coarse(TimeSpan age)
        => WithinDay(age)
            ?? (age.TotalDays < 30 ? $"{(int)age.TotalDays}日前"
                : age.TotalDays < 365 ? $"{(int)(age.TotalDays / 30)}か月前"
                : $"{(int)(age.TotalDays / 365)}年前");
}
