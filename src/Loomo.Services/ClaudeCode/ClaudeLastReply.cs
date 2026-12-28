using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using sk0ya.Loomo.Core.Safety;

namespace sk0ya.Loomo.Services.ClaudeCode;

/// <summary>Claude の最後の返事の書き出し（<see cref="Line"/>：1 行に畳んだもの）と、ツールチップ用の少し長い抜き書き（<see cref="Excerpt"/>）。
/// <see cref="Question"/> は人が答えないと先へ進まない返事のときの、その問い（要らない・まだ読んでいないなら null・<see cref="ClaudeReplyJudge"/>）。</summary>
public sealed record ClaudeReplyPreview(string Line, string Excerpt, string? Question = null);

/// <summary>
/// 見ていない間に終わった Claude のターンの、最後の返事の書き出しを読む（純粋・テスト対象）。
/// <para>Claude Code 2.1.353 がデスクトップ通知にセッション名と返事の書き出しを出すようにしたのと同じ考え：終わったのか・質問しているのか・
/// 詰まったのかを、タブを開かずに周辺視野で分かるように（§24.1・§24.54）。秘密は伏せる（§24.66）。</para>
/// </summary>
public static class ClaudeLastReply
{
    /// <summary>1 行に出す長さ（それより長ければ … で切る）。</summary>
    public const int LineChars = 80;
    /// <summary>ツールチップに出す長さ。</summary>
    public const int ExcerptChars = 400;
    /// <summary>記録の末尾から読む量。記録は数 MB になるので全部は読まない（最後の返事はほぼ必ずこの中にある）。</summary>
    public const int TailBytes = 256 * 1024;

    /// <summary>Stop フックの入力に本文が載っていればそれを、無ければ記録の末尾から読む。読めなければ null。</summary>
    public static ClaudeReplyPreview? Read(string? lastAssistantMessage, string? transcriptPath)
        => FromText(ReadText(lastAssistantMessage, transcriptPath));

    /// <summary>最後の返事の全文（畳む前・秘密もそのまま）。読めなければ null。</summary>
    public static string? ReadText(string? lastAssistantMessage, string? transcriptPath)
    {
        if (!string.IsNullOrWhiteSpace(lastAssistantMessage))
            return lastAssistantMessage;
        if (string.IsNullOrEmpty(transcriptPath) || !File.Exists(transcriptPath))
            return null;
        try
        {
            return TextFromTranscript(ReadTailLines(transcriptPath));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>記録の行（JSONL）から、最後の assistant の文章を探す。ツール呼び出しだけの assistant の行は飛ばす。</summary>
    public static ClaudeReplyPreview? FromTranscript(IEnumerable<string> lines) => FromText(TextFromTranscript(lines));

    private static string? TextFromTranscript(IEnumerable<string> lines)
    {
        string? last = null;
        foreach (var line in lines)
        {
            if (line.Length == 0 || line[0] != '{' || !line.Contains("\"assistant\"", StringComparison.Ordinal))
                continue;
            try
            {
                using var doc = JsonDocument.Parse(line);
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object
                    || !root.TryGetProperty("type", out var type) || type.ValueKind != JsonValueKind.String || type.GetString() != "assistant"
                    || IsSidechain(root)
                    || !root.TryGetProperty("message", out var message) || message.ValueKind != JsonValueKind.Object
                    || !message.TryGetProperty("content", out var content))
                    continue;
                if (TextOf(content) is { Length: > 0 } text)
                    last = text;
            }
            catch (JsonException)
            {
                // 書きかけの最後の行・途中から読み始めた最初の行
            }
        }
        return last;
    }

    /// <summary>文章を 1 行と抜き書きに畳む。空なら null。</summary>
    public static ClaudeReplyPreview? FromText(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;
        var redacted = SecretRedactor.Redact(text);
        var lines = redacted.Split('\n').Select(l => StripMarkdown(l.Trim())).Where(l => l.Length > 0).ToList();
        if (lines.Count == 0)
            return null;
        var line = Cut(lines[0], LineChars);
        var excerpt = Cut(string.Join("\n", lines), ExcerptChars);
        return new ClaudeReplyPreview(line, excerpt);
    }

    private static bool IsSidechain(JsonElement root)
        => root.TryGetProperty("isSidechain", out var side) && side.ValueKind == JsonValueKind.True;

    private static string? TextOf(JsonElement content)
    {
        if (content.ValueKind == JsonValueKind.String)
            return content.GetString();
        if (content.ValueKind != JsonValueKind.Array)
            return null;
        var builder = new StringBuilder();
        foreach (var item in content.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.Object
                && item.TryGetProperty("type", out var type) && type.GetString() == "text"
                && item.TryGetProperty("text", out var text) && text.ValueKind == JsonValueKind.String)
            {
                if (builder.Length > 0)
                    builder.Append('\n');
                builder.Append(text.GetString());
            }
        }
        return builder.Length > 0 ? builder.ToString() : null;
    }

    /// <summary>行頭の Markdown の記号（見出し・箇条・引用）を剥がす。1 行に畳んだときに「## 」から始まらないように。</summary>
    private static string StripMarkdown(string line)
    {
        var trimmed = line.TrimStart('#', '>', ' ');
        if (trimmed.StartsWith("- ", StringComparison.Ordinal) || trimmed.StartsWith("* ", StringComparison.Ordinal))
            trimmed = trimmed[2..];
        return trimmed.Replace("**", "", StringComparison.Ordinal).Replace("`", "", StringComparison.Ordinal).Trim();
    }

    private static string Cut(string text, int max)
        => text.Length <= max ? text : text[..(max - 1)].TrimEnd() + "…";

    private static IEnumerable<string> ReadTailLines(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (stream.Length > TailBytes)
            stream.Seek(-TailBytes, SeekOrigin.End);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        var lines = new List<string>();
        while (reader.ReadLine() is { } line)
            lines.Add(line);
        return lines;
    }
}
