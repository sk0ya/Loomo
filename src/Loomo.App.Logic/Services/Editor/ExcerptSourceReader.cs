using System.IO;

namespace sk0ya.Loomo.App.Services;

/// <summary>
/// 抜粋（§35.3）の本文の読み元。開いているタブがあればその本文（未保存の変更も含む）、無ければディスク。
/// 開いているタブの本文から作るのは、すぐに結び付けて差分を運ぶため——ディスクから作ると未保存の変更の分だけ行がずれた
/// 抜粋に編集を入れてしまう。読めないファイルは null。1 回の組み立ての間だけ読んだものを覚える。
/// </summary>
internal sealed class ExcerptSourceReader(IDiffWorkingDocuments documents)
{
    private readonly Dictionary<string, IReadOnlyList<string>?> _cache = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyList<string>? TryRead(string path)
    {
        if (_cache.TryGetValue(path, out var lines)) return lines;
        return _cache[path] = documents.Find(path)?.Text.Split('\n') ?? ReadFromDisk(path);
    }

    public IReadOnlyList<string> Read(string path) => TryRead(path) ?? [""];

    /// <summary>ディスク上のファイルの全行（改行は "\n" に揃える）。読めなければ null（ロック中・消えた等）。</summary>
    public static IReadOnlyList<string>? ReadFromDisk(string path)
    {
        try
        {
            return File.Exists(path)
                ? File.ReadAllText(path).Replace("\r\n", "\n").Replace('\r', '\n').Split('\n')
                : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
