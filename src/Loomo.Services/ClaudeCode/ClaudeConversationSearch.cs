using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using sk0ya.Loomo.Core.Abstractions;
using sk0ya.Loomo.Core.Harness;

namespace sk0ya.Loomo.Services.ClaudeCode;

/// <summary>会話の中の一致 1 つ（§38.11）。</summary>
/// <param name="PromptLine">一致したターンの頼みごとの行（ターミナルサポートで開く位置・1 始まり）。</param>
/// <param name="FromHuman">人の頼みごとの中か（偽なら Claude の返事）。</param>
/// <param name="Snippet">一致の前後を切り出した 1 行。</param>
public sealed record ClaudeConversationHit(
    string SessionId, string Path, DateTime LastWriteUtc, string Title, int PromptLine, bool FromHuman, string Snippet);

/// <summary>ワークスペースの Claude Code の会話を、頼みごとと返事の文章から探す（§38.11）。
/// 道具の呼び出しと出力は探さない——読んだファイルの中身で埋まる。</summary>
public static class ClaudeConversationSearch
{
    /// <summary>新しい会話から順に、当たったターンを返す（同じターンの当たりは 1 つにまとめる）。</summary>
    public static IReadOnlyList<ClaudeConversationHit> Search(
        IWorkspaceService workspace, string query, int max = 60, string? projectsRoot = null, CancellationToken cancel = default)
    {
        query = query.Trim();
        if (query.Length == 0) return [];
        var root = projectsRoot ?? ClaudeTranscriptLocator.DefaultProjectsRoot();
        var files = ClaudeTranscriptLocator.FindProjectDirectories(root, workspace)
            .SelectMany(dir => ClaudeTranscriptLocator.ListSessions(dir, DateTime.MinValue))
            .OrderByDescending(file => file.LastWriteUtc);
        // 記録は合わせて 1GB 近くになる。並びは保ったまま数本ずつ並行で読む（1 本ずつだと 4〜7 秒かかった）。
        return files.AsParallel().AsOrdered().WithDegreeOfParallelism(4).WithCancellation(cancel)
            .SelectMany(file =>
            {
                try { return SearchFile(file, query); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return []; }
            })
            .Take(max)
            .ToList();
    }
    private static IEnumerable<ClaudeConversationHit> SearchFile(ClaudeTranscriptFile file, string query)
    {
        var found = new List<(int Line, bool Human, string Snippet)>();
        var number = 0;
        foreach (var line in ClaudeTranscriptLocator.ReadUtf8Lines(file.Path))
        {
            number++;
            if (Match(line, query) is { } match)
                found.Add((number, match.Human, match.Snippet));
        }
        if (found.Count == 0) return [];

        // ターンの区切り（頼みごとの行）は、ターミナルサポートと同じ読み手に決めさせる。
        var run = ClaudeTranscriptParser.Parse(file.SessionId, file.Path, ClaudeTranscriptLocator.ReadUtf8Lines(file.Path));
        var marks = run.PromptMarks.Select(mark => mark.LineNumber).ToList();
        return found
            .Select(hit => (hit, Prompt: marks.LastOrDefault(mark => mark <= hit.Line)))
            .Where(pair => pair.Prompt > 0)
            .GroupBy(pair => pair.Prompt)
            .Select(turn => turn.First())
            .Reverse()
            .Select(pair => new ClaudeConversationHit(
                file.SessionId, file.Path, file.LastWriteUtc, run.Title, pair.Prompt, pair.hit.Human, pair.hit.Snippet))
            .ToList();
    }

    /// <summary>記録の 1 行に、人の頼みごとか Claude の返事の文章としての一致があるか。</summary>
    internal static (bool Human, string Snippet)? Match(ReadOnlyMemory<byte> line, string query)
    {
        // 全行を JSON として開くと重いので、生の行で落とす（JSON で書き方の変わる文字を含む言葉だけは開く）。
        if (query.IndexOfAny(['"', '\\', '\t']) < 0 && !Contains(line.Span, query))
            return null;
        try
        {
            using var doc = JsonDocument.Parse(line);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("type", out var type) || type.GetString() is not ("user" or "assistant")
                || root.TryGetProperty("isMeta", out var meta) && meta.ValueKind == JsonValueKind.True
                || !root.TryGetProperty("message", out var message) || !message.TryGetProperty("content", out var content))
                return null;
            foreach (var text in Texts(content))
                if (text.IndexOf(query, StringComparison.OrdinalIgnoreCase) is var at and >= 0)
                    return (type.GetString() == "user", Snippet(text, at, query.Length));
        }
        catch (JsonException) { }
        return null;
    }

    /// <summary>大文字小文字を分けずに含むか。比べ方は文字列と同じにしたいので、使い回す文字の配列へ戻して見る。</summary>
    private static bool Contains(ReadOnlySpan<byte> line, string query)
    {
        var chars = ArrayPool<char>.Shared.Rent(line.Length);   // UTF-16 の字数は UTF-8 のバイト数を超えない
        try
        {
            var length = Encoding.UTF8.GetChars(line, chars);
            return chars.AsSpan(0, length).Contains(query, StringComparison.OrdinalIgnoreCase);
        }
        finally { ArrayPool<char>.Shared.Return(chars); }
    }

    private static IEnumerable<string> Texts(JsonElement content)
    {
        if (content.ValueKind == JsonValueKind.String)
            yield return content.GetString()!;
        else if (content.ValueKind == JsonValueKind.Array)
            foreach (var block in content.EnumerateArray())
                if (block.ValueKind == JsonValueKind.Object && block.TryGetProperty("type", out var type) && type.GetString() == "text"
                    && block.TryGetProperty("text", out var text) && text.ValueKind == JsonValueKind.String)
                    yield return text.GetString()!;
    }

    private static string Snippet(string text, int at, int length)
    {
        const int before = 24, after = 90;
        var start = Math.Max(0, at - before);
        var end = Math.Min(text.Length, at + length + after);
        var middle = string.Join(' ', text[start..end].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return (start > 0 ? "…" : "") + middle + (end < text.Length ? "…" : "");
    }
}
