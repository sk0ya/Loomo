using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using sk0ya.Loomo.Core.Files;

namespace sk0ya.Loomo.Services.ClaudeCode;

/// <summary>
/// Claude Code のセッションの記録から読んだ「この会話でしたこと」（§15.4）：作ったコミット（古い順・短いハッシュのまま・作った場所）、
/// 書いたファイル（古い順）、最後の頼みごとのターンでファイルを変えたか、最後に居たフォルダー。
/// <para>コミットは Bash・PowerShell の結果に git が書く <c>[main abc1234] 件名</c> から拾う（コミットするスクリプトのように
/// コマンドに git が見えなくても、結果にその行があれば候補にして、場所のリポジトリにそのハッシュがあるかで確かめる）——記録に残っているので、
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

    /// <summary>動かしたコマンド（Bash・PowerShell。古い順）。<c>sed -i</c>・<c>cat &gt;</c>・スクリプトで書き換えたファイルは
    /// 書く道具の記録に残らないので、動かした間と名前の出たパスから後で当てる（<see cref="ClaudeWorkScopeResolver"/>）。</summary>
    public IReadOnlyList<ClaudeShellRun> ShellRuns { get; init; } = [];
}

/// <summary>会話で動かしたコマンド 1 つ：動かした場所（頭の <c>cd</c>・その時の cwd）、出してから結果が返るまでの間、
/// コマンドに名前の出たパス（場所から解いた絶対パス。在るかどうかは見ていない）。</summary>
public sealed record ClaudeShellRun(string? Directory, DateTimeOffset From, DateTimeOffset To, IReadOnlyList<string> Paths)
{
    /// <summary>履歴を動かす git（pull・rebase・merge・checkout・switch・reset・stash）を含む。その間に更新されたファイルは
    /// 取り込んだ先の中身なので、「動かした間に更新された」を会話が書いた証にしない。</summary>
    public bool MovesHistory { get; init; }
}

/// <summary>会話で作ったコミット。<paramref name="Directory"/> は git を動かした場所（<c>-C</c>・<c>cd … &amp;&amp;</c>・その時の cwd）。</summary>
public sealed record ClaudeCommitMade(string Hash, string? Directory)
{
    /// <summary>ハッシュが結果に出なかった（<c>git commit -q</c> など）ときの、コマンドを出してから結果が返るまでの間。
    /// <see cref="Hash"/> は空で、作ったコミットはその間のリポジトリの reflog から拾う（<see cref="ClaudeWorkScopeResolver"/>）。</summary>
    public (DateTimeOffset From, DateTimeOffset To)? Window { get; init; }

    /// <summary>git の見えないコマンド（コミットするスクリプトなど）の結果に出たハッシュのとき、探しに行く場所：コマンドに名前の出たパス
    /// （<c>-Repo</c> の値など）。null ならコマンドが git のコミットそのもの。結果の文字だけでは本物か分からない（<c>echo</c> かもしれない）ので、
    /// <see cref="Directory"/> のリポジトリ、無ければここに挙げたパスのリポジトリにそのハッシュがあるときだけコミットとして数える
    /// （<see cref="ClaudeWorkScopeResolver"/>）。</summary>
    public IReadOnlyList<string>? SearchPaths { get; init; }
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

    /// <summary>履歴を動かして作業ツリーを書き換える git（<see cref="ClaudeShellRun.MovesHistory"/>）。</summary>
    internal static readonly Regex HistoryMovingGit = new(
        @"\bgit\b[^|;&\r\n]*?\b(pull|rebase|merge|checkout|switch|reset|stash)\b", RegexOptions.CultureInvariant | RegexOptions.Compiled);

    /// <summary>コミットを作る git があるか。rebase だけ（<c>git rebase main</c>・<c>git pull --rebase</c>）は作らない：
    /// 取り込んだ先へ移って前からあるコミットを作り直すだけで、会話のコミットの作り直しは解くときに元のハッシュから追う
    /// （<see cref="ClaudeWorkScopeResolver.FollowRewrittenAsync"/>）。結果に出る <c>[detached HEAD abc1234]</c> も作り直したもの。</summary>
    internal static bool MakesCommits(string command)
        => CommittingGit.Matches(command).Any(match => match.Groups[1].Value != "rebase");

    /// <summary><c>git -C &lt;dir&gt;</c> の場所。</summary>
    private static readonly Regex GitDashC = new(
        @"\bgit\s+-C\s+(?:""(?<d>[^""]+)""|'(?<d>[^']+)'|(?<d>[^\s;&|]+))", RegexOptions.CultureInvariant | RegexOptions.Compiled);

