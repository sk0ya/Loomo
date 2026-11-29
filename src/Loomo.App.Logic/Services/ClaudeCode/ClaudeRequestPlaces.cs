using sk0ya.Loomo.Core.Harness;

namespace sk0ya.Loomo.App.Services;

/// <summary>頼みごとの書き込みが、いまのファイルのどこにあるか（中身で探す）。</summary>
internal static class ClaudeRequestPlaces {
    /// <summary>書き込みが足した行のうち、いまのファイルで最初に見つかる行（1 始まり）。読めない・残っていなければ null。</summary>
    public static int? FirstLineOf(string path, IEnumerable<ClaudeWrite> writes) {
        string[] current;
        try { current = File.ReadAllLines(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
        return FirstLineOf(current, writes);
    }

    public static int? FirstLineOf(IReadOnlyList<string> current, IEnumerable<ClaudeWrite> writes) {
        var added = new HashSet<string>(
            writes.SelectMany(write => write.Lines).Where(line => line.Trim().Length >= 6), StringComparer.Ordinal);
        for (var i = 0; i < current.Count; i++) {
            if (added.Contains(current[i].TrimEnd()))
                return i + 1;
        }
        return null;
    }
}
