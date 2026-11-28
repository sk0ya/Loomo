using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace sk0ya.Loomo.Services.ClaudeCode;

/// <summary>
/// Claude Code のセッションの記録から読んだ「この会話でしたこと」（§15.4）：作ったコミット（古い順・短いハッシュのまま）、
/// 最後の頼みごとのターンでファイルを変えたか、最後に居たフォルダー。
/// <para>コミットは Bash の結果に git が書く <c>[main abc1234] 件名</c> から拾う——記録に残っているので、
/// セッションを再開しても同じ答えになる（再開した時点の HEAD を起点にすると、それより前の分が抜ける）。</para>
/// </summary>
public sealed record ClaudeSessionWork(IReadOnlyList<string> Commits, bool LastTurnChanged, string? Cwd)
{
    public static readonly ClaudeSessionWork Empty = new([], false, null);
}

/// <summary><see cref="ClaudeSessionWork"/> を記録（jsonl）から読む。頼みごとの見分けは
/// <c>ClaudeTranscriptParser</c> と同じ考え（文字の本文を持つ user・メタは除く）で、ツールの結果の本文も読む。</summary>
public static class ClaudeSessionWorkReader
{
    /// <summary>ファイルを書き換える道具（<see cref="ClaudeProvenanceIndex"/> と同じ集合）。</summary>
    private static readonly HashSet<string> WritingTools = new(StringComparer.Ordinal)
    {
        "Edit", "MultiEdit", "Write", "NotebookEdit",
    };

    /// <summary><c>git commit</c>（と cherry-pick 等）が書く 1 行目：<c>[main abc1234] 件名</c>・<c>[main (root-commit) abc1234] …</c>・
    /// <c>[detached HEAD abc1234] …</c>。</summary>
    private static readonly Regex CommitLine = new(
        @"^\[[^\]\r\n]+? (?<hash>[0-9a-f]{7,40})\] ", RegexOptions.Multiline | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    /// <summary>コミットを作る git のコマンド（commit・cherry-pick・merge・revert・rebase・am）。結果の 1 行目を読むのはこれだけ
    /// ——<c>echo '[main abc1234] …'</c> のような文字を出すだけのコマンドを拾わないように。</summary>
    private static readonly Regex CommittingGit = new(
        @"\bgit\b[^|;&\r\n]*?\b(commit|cherry-pick|merge|revert|rebase|am)\b", RegexOptions.CultureInvariant | RegexOptions.Compiled);

    /// <summary>記録を読む。読めなければ <see cref="ClaudeSessionWork.Empty"/>。UI スレッドから呼ばないこと（数 MB になり得る）。</summary>
    public static ClaudeSessionWork Read(string transcriptPath)
    {
        try
        {
            using var stream = new FileStream(transcriptPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            return Parse(ReadLines(reader));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return ClaudeSessionWork.Empty;
        }
    }

    private static IEnumerable<string> ReadLines(StreamReader reader)
    {
        while (reader.ReadLine() is { } line)
            yield return line;
    }

    public static ClaudeSessionWork Parse(IEnumerable<string> lines)
    {
        var commits = new List<string>();
        var tools = new Dictionary<string, (string Name, bool IsGit)>(StringComparer.Ordinal);
        var changed = false;
        string? cwd = null;
        foreach (var line in lines)
        {
            if (line.Length == 0 || line[0] != '{')
                continue;
            JsonDocument document;
            try { document = JsonDocument.Parse(line); }
            catch (JsonException) { continue; }
            using (document)
            {
                var root = document.RootElement;
                if (root.ValueKind != JsonValueKind.Object)
                    continue;
                if (root.TryGetProperty("cwd", out var cwdValue) && cwdValue.ValueKind == JsonValueKind.String
                    && cwdValue.GetString() is { Length: > 0 } where)
                    cwd = where;   // EnterWorktree などで会話の途中に移ることがある——最後に居た場所を取る
                if (!root.TryGetProperty("message", out var message) || message.ValueKind != JsonValueKind.Object
                    || !message.TryGetProperty("content", out var content))
                    continue;
                switch (Text(root, "type"))
                {
                    case "assistant" when content.ValueKind == JsonValueKind.Array:
                        foreach (var item in content.EnumerateArray())
                        {
                            if (Text(item, "type") != "tool_use" || Text(item, "id") is not { } id || Text(item, "name") is not { } name)
                                continue;
                            var isGit = name == "Bash" && item.TryGetProperty("input", out var input)
                                && Text(input, "command") is { } command && CommittingGit.IsMatch(command);
                            tools[id] = (name, isGit);
                        }
                        break;
                    case "user":
                        if (IsPrompt(root, content))
                        {
                            changed = false;   // 新しい頼みごと：ここからが最後のターン
                            break;
                        }
                        if (content.ValueKind != JsonValueKind.Array)
                            break;
                        foreach (var item in content.EnumerateArray())
                        {
                            if (Text(item, "type") != "tool_result" || Text(item, "tool_use_id") is not { } id
                                || !tools.TryGetValue(id, out var tool))
                                continue;
                            var failed = item.TryGetProperty("is_error", out var error) && error.ValueKind == JsonValueKind.True;
                            if (WritingTools.Contains(tool.Name) && !failed)
                                changed = true;
                            if (!tool.IsGit)
                                continue;
                            foreach (Match match in CommitLine.Matches(ResultText(item)))
                            {
                                var hash = match.Groups["hash"].Value;
                                if (!commits.Contains(hash, StringComparer.Ordinal))
                                    commits.Add(hash);
                                changed = true;
                            }
                        }
                        break;
                }
            }
        }
        return new ClaudeSessionWork(commits, changed, cwd);
    }

    /// <summary>人の頼みごとか（文字の本文を持つ user で、メタ・ツールの結果ではない）。</summary>
    private static bool IsPrompt(JsonElement root, JsonElement content)
    {
        if (root.TryGetProperty("isMeta", out var meta) && meta.ValueKind == JsonValueKind.True)
            return false;
        if (content.ValueKind == JsonValueKind.String)
            return true;
        if (content.ValueKind != JsonValueKind.Array)
            return false;
        var hasText = false;
        foreach (var item in content.EnumerateArray())
        {
            var type = Text(item, "type");
            if (type == "tool_result")
                return false;
            hasText |= type == "text";
        }
        return hasText;
    }

    private static string ResultText(JsonElement item)
    {
        if (!item.TryGetProperty("content", out var content))
            return "";
        if (content.ValueKind == JsonValueKind.String)
            return content.GetString() ?? "";
        if (content.ValueKind != JsonValueKind.Array)
            return "";
        var builder = new StringBuilder();
        foreach (var part in content.EnumerateArray())
        {
            if (Text(part, "text") is { } text)
                builder.AppendLine(text);
        }
        return builder.ToString();
    }

    private static string? Text(JsonElement element, string name)
        => element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value)
           && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