    /// <summary>コマンドの頭の <c>cd &lt;dir&gt; &amp;&amp;</c>（<c>;</c>・改行・pushd・Set-Location も）。</summary>
    private static readonly Regex LeadingCd = new(
        @"^\s*(?:cd|pushd|Set-Location)\s+(?:""(?<d>[^""]+)""|'(?<d>[^']+)'|(?<d>[^\s;&|]+))[ \t]*(?:&&|;|\r?\n)",
        RegexOptions.CultureInvariant | RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <summary>記録を読む。サブエージェントの記録（<c>&lt;session&gt;/subagents/*.jsonl</c>）も読んで足す——サブエージェントが
    /// 書いたファイル・作ったコミット・動かしたコマンドは本体の記録に残らない（ワークツリーで動かしたサブエージェントの作業も）。
    /// 読めなければ <see cref="ClaudeSessionWork.Empty"/>。UI スレッドから呼ばないこと（数 MB になり得る）。</summary>
    public static ClaudeSessionWork Read(string transcriptPath)
    {
        var main = ReadOne(transcriptPath);
        if (main is null)
            return ClaudeSessionWork.Empty;
        foreach (var subagent in SubagentTranscripts(transcriptPath))
        {
            if (ReadOne(subagent) is { } sub)
                main = Merge(main, sub);
        }
        return main;
    }

    private static ClaudeSessionWork? ReadOne(string transcriptPath)
    {
        try
        {
            using var stream = new FileStream(transcriptPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new Utf8LineReader(stream);
            return Parse(ReadLines(reader));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>その会話のサブエージェントの記録（古い順）。無ければ空。</summary>
    internal static IReadOnlyList<string> SubagentTranscripts(string transcriptPath)
    {
        try
        {
            var folder = Path.Combine(Path.GetDirectoryName(transcriptPath) ?? "", Path.GetFileNameWithoutExtension(transcriptPath), "subagents");
            return Directory.Exists(folder)
                ? Directory.EnumerateFiles(folder, "*.jsonl").OrderBy(File.GetLastWriteTimeUtc).ToList()
                : [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return [];
        }
    }

    /// <summary>本体の記録にサブエージェントの分を足す。居た場所（cwd）と最後のターンかどうかは本体のもの。</summary>
    internal static ClaudeSessionWork Merge(ClaudeSessionWork main, ClaudeSessionWork sub)
        => main with
        {
            Commits = [.. main.Commits, .. sub.Commits.Where(c => c.Hash.Length == 0 || !main.Commits.Any(m => m.Hash == c.Hash))],
            WrittenFiles = [.. main.WrittenFiles, .. sub.WrittenFiles.Where(f => !main.WrittenFiles.Contains(f, StringComparer.OrdinalIgnoreCase))],
            ShellRuns = [.. main.ShellRuns, .. sub.ShellRuns],
        };

    private static IEnumerable<ReadOnlyMemory<byte>> ReadLines(Utf8LineReader reader)
    {
        while (reader.TryRead(out var line, includeUnterminated: true))
            yield return line;
    }

    /// <summary>コマンドを動かす道具。PowerShell の道具でも git を叩く。</summary>
    internal static readonly HashSet<string> ShellTools = new(StringComparer.Ordinal) { "Bash", "PowerShell" };

    /// <param name="Rewrites">rebase だけの git：コミットを作らず作り直すだけ（結果の行も reflog も会話のコミットに数えない）。</param>
    private sealed record ToolUse(string Name, bool IsGit, bool Rewrites, string? Directory, string? FilePath, DateTimeOffset? At, string? Command);

    public static ClaudeSessionWork Parse(IEnumerable<string> lines)
        => Parse(lines.Select(line => (ReadOnlyMemory<byte>)Encoding.UTF8.GetBytes(line)));

    /// <summary>UTF-8 の行から読む。各行は次の行を取り出すまで読めればよい。</summary>
    private static ClaudeSessionWork Parse(IEnumerable<ReadOnlyMemory<byte>> lines)
    {
        var commits = new List<ClaudeCommitMade>();
        var written = new List<string>();
        var runs = new List<ClaudeShellRun>();
        var tools = new Dictionary<string, ToolUse>(StringComparer.Ordinal);
        var changed = false;
        string? cwd = null;
        foreach (var line in lines)
        {
            if (line.IsEmpty || line.Span[0] != (byte)'{')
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
                            var isGit = command is not null && MakesCommits(command);
                            var rewrites = command is not null && !isGit && CommittingGit.IsMatch(command);
                            var file = WritingTools.Contains(name) ? Text(input, "file_path") ?? Text(input, "notebook_path") : null;
                            tools[id] = new ToolUse(name, isGit, rewrites, command is not null ? CommandDirectory(command, cwd) : null, Absolute(file, cwd),
                                command is not null ? Timestamp(root) : null, command);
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
                            // 失敗したコマンドも途中までは書いているかもしれないので、成否を問わず覚える。
                            if (tool.Command is { } shell && tool.At is { } ranFrom && Timestamp(root) is { } ranTo)
                                runs.Add(new ClaudeShellRun(tool.Directory, ranFrom, ranTo, CommandPaths(shell, tool.Directory))
                                {
                                    MovesHistory = HistoryMovingGit.IsMatch(shell),
                                });
                            if (tool.Rewrites)
                                continue;   // リベース：取り込んだもの・作り直したものは会話のコミットではない
                            if (!tool.IsGit)
                            {
                                // git の見えないコマンド（コミットするスクリプト）も、結果にコミットの行があれば候補にする。本物かは場所で確かめる。
                                if (tool.Command is { } script)
                                {
                                    foreach (Match match in CommitLine.Matches(ResultText(item)))
                                    {
                                        var hash = match.Groups["hash"].Value;
                                        if (!commits.Any(c => c.Hash == hash))
                                            commits.Add(new ClaudeCommitMade(hash, tool.Directory) { SearchPaths = CommandPaths(script, tool.Directory) });
                                    }
                                }
                                continue;
                            }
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
        return new ClaudeSessionWork(commits, changed, cwd) { WrittenFiles = written, ShellRuns = runs };
    }

    /// <summary>コマンドを動かした場所：<c>git -C</c> → 頭の <c>cd</c> → その時の cwd。相対なら cwd から。</summary>
    private static string? CommandDirectory(string command, string? cwd)
    {
        var match = GitDashC.Match(command);
        if (!match.Success)
            match = LeadingCd.Match(command);
        return match.Success ? Absolute(match.Groups["d"].Value, cwd) : cwd;
    }

    /// <summary>コマンドの字句（引用符の中身・空白や演算子で区切った語）。</summary>
    private static readonly Regex CommandToken = new(
        @"'(?<t>[^'\r\n]*)'|""(?<t>[^""\r\n]*)""|(?<t>[^\s;&|<>()'""`]+)", RegexOptions.CultureInvariant | RegexOptions.Compiled);

    /// <summary>1 つのコマンドから拾うパスの上限（長いスクリプトで膨らませない）。</summary>
    private const int MaxPathsPerCommand = 200;

    /// <summary>
    /// コマンドに名前の出たパス（<paramref name="directory"/> から解いた絶対パス・重複なし）。書いたかどうかはここでは決めない
    /// ——読んだだけのファイルも入る。当てるときに、動かした間に更新されたか・git の上で増えた／消えたかで確かめる。
    /// <c>f=a.cs</c>・<c>--output=a.cs</c> は <c>=</c> の右、<c>$</c>・ワイルドカード・URL を含む語は拾わない。
    /// </summary>
    internal static IReadOnlyList<string> CommandPaths(string command, string? directory)
    {
        var paths = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match match in CommandToken.Matches(command))
        {
            var token = match.Groups["t"].Value.Trim();
            if (token.IndexOf('=') is var eq and >= 0)
                token = token[(eq + 1)..];
            if (token.StartsWith('-') || token.Length < 2 || token.Length > 260
                || token.IndexOfAny(['$', '*', '?', '{', '}', '%', '\t']) >= 0 || token.Contains("://", StringComparison.Ordinal)
                || (token.IndexOfAny(['/', '\\']) < 0 && !token.Contains('.')))
                continue;
            if (token.StartsWith("~/", StringComparison.Ordinal))
                token = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), token[2..]);
            if (Absolute(token, directory) is { } path && !path.StartsWith(@"\\", StringComparison.Ordinal) && seen.Add(path))
            {
                paths.Add(path);
                if (paths.Count >= MaxPathsPerCommand)
                    break;
            }
        }
        return paths;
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
/// 会話の記録に足された行を順に読み、Claude が<b>ファイルを変えたかもしれない</b>（書く道具・コマンドが終わった）行を見分ける
/// （ターンの途中の札・§15.4）。道具の呼び出し（assistant の tool_use）を覚え、その結果（user の tool_result）が来た行で答える。
/// 見分けは <see cref="ClaudeSessionWorkReader"/> と同じ。中身（どこを変えたか）は札を作るときに記録全体から読み直す。
/// </summary>
public sealed class ClaudeWorkLineScanner
{
    /// <summary>結果を待っている呼び出し（id → コマンドか）。</summary>
    private readonly Dictionary<string, bool> _pending = new(StringComparer.Ordinal);

    /// <summary>1 行読む。この行で、書く道具かコマンドの呼び出しが終わったなら true。</summary>
    public bool Feed(string line) => Feed(Encoding.UTF8.GetBytes(line));

    /// <summary>1 行を UTF-8 のまま読む。</summary>
    public bool Feed(ReadOnlyMemory<byte> line)
    {
        if (line.IsEmpty || line.Span[0] != (byte)'{')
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
                        // コマンドは何を書いたか字面では分からない（sed -i・cat >・スクリプト）ので、どれも終わったら読み直す。
                        if (ClaudeSessionWorkReader.ShellTools.Contains(name))
                            _pending[id] = true;
                        else if (ClaudeSessionWorkReader.WritingTools.Contains(name))
                            _pending[id] = false;
                    }
                    break;
                case "user":
                    foreach (var item in content.EnumerateArray())
                    {
                        if (ClaudeSessionWorkReader.Text(item, "type") != "tool_result"
                            || ClaudeSessionWorkReader.Text(item, "tool_use_id") is not { } id
                            || !_pending.Remove(id, out var isShell))
                            continue;
                        // 失敗したコマンドも途中までは書いているかもしれない。失敗した書く道具は何も書いていない。
                        var failed = item.TryGetProperty("is_error", out var error) && error.ValueKind == JsonValueKind.True;
                        changed |= isShell || !failed;
                    }
                    break;
            }
            return changed;
        }
    }
}
