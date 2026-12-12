using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;

namespace sk0ya.Loomo.Services.Formatting;

/// <summary>対象ファイルへ適用する .editorconfig を祖先から順に読み込む（保存時の空白規則に使う・§36）。
/// 言語を問わない。</summary>
public sealed class EditorConfigService
{
    /// <summary><paramref name="filePath"/> に効くプロパティ（鍵は小文字）。外側の .editorconfig から内側へ順に重ねる。</summary>
    public IReadOnlyDictionary<string, string> Resolve(string filePath)
    {
        var fullPath = Path.GetFullPath(filePath);
        var configs = FindConfigFiles(Path.GetDirectoryName(fullPath)!);
        var properties = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var config in configs)
        {
            try
            {
                ApplyConfig(config, fullPath, properties);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        return new ReadOnlyDictionary<string, string>(properties);
    }

    internal static IReadOnlyList<string> FindConfigFiles(string directory)
    {
        var result = new List<string>();
        var current = new DirectoryInfo(Path.GetFullPath(directory));
        while (current is not null)
        {
            var path = Path.Combine(current.FullName, ".editorconfig");
            if (File.Exists(path))
            {
                result.Add(path);
                // root=true stops the search toward ancestors, not the processing of
                // nearer configurations. Reverse below so values still apply from
                // the outermost file to the innermost file.
                if (HasRootMarker(path)) break;
            }
            current = current.Parent;
        }
        result.Reverse();
        return result;
    }

    private static bool HasRootMarker(string path)
    {
        try
        {
            foreach (var rawLine in File.ReadLines(path))
            {
                var line = rawLine.Trim();
                if (line.Length == 0 || line.StartsWith('#') || line.StartsWith(';')) continue;
                // root はプリアンブル（最初のセクションより前）にしか意味がない。セクション内に
                // 書かれた root=true で祖先の探索を打ち切ると、外側の .editorconfig を丸ごと落とす。
                if (line[0] == '[' && line[^1] == ']') break;
                var parsed = ParseProperty(line);
                if (parsed is not { } pair || !pair.Key.Equals("root", StringComparison.OrdinalIgnoreCase)) continue;
                return pair.Value.Equals("true", StringComparison.OrdinalIgnoreCase);
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return false;
    }

    private static void ApplyConfig(string path, string filePath, Dictionary<string, string> properties)
    {
        var configDirectory = Path.GetDirectoryName(path)!;
        string? section = null;
        foreach (var rawLine in File.ReadLines(path))
        {
            var line = rawLine.Trim();
            if (line.Length == 0 || line.StartsWith('#') || line.StartsWith(';')) continue;
            if (line[0] == '[' && line[^1] == ']')
            {
                section = line[1..^1].Trim();
                continue;
            }

            var pair = ParseProperty(line);
            if (pair is null || pair.Value.Key.Equals("root", StringComparison.OrdinalIgnoreCase)) continue;
            // プリアンブル（section is null）のプロパティは root 以外 EditorConfig の仕様上無視する。
            // 拾ってしまうと、先頭に紛れた indent_size が全ファイルへ漏れる。
            if (section is not null && Matches(section, configDirectory, filePath))
                properties[pair.Value.Key.ToLowerInvariant()] = pair.Value.Value;
        }
    }

    private static (string Key, string Value)? ParseProperty(string line)
    {
        var separator = line.IndexOfAny(['=', ':']);
        if (separator <= 0) return null;
        var key = line[..separator].Trim();
        var value = line[(separator + 1)..].Trim();
        return key.Length == 0 ? null : (key, value);
    }

    private static bool Matches(string pattern, string configDirectory, string filePath)
    {
        var relative = Path.GetRelativePath(configDirectory, filePath).Replace('\\', '/');
        if (relative.StartsWith("../", StringComparison.Ordinal)) return false;
        pattern = pattern.Trim().Replace('\\', '/');
        if (pattern.StartsWith('/')) pattern = pattern[1..];
        // EditorConfigのスラッシュを含まないパターン（代表例: [*.cs]）は、
        // config直下だけでなく配下の全階層のファイル名へ適用する。
        var candidate = pattern.Contains('/') ? relative : Path.GetFileName(relative);
        return GlobRegex(pattern).IsMatch(candidate);
    }

    private static System.Text.RegularExpressions.Regex GlobRegex(string pattern)
        => new("^" + TranslateGlob(pattern) + "$",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    private static string TranslateGlob(string pattern)
    {
        var builder = new System.Text.StringBuilder();
        for (var i = 0; i < pattern.Length; i++)
        {
            var c = pattern[i];
            if (c == '*' && i + 1 < pattern.Length && pattern[i + 1] == '*')
            {
                i++;
                if (i + 1 < pattern.Length && pattern[i + 1] == '/')
                {
                    i++;
                    builder.Append("(?:.*/)?");
                }
                else builder.Append(".*");
            }
            else if (c == '*') builder.Append("[^/]*");
            else if (c == '?') builder.Append("[^/]");
            else if (c == '{')
            {
                var end = FindClosingBrace(pattern, i);
                if (end > i)
                {
                    // {} の中身はリテラルではなくパターン。エスケープしてしまうと
                    // [{*.cs,*.vb}]（EditorConfig で正当な書き方）が「ファイル名に * を含むもの」に
                    // なって永遠に一致せず、そのセクションの設定が黙って無視される。
                    var alternatives = SplitAlternatives(pattern[(i + 1)..end]).Select(TranslateGlob);
                    builder.Append("(?:").Append(string.Join('|', alternatives)).Append(')');
                    i = end;
                }
                else builder.Append("\\{");
            }
            else builder.Append(System.Text.RegularExpressions.Regex.Escape(c.ToString()));
        }
        return builder.ToString();
    }

    /// <summary>入れ子の <c>{}</c> を数えながら対応する閉じ括弧を探す。無ければ -1。</summary>
    private static int FindClosingBrace(string pattern, int open)
    {
        var depth = 0;
        for (var i = open; i < pattern.Length; i++)
        {
            if (pattern[i] == '{') depth++;
            else if (pattern[i] == '}' && --depth == 0) return i;
        }
        return -1;
    }

    /// <summary>最上位のカンマだけで区切る（<c>{a,{b,c}}</c> の内側は分割しない）。</summary>
    private static IReadOnlyList<string> SplitAlternatives(string body)
    {
        var result = new List<string>();
        var depth = 0;
        var start = 0;
        for (var i = 0; i < body.Length; i++)
        {
            if (body[i] == '{') depth++;
            else if (body[i] == '}') depth--;
            else if (body[i] == ',' && depth == 0)
            {
                result.Add(body[start..i]);
                start = i + 1;
            }
        }
        result.Add(body[start..]);
        return result;
    }
}
