using System;
using System.Linq;
using System.Text.RegularExpressions;

namespace sk0ya.Loomo.Services.ClaudeCode;

/// <summary>
/// 返事の末尾が質問に見えるか（純粋・§38.12）。Claude Code は文章で聞いて終わったターンも、ただ終わったターンも同じ「終わった」と
/// 申告するので、文面の決まった形だけで推す。推測なので画面では「かも」を付ける。
/// </summary>
public static partial class ClaudeReplyQuestion
{
    /// <summary>「？」の無い日本語の問いの結び。「〜してください」は締めの挨拶（何かあればお知らせください）と区別できないので入れない。</summary>
    private static readonly string[] Endings = ["ますか", "ですか", "ませんか", "でしょうか"];

    /// <summary>質問に見える最後の行。見えなければ null。質問のあとに選択肢の箇条書きが続く形は、箇条書きを飛ばして見る。</summary>
    public static string? Find(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;
        var lines = FencedCode().Replace(text, "\n").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
        var last = lines.Count - 1;
        if (last < 0)
            return null;
        if (IsQuestion(lines[last]))
            return lines[last];
        while (last >= 0 && ListItem().IsMatch(lines[last]))
            last--;
        return last >= 0 && last < lines.Count - 1 && IsQuestion(lines[last]) ? lines[last] : null;
    }

    private static bool IsQuestion(string line)
    {
        if (line[0] is '#' or '|' or '>')
            return false;   // 見出し（「なぜ遅いか？」）・表・引用は、人への問いではない
        var end = line.TrimEnd('*', '_', '`', ' ', '"', '”', ')', '）', '」');
        if (end.EndsWith('?') || end.EndsWith('？'))
            return true;
        end = end.TrimEnd('。', '.', ':', '：');
        return Endings.Any(e => end.EndsWith(e, StringComparison.Ordinal));
    }

    [GeneratedRegex(@"^[ \t]*```.*?(^[ \t]*```[ \t]*\r?$|\z)", RegexOptions.Multiline | RegexOptions.Singleline)]
    private static partial Regex FencedCode();

    [GeneratedRegex(@"^([-*+•]|\d+[.)]|[A-Za-z][.)]|[（(]?[0-9A-Za-z][)）])\s*\S")]
    private static partial Regex ListItem();
}
