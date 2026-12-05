using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace sk0ya.Loomo.Services.ClaudeCode;

/// <summary>
/// Claude Code のセッションの記録から読んだ「この会話でしたこと」（§15.4）：作ったコミット（古い順・短いハッシュのまま・作った場所）、
/// 書いたファイル（古い順）、最後の頼みごとのターンでファイルを変えたか、最後に居たフォルダー。
/// <para>コミットは Bash・PowerShell の結果に git が書く <c>[main abc1234] 件名</c> から拾う——記録に残っているので、
/// セッションを再開しても同じ答えになる（再開した時点の HEAD を起点にすると、それより前の分が抜ける）。<c>-q</c> で静かに
/// コミットすると結果にその行が無いので、動かした間（記録の時刻）を覚えておき、その間の reflog から拾う。</para>
/// <para>作業フォルダーとは別のリポジトリ（ハーネスのリポジトリで動かし、成果物は別のリポジトリ・ワークツリーへ）にも書くので、
/// 場所はコミットごと・ファイルごとに持つ（§15.4.1）。</para>
/// </summary>
public sealed record ClaudeSessionWork(IReadOnlyList<ClaudeCommitMade> Commits, bool LastTurnChanged, string? Cwd)
{
    public static readonly ClaudeSessionWork Empty = new([], false, null);

    /// <summary>書いたファイル（成功した Edit・Write・MultiEdit・NotebookEdit。古い順・重複なし・絶対パス）。</summary>
    public IReadOnlyList<string> WrittenFiles { get; init; } = [];
}

/// <summary>会話で作ったコミット。<paramref name="Directory"/> は git を動かした場所（<c>-C</c>・<c>cd … &amp;&amp;</c>・その時の cwd）。</summary>
public sealed record ClaudeCommitMade(string Hash, string? Directory)
{
    /// <summary>ハッシュが結果に出なかった（<c>git commit -q</c> など）ときの、コマンドを出してから結果が返るまでの間。
    /// <see cref="Hash"/> は空で、作ったコミットはその間のリポジトリの reflog から拾う（<see cref="ClaudeWorkScopeResolver"/>）。</summary>
    public (DateTimeOffset From, DateTimeOffset To)? Window { get; init; }
}

/// <summary><see cref="ClaudeSessionWork"/> を記録（jsonl）から読む。頼みごとの見分けは
/// <c>ClaudeTranscriptParser</c> と同じ考え（文字の本文を持つ user・メタは除く）で、ツールの結果の本文も読む。</summary>
public static class ClaudeSessionWorkReader
{
    /// <summary>ファイルを書き換える道具（<see cref="ClaudeProvenanceIndex"/> と同じ集合）。</summary>
    internal static readonly HashSet<string> WritingTools = new(StringComparer.Ordinal)
    {
        "Edit", "MultiEdit", "Write", "NotebookEdit",
    };

