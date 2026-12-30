using sk0ya.Loomo.App.ViewModels;

namespace sk0ya.Loomo.App.Services;

/// <summary>帯の検索欄で選べる場所の 1 つ。</summary>
/// <param name="Value">覚えておく値（<see cref="BoxSearchPlaces"/>）。</param>
/// <param name="Path">ワークスペースのプライマリ フォルダー（同じ名前を見分ける）。場所が 1 つに決まらないものは null。</param>
internal sealed record BoxSearchChoice(string Label, string? Value, string? Path, bool IsCurrent);

/// <summary>帯の検索欄の「探す場所」の決まり。値は、null＝選んでいるワークスペース（タブを替えれば変わる）・
/// <see cref="All"/>＝すべて・それ以外＝そのワークスペースのプライマリ フォルダー。</summary>
internal static class BoxSearchPlaces
{
    public const string All = "*";
    public const string ThisLabel = "このワークスペース";
    public const string AllLabel = "すべてのワークスペース";

    /// <param name="targets">探せるワークスペース（出す順）。</param>
    public static IReadOnlyList<BoxSearchChoice> Choices(string? value, IReadOnlyList<SearchTarget> targets)
    {
        var chosen = Find(value, targets);
        return
        [
            new(ThisLabel, null, null, chosen is null && value != All),
            new(AllLabel, All, null, value == All),
            .. targets.Select(t => new BoxSearchChoice(t.Label, t.RootPath, t.RootPath, t == chosen)),
        ];
    }

    /// <summary>欄に出す名前。覚えていたワークスペースが一覧から消えていたら、選んでいるワークスペースへ戻る。</summary>
    public static string Label(string? value, IReadOnlyList<SearchTarget> targets)
        => value == All ? AllLabel : Find(value, targets)?.Label ?? ThisLabel;

    /// <summary>部屋へ渡す場所。選んでいるワークスペースだけなら null（いつもの検索になり、置換もできる）。</summary>
    public static SearchPlace? Resolve(string? value, string? activeRoot, IReadOnlyList<SearchTarget> targets)
        => value == All ? new SearchPlace(AllLabel, targets)
            : Find(value, targets) is { } one && !Same(one.RootPath, activeRoot) ? new SearchPlace(one.Label, [one])
            : null;

    private static SearchTarget? Find(string? value, IReadOnlyList<SearchTarget> targets)
        => value is null or All ? null : targets.FirstOrDefault(t => Same(t.RootPath, value));

    private static bool Same(string a, string? b)
        => b is not null && string.Equals(a.TrimEnd('\\', '/'), b.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);
}
