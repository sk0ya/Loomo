using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace sk0ya.Loomo.Services;

/// <summary>競合のどちらの側か。</summary>
public enum GitConflictSide
{
    Ours,
    Theirs,
}

/// <summary>競合の片側の行を書いたコミット 1 つ（<see cref="Lines"/> はその側の行のうち、このコミットが書いた行の数）。</summary>
public sealed record GitConflictLineAuthor(string Hash, string Subject, int Lines);

/// <summary>競合の片側の行の出どころ（§24.125）。<see cref="Authors"/> は書いた行の多い順。</summary>
public sealed record GitConflictSideOrigin(string Revision, int TotalLines, IReadOnlyList<GitConflictLineAuthor> Authors)
{
    /// <summary>いちばん多く書いたコミットを開いたときの一言。</summary>
    public string Describe(string side)
    {
        var top = Authors[0];
        var share = top.Lines == TotalLines ? $"{side} の {TotalLines} 行" : $"{side} の {TotalLines} 行のうち {top.Lines} 行";
        var others = Authors.Count > 1 ? $"（ほかに {Authors.Count - 1} コミット）" : "";
        var subject = top.Subject.Length > 0 ? $"「{top.Subject}」" : "";
        return $"{share}を書いたコミット {top.Hash[..7]}{subject}を Git ペインで開きました{others}";
    }
}

/// <summary>
/// 競合の片側（Ours／Theirs）の行を、どのコミットが書いたか（lazygit v0.69.0 の「blame the "ours" or "theirs" hunks of a merge conflict」）。
/// <para>その側の版（Ours＝<c>HEAD</c>、Theirs＝<c>MERGE_HEAD</c>／<c>REBASE_HEAD</c>／<c>CHERRY_PICK_HEAD</c>／<c>REVERT_HEAD^</c>）のファイルで、
/// 競合の塊の行を<b>中身で</b>探してから blame する。マーカーの外の行は自動で取り込まれた相手側の行を含むので、作業ツリーの行番号は
/// その側の版の行番号と一致しない。</para>
/// </summary>
public static class GitConflictSideOrigins
{
    /// <summary>その側の行を持つ版。分からない（stash の取り込み・<c>am</c>・squash マージの Theirs など）なら null。</summary>
    public static string? RevisionFor(GitStoppedOperation operation, GitConflictSide side)
    {
        if (side == GitConflictSide.Ours)
            return "HEAD";
        return operation switch
        {
            GitStoppedOperation.Merge => "MERGE_HEAD",
            GitStoppedOperation.Rebase => "REBASE_HEAD",
            GitStoppedOperation.CherryPick => "CHERRY_PICK_HEAD",
            // 打ち消しの相手側は「打ち消すコミットの親」の中身。
            GitStoppedOperation.Revert => "REVERT_HEAD^",
            _ => null,
        };
    }

    /// <summary>
    /// <paramref name="fileText"/> の中で <paramref name="sideLines"/> が続けて現れる所（1 始まりの行・行数）。空白の端と改行コードの違いは無視する。
    /// 何か所にもあれば、<paramref name="nearLine"/> にいちばん近い所。見つからなければ null。
    /// </summary>
    public static (int Start, int Count)? Locate(string fileText, IReadOnlyList<string> sideLines, int nearLine = 1)
    {
        var wanted = sideLines.Select(Normalize).ToList();
        // 前後の空行は、ファイルの中の空行に当たりやすいので探す鍵から外す（中の行で場所を決める）。
        var lead = wanted.TakeWhile(l => l.Length == 0).Count();
        var core = wanted.Skip(lead).ToList();
        while (core.Count > 0 && core[^1].Length == 0)
            core.RemoveAt(core.Count - 1);
        if (core.Count == 0)
            return null;

        var lines = fileText.Replace("\r\n", "\n").Split('\n').Select(Normalize).ToList();
        (int Start, int Count)? best = null;
        for (var i = 0; i + core.Count <= lines.Count; i++)
        {
            var match = true;
            for (var j = 0; j < core.Count; j++)
            {
                if (!string.Equals(lines[i + j], core[j], StringComparison.Ordinal))
                {
                    match = false;
                    break;
                }
            }
            if (!match)
                continue;
            var start = i + 1;
            if (best is not { } b || Math.Abs(start - nearLine) < Math.Abs(b.Start - nearLine))
                best = (start, core.Count);
        }
        return best;
    }