    /// <summary><c>git commit</c>（と cherry-pick 等）が書く 1 行目：<c>[main abc1234] 件名</c>・<c>[main (root-commit) abc1234] …</c>・
    /// <c>[detached HEAD abc1234] …</c>。</summary>
    private static readonly Regex CommitLine = new(
        @"^\[[^\]\r\n]+? (?<hash>[0-9a-f]{7,40})\] ", RegexOptions.Multiline | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    /// <summary>コミットを作る git のコマンド（commit・cherry-pick・merge・revert・rebase・am）。結果の 1 行目を読むのはこれだけ
    /// ——<c>echo '[main abc1234] …'</c> のような文字を出すだけのコマンドを拾わないように。</summary>
    internal static readonly Regex CommittingGit = new(
        @"\bgit\b[^|;&\r\n]*?\b(commit|cherry-pick|merge|revert|rebase|am)\b", RegexOptions.CultureInvariant | RegexOptions.Compiled);

    /// <summary><c>git -C &lt;dir&gt;</c> の場所。</summary>
    private static readonly Regex GitDashC = new(
        @"\bgit\s+-C\s+(?:""(?<d>[^""]+)""|'(?<d>[^']+)'|(?<d>[^\s;&|]+))", RegexOptions.CultureInvariant | RegexOptions.Compiled);

    /// <summary>コマンドの頭の <c>cd &lt;dir&gt; &amp;&amp;</c>（<c>;</c>・pushd・Set-Location も）。</summary>
    private static readonly Regex LeadingCd = new(
        @"^\s*(?:cd|pushd|Set-Location)\s+(?:""(?<d>[^""]+)""|'(?<d>[^']+)'|(?<d>[^\s;&|]+))\s*(?:&&|;)",
        RegexOptions.CultureInvariant | RegexOptions.Compiled | RegexOptions.IgnoreCase);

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

    /// <summary>コマンドを動かす道具。PowerShell の道具でも git を叩く。</summary>
    internal static readonly HashSet<string> ShellTools = new(StringComparer.Ordinal) { "Bash", "PowerShell" };

    private sealed record ToolUse(string Name, bool IsGit, string? Directory, string? FilePath, DateTimeOffset? At);

    public static ClaudeSessionWork Parse(IEnumerable<string> lines)
    {
        var commits = new List<ClaudeCommitMade>();
        var written = new List<string>();
        var tools = new Dictionary<string, ToolUse>(StringComparer.Ordinal);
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
                            item.TryGetProperty("input", out var input);
                            var command = ShellTools.Contains(name) ? Text(input, "command") : null;
                            var isGit = command is not null && CommittingGit.IsMatch(command);
                            var file = WritingTools.Contains(name) ? Text(input, "file_path") ?? Text(input, "notebook_path") : null;
                            tools[id] = new ToolUse(name, isGit, isGit ? GitDirectory(command!, cwd) : null, Absolute(file, cwd),
                                isGit ? Timestamp(root) : null);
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
                            {
                                changed = true;
                                if (tool.FilePath is { } path && !written.Contains(path, StringComparer.OrdinalIgnoreCase))
                                    written.Add(path);
                            }
                            if (!tool.IsGit)
                                continue;
                            var found = false;
                            foreach (Match match in CommitLine.Matches(ResultText(item)))
                            {
                                var hash = match.Groups["hash"].Value;
                                if (!commits.Any(c => c.Hash == hash))
                                    commits.Add(new ClaudeCommitMade(hash, tool.Directory));
                                changed = found = true;
                            }
                            // -q で静かにコミットすると結果にハッシュが出ない。動かした間を覚え、reflog から拾う。
                            if (!found && !failed && tool.At is { } from && Timestamp(root) is { } to)
                            {
                                commits.Add(new ClaudeCommitMade("", tool.Directory) { Window = (from, to) });
                                changed = true;
                            }
                        }
                        break;
                }
            }
        }
        return new ClaudeSessionWork(commits, changed, cwd) { WrittenFiles = written };
    }

    /// <summary>git を動かした場所：<c>-C</c> → 頭の <c>cd</c> → その時の cwd。相対なら cwd から。</summary>
    private static string? GitDirectory(string command, string? cwd)
    {
        var match = GitDashC.Match(command);
        if (!match.Success)
            match = LeadingCd.Match(command);
        return match.Success ? Absolute(match.Groups["d"].Value, cwd) : cwd;
    }

    /// <summary>記録のパスを Windows の絶対パスへ（Git Bash の <c>/c/x</c> も）。読めなければ null。</summary>
    internal static string? Absolute(string? path, string? cwd)
    {
        if (string.IsNullOrWhiteSpace(path))
            return null;
        var value = path.Trim();
        if (value.Length >= 3 && value[0] == '/' && char.IsLetter(value[1]) && value[2] == '/')
            value = $"{char.ToUpperInvariant(value[1])}:{value[2..]}";
        try
        {
            if (!Path.IsPathRooted(value))
            {
                if (cwd is null) return null;
                value = Path.Combine(cwd, value);
            }
            return Path.GetFullPath(value);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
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

    /// <summary>記録の行の時刻（<c>timestamp</c>）。</summary>
    private static DateTimeOffset? Timestamp(JsonElement root)
        => Text(root, "timestamp") is { } text
           && DateTimeOffset.TryParse(text, System.Globalization.CultureInfo.InvariantCulture,
               System.Globalization.DateTimeStyles.AssumeUniversal, out var at) ? at : null;

    internal static string? Text(JsonElement element, string name)
        => element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value)
           && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}

/// <summary>
/// 会話の記録に足された行を順に読み、Claude が<b>ファイルを変えた</b>（書く道具が成功した・コミットを作る git が成功した）行を見分ける
/// （ターンの途中の札・§15.4）。道具の呼び出し（assistant の tool_use）を覚え、その結果（user の tool_result）が来た行で答える。
/// 見分けは <see cref="ClaudeSessionWorkReader"/> と同じ。中身（どこを変えたか）は札を作るときに記録全体から読み直す。
/// </summary>
public sealed class ClaudeWorkLineScanner
{
    private readonly HashSet<string> _pending = new(StringComparer.Ordinal);

    /// <summary>1 行読む。この行で、変更する道具の呼び出しが成功で終わったなら true。</summary>
    public bool Feed(string line)
    {
        if (line.Length == 0 || line[0] != '{')
            return false;
        JsonDocument document;
        try { document = JsonDocument.Parse(line); }
        catch (JsonException) { return false; }
        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("message", out var message) || message.ValueKind != JsonValueKind.Object
                || !message.TryGetProperty("content", out var content) || content.ValueKind != JsonValueKind.Array)
                return false;
            var changed = false;
            switch (ClaudeSessionWorkReader.Text(root, "type"))
            {
                case "assistant":
                    foreach (var item in content.EnumerateArray())
                    {
                        if (ClaudeSessionWorkReader.Text(item, "type") != "tool_use"
                            || ClaudeSessionWorkReader.Text(item, "id") is not { } id
                            || ClaudeSessionWorkReader.Text(item, "name") is not { } name)
                            continue;
                        item.TryGetProperty("input", out var input);
                        if (ClaudeSessionWorkReader.WritingTools.Contains(name)
                            || (ClaudeSessionWorkReader.ShellTools.Contains(name)
                                && ClaudeSessionWorkReader.Text(input, "command") is { } command
                                && ClaudeSessionWorkReader.CommittingGit.IsMatch(command)))
                            _pending.Add(id);
                    }
                    break;
                case "user":
                    foreach (var item in content.EnumerateArray())
                    {
                        if (ClaudeSessionWorkReader.Text(item, "type") != "tool_result"
                            || ClaudeSessionWorkReader.Text(item, "tool_use_id") is not { } id
                            || !_pending.Remove(id))
                            continue;
                        var failed = item.TryGetProperty("is_error", out var error) && error.ValueKind == JsonValueKind.True;
                        changed |= !failed;
                    }
                    break;
            }
            return changed;
        }
    }
}
