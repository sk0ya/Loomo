using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace sk0ya.Loomo.Services;

public enum HarnessSpeaker { Human, Claude, Tool }

/// <summary>会話の一言。<see cref="IsTarget"/> は根拠に挙がった行。</summary>
public sealed record HarnessExcerptLine(int Line, HarnessSpeaker Speaker, string Text, bool IsTarget);

/// <summary>記録の 1 行の前後のやり取りを、人が読める形で抜き出す（§37.5）。記録は JSONL で、そのまま開いても読めない。</summary>
public static class HarnessTranscriptExcerpt
{
    private const int Around = 3;
    private const int MaxChars = 600;
    private const int TargetMaxChars = 2000;

    /// <summary><paramref name="line"/>（1始まり）と、その前後の発言を <see cref="Around"/> 個ずつ。ツールの行は根拠そのもののときだけ出す。</summary>
    public static IReadOnlyList<HarnessExcerptLine> Read(IEnumerable<string> lines, int line)
    {
        var before = new Queue<HarnessExcerptLine>();
        var result = new List<HarnessExcerptLine>();
        var number = 0;
        var after = 0;
        foreach (var raw in lines)
        {
            number++;
            if (number > line && after >= Around)
                break;
            var target = number == line;
            // ツールの出力だけの行が大半なので、発言のありそうな行だけを解析する。
            if (!target && !raw.Contains("\"text\"", StringComparison.Ordinal) && !raw.Contains("\"user\"", StringComparison.Ordinal)
                && !raw.Contains("queued_command", StringComparison.Ordinal))
                continue;
            if (Parse(raw, number, target) is not { } entry)
                continue;
            if (number < line)
            {
                before.Enqueue(entry);
                if (before.Count > Around)
                    before.Dequeue();
            }
            else
            {
                result.Add(entry);
                if (!target)
                    after++;
            }
        }
        return [.. before, .. result];
    }

    private static HarnessExcerptLine? Parse(string raw, int number, bool target)
    {
        try
        {
            using var doc = JsonDocument.Parse(raw);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object || (!target && (True(root, "isMeta") || True(root, "isSidechain"))))
                return null;
            var type = Str(root, "type");
            if (type == "attachment" && root.TryGetProperty("attachment", out var attachment) && attachment.ValueKind == JsonValueKind.Object)
                return Str(attachment, "type") == "queued_command" && attachment.TryGetProperty("prompt", out var prompt)
                    ? Human(Texts(prompt)) : null;
            if (type is not ("user" or "assistant") || !root.TryGetProperty("message", out var message)
                || message.ValueKind != JsonValueKind.Object || !message.TryGetProperty("content", out var content))
                return null;
            var text = Texts(content);
            if (type == "user" && text.Length > 0)
                return Human(text);
            if (text.Length > 0)
                return new HarnessExcerptLine(number, HarnessSpeaker.Claude, Cut(text, target), target);
            return target && Tool(content) is { Length: > 0 } tool
                ? new HarnessExcerptLine(number, HarnessSpeaker.Tool, Cut(tool, target), target) : null;
        }
        catch (JsonException)
        {
            return null;
        }

        // コマンドの記録や終了の知らせなど、Claude Code が差し込む行は人の発言ではない。
        HarnessExcerptLine? Human(string text) => text.Length == 0 || (!target && text.StartsWith('<'))
            ? null : new HarnessExcerptLine(number, HarnessSpeaker.Human, Cut(text, target), target);
    }

    private static string Texts(JsonElement content) => content.ValueKind switch
    {
        JsonValueKind.String => content.GetString()!.Trim(),
        JsonValueKind.Array => string.Join("\n", content.EnumerateArray()
            .Where(b => b.ValueKind == JsonValueKind.Object && Str(b, "type") == "text").Select(b => Str(b, "text")?.Trim())
            .Where(t => !string.IsNullOrEmpty(t))),
        _ => "",
    };

    private static string Tool(JsonElement content)
    {
        if (content.ValueKind != JsonValueKind.Array)
            return "";
        foreach (var block in content.EnumerateArray().Where(b => b.ValueKind == JsonValueKind.Object))
        {
            if (Str(block, "type") == "tool_result" && block.TryGetProperty("content", out var result))
                return Texts(result);
            if (Str(block, "type") == "tool_use" && block.TryGetProperty("input", out var input))
                return $"{Str(block, "name")}: {(input.ValueKind == JsonValueKind.Object ? Str(input, "command") ?? Str(input, "file_path") : null) ?? input.GetRawText()}";
        }
        return "";
    }

    private static string Cut(string text, bool target)
    {
        var max = target ? TargetMaxChars : MaxChars;
        return text.Length <= max ? text : text[..(char.IsHighSurrogate(text[max - 1]) ? max - 1 : max)] + "…";
    }

    private static string? Str(JsonElement e, string name)
        => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static bool True(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;
}