    /// <summary><c>git blame --porcelain</c> の出力を、コミットごとの行数（多い順）に数える。件名は <c>summary</c> の行から取る。</summary>
    public static IReadOnlyList<GitConflictLineAuthor> CountByCommit(string porcelain)
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        var subjects = new Dictionary<string, string>(StringComparer.Ordinal);
        var order = new List<string>();
        string? current = null;
        foreach (var raw in porcelain.Replace("\r", "").Split('\n'))
        {
            if (raw.StartsWith('\t'))
            {
                current = null;   // 行の本文。次はまた見出し
                continue;
            }
            if (current is null)
            {
                var head = raw.Split(' ');
                if (head.Length >= 3 && head[0].Length is 40 or 64 && head[0].All(Uri.IsHexDigit))
                {
                    current = head[0];
                    if (!counts.ContainsKey(current))
                    {
                        counts[current] = 0;
                        order.Add(current);
                    }
                    counts[current]++;
                }
                continue;
            }
            if (raw.StartsWith("summary ", StringComparison.Ordinal))
                subjects[current] = raw["summary ".Length..];
        }
        return order
            .Select((hash, index) => (Author: new GitConflictLineAuthor(hash, subjects.GetValueOrDefault(hash, ""), counts[hash]), index))
            .OrderByDescending(x => x.Author.Lines).ThenBy(x => x.index)
            .Select(x => x.Author)
            .ToList();
    }

    private static string Normalize(string line) => line.TrimEnd('\r').Trim();
}

/// <summary>競合の片側の出どころを git に訊く（<see cref="GitService.GetConflictSideOriginAsync"/> の本体）。</summary>
internal sealed class GitConflictSideOriginService
{
    private readonly GitCommandRunner _runner;

    public GitConflictSideOriginService(GitCommandRunner runner) => _runner = runner;

    public async Task<(GitConflictSideOrigin? Origin, string? Error)> GetAsync(
        string relativePath, GitConflictSide side, IReadOnlyList<string> sideLines, int nearLine)
    {
        var gitDir = await _runner.GetGitDirectoryAsync().ConfigureAwait(false);
        var operation = gitDir is null ? GitStoppedOperation.None : GitStoppedOperations.Detect(gitDir);
        if (GitConflictSideOrigins.RevisionFor(operation, side) is not { } revision)
            return (null, "この取り込み方では、相手側の元のコミットが分かりません");

        var path = relativePath.Replace('\\', '/');
        var show = await _runner.RunAsync("--no-optional-locks", "show", $"{revision}:{path}").ConfigureAwait(false);
        if (!show.Success)
            return (null, $"{revision} にこのファイルがありません");
        if (GitConflictSideOrigins.Locate(show.Output, sideLines, nearLine) is not { } range)
            return (null, sideLines.All(l => l.Trim().Length == 0)
                ? "この側には行がありません"
                : $"{revision} のファイルの中に、この側の行が見つかりません");

        var blame = await _runner.RunAsync("--no-optional-locks", "blame", "--porcelain",
            "-L", $"{range.Start},{range.Start + range.Count - 1}", revision, "--", path).ConfigureAwait(false);
        if (!blame.Success)
            return (null, "git blame が答えませんでした");
        var authors = GitConflictSideOrigins.CountByCommit(blame.Output);
        return authors.Count == 0
            ? (null, "git blame が答えませんでした")
            : (new GitConflictSideOrigin(revision, range.Count, authors), null);
    }
}
