using System.IO;
using Editor.Core.Syntax;

namespace sk0ya.Loomo.App.Services;

/// <summary>エディタの見えている行から TODO のタグを探して強調範囲を返す。何を TODO とするかは
/// <see cref="TodoTagSyntax"/>。</summary>
public static class EditorTodoHighlighter
{
    // 1 行だけ極端に長いファイル（圧縮済みの JS など）で UI スレッドを止めない。
    private const int MaxLineLength = 2000;
    private static readonly IReadOnlyDictionary<int, IReadOnlyList<LineHighlightSpan>> None =
        new Dictionary<int, IReadOnlyList<LineHighlightSpan>>();

    /// <summary>コメントの中だけを見る拡張子。</summary>
    private static readonly HashSet<string> CodeExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".cs", ".js", ".jsx", ".ts", ".tsx", ".py", ".c", ".cpp", ".h", ".hpp", ".rs", ".go", ".css", ".scss", ".less",
        ".html", ".htm", ".xml", ".xaml", ".ps1", ".psm1", ".sh", ".bash", ".sql", ".yaml", ".yml", ".toml", ".lua", ".rb",
    };

    /// <summary>本文の行頭を見る拡張子。</summary>
    private static readonly HashSet<string> DocumentExtensions = new(StringComparer.OrdinalIgnoreCase) { ".md" };

    public static IReadOnlyDictionary<int, IReadOnlyList<LineHighlightSpan>> Highlight(
        string? filePath, string[] lines, LineTokens[] tokens, int firstLine, int lastLine)
    {
        if (string.IsNullOrEmpty(filePath) || lines.Length == 0) return None;
        var extension = Path.GetExtension(filePath);
        if (CodeExtensions.Contains(extension)) return InCode(lines, tokens, firstLine, lastLine);
        return DocumentExtensions.Contains(extension) ? InDocument(lines, firstLine, lastLine) : None;
    }

    private static IReadOnlyDictionary<int, IReadOnlyList<LineHighlightSpan>> InCode(
        string[] lines, LineTokens[] tokens, int firstLine, int lastLine)
    {
        if (tokens.Length == 0) return None;
        Dictionary<int, IReadOnlyList<LineHighlightSpan>>? result = null;
        // 字句はファイル全体か見えている範囲のどちらかで、どちらも行番号の順に連続している。
        var offset = tokens[0].Line;
        for (var line = firstLine; line <= lastLine && line < lines.Length; line++)
        {
            var index = line - offset;
            if (index < 0 || index >= tokens.Length || tokens[index].Line != line) continue;
            var text = lines[line];
            if (!Candidate(text)) continue;
            try
            {
                var spans = TodoTagSyntax.FindInCode(text, tokens[index].Tokens)
                    .Select(hit => new LineHighlightSpan(hit.Index, hit.Length)).ToList();
                if (spans.Count > 0) (result ??= [])[line] = spans;
            }
            catch (RegexMatchTimeoutException) { }
        }
        return result ?? None;
    }

    private static IReadOnlyDictionary<int, IReadOnlyList<LineHighlightSpan>> InDocument(
        string[] lines, int firstLine, int lastLine)
    {
        Dictionary<int, IReadOnlyList<LineHighlightSpan>>? result = null;
        var inFence = false;
        // コードフェンスの中かは先頭から数えないと分からない。
        for (var line = 0; line <= lastLine && line < lines.Length; line++)
        {
            var text = lines[line];
            if (MayBeFence(text) && TodoTagSyntax.IsFence(text)) { inFence = !inFence; continue; }
            if (line < firstLine || inFence || !Candidate(text)) continue;
            try
            {
                if (TodoTagSyntax.Find(text) is { } match)
                    (result ??= [])[line] = [new LineHighlightSpan(match.Index, match.Length)];
            }
            catch (RegexMatchTimeoutException) { }
        }
        return result ?? None;
    }

    private static bool Candidate(string text) => text.Length is > 0 and <= MaxLineLength && text.Contains(':') | text.Contains('：');

    private static bool MayBeFence(string text)
    {
        var i = 0;
        while (i < 3 && i < text.Length && text[i] == ' ') i++;
        return i < text.Length && text[i] is '`' or '~';
    }
}
