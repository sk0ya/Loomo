namespace sk0ya.Loomo.App.Services;

/// <summary>
/// クリップボードの履歴（Rider の Paste from History）。Windows のクリップボードに入った文字を新しい順に持つ。
/// 同じ中身は 1 つにまとめて先頭へ、最大 <see cref="Capacity"/> 件。<b>メモリの中だけ</b>——パスワードなどを
/// ディスクへ書き残さないよう、保存しない（Loomo を閉じると消える）。
/// </summary>
public sealed class ClipboardHistory
{
    /// <summary>持つ件数の上限。</summary>
    public const int Capacity = 50;

    /// <summary>これより長い文字は溜めない（巨大な文字を何十件も抱えない）。</summary>
    public const int MaxLength = 1_000_000;

    private readonly List<string> _items = [];

    /// <summary>新しい順。</summary>
    public IReadOnlyList<string> Items => _items;

    /// <summary>クリップボードに入った文字を足す。空白だけ・長すぎるものは足さない。足したら true。</summary>
    public bool Add(string? text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length > MaxLength)
            return false;
        _items.Remove(text);
        _items.Insert(0, text);
        if (_items.Count > Capacity)
            _items.RemoveRange(Capacity, _items.Count - Capacity);
        return true;
    }

    /// <summary>一覧に出す 1 行：最初の空でない行（前後の空白を除き、長ければ切る）と、複数行なら行数。</summary>
    public static string Summary(string text, int maxLength = 80)
    {
        var lines = text.Replace("\r\n", "\n").Split('\n');
        var first = lines.FirstOrDefault(l => l.Trim().Length > 0)?.Trim() ?? "";
        if (first.Length > maxLength)
            first = first[..maxLength] + "…";
        int count = text.EndsWith('\n') ? lines.Length - 1 : lines.Length;
        return count > 1 ? $"{first}（{count} 行）" : first;
    }

    /// <summary>右の欄に出す全文（長ければ頭だけ）。</summary>
    public static string Preview(string text, int maxLines = 40)
    {
        var lines = text.Replace("\r\n", "\n").TrimEnd('\n').Split('\n');
        if (lines.Length <= maxLines)
            return string.Join("\n", lines);
        return string.Join("\n", lines.Take(maxLines)) + $"\n…（ほか {lines.Length - maxLines} 行）";
    }
}
