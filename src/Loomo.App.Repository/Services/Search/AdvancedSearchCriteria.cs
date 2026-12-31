using System.Globalization;
using sk0ya.Loomo.Core.Files;

namespace sk0ya.Loomo.App.Services;

/// <summary>詳細検索の入力欄に書かれたままの条件。読み取れるかは <see cref="ToOptions"/> が決める。</summary>
public sealed record AdvancedSearchCriteria(string FileName, string Content, string Extension, SearchFileKind Kind,
    string MinimumSize, string MaximumSize, string ModifiedFrom, string ModifiedTo)
{
    /// <summary>条件が 1 つでも入っているか。</summary>
    public bool HasAny => Kind != SearchFileKind.Any
        || new[] { FileName, Content, Extension, MinimumSize, MaximumSize, ModifiedFrom, ModifiedTo }
            .Any(text => !string.IsNullOrWhiteSpace(text));

    /// <summary>検索に渡す形にする。読み取れない条件があれば、その直し方を返す。</summary>
    public (AdvancedSearchOptions? Options, string Error) ToOptions(bool caseSensitive, bool useRegex)
    {
        if (!TryParseSize(MinimumSize, out var minimum) || minimum < 0)
            return (null, "最小サイズは 0 以上のバイト数（例: 10MB）で指定してください");
        if (!TryParseSize(MaximumSize, out var maximum) || maximum < 0)
            return (null, "最大サイズは 0 以上のバイト数（例: 10MB）で指定してください");
        if (minimum > maximum)
            return (null, "サイズ範囲の最小値が最大値を超えています");
        if (!TryParseDate(ModifiedFrom, endOfDay: false, out var from) || !TryParseDate(ModifiedTo, endOfDay: true, out var to))
            return (null, "更新日は yyyy-MM-dd などの形式で指定してください");
        if (from > to)
            return (null, "更新日の開始が終了より後になっています");
        return (new AdvancedSearchOptions(NullIfBlank(FileName), NullIfBlank(Content), caseSensitive, useRegex,
            NullIfBlank(Extension), Kind, minimum, maximum, from, to, 500), "");
    }

    private static bool TryParseSize(string value, out long? size)
    {
        size = null;
        if (string.IsNullOrWhiteSpace(value)) return true;
        var text = value.Trim().ToUpperInvariant();
        var (suffix, multiplier) = new[] { ("KB", 1024d), ("MB", 1024d * 1024), ("GB", 1024d * 1024 * 1024), ("B", 1d), ("", 1d) }
            .First(unit => text.EndsWith(unit.Item1, StringComparison.Ordinal));
        if (!double.TryParse(text[..^suffix.Length].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var amount)
            || !double.IsFinite(amount) || amount * multiplier > long.MaxValue) return false;
        size = (long)Math.Ceiling(amount * multiplier);
        return true;
    }

    private static bool TryParseDate(string value, bool endOfDay, out DateTime? date)
    {
        date = null;
        if (string.IsNullOrWhiteSpace(value)) return true;
        if (!DateTime.TryParse(value.Trim(), CultureInfo.CurrentCulture,
                DateTimeStyles.AllowWhiteSpaces, out var parsed)) return false;
        date = endOfDay && parsed.TimeOfDay == TimeSpan.Zero ? parsed.Date.AddDays(1).AddTicks(-1) : parsed;
        return true;
    }

    private static string? NullIfBlank(string text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
}
