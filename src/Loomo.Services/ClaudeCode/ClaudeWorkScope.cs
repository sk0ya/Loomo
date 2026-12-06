using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace sk0ya.Loomo.Services.ClaudeCode;

/// <summary>
/// Claude のセッションがしたことを Diff で見る範囲（§15.4）：<see cref="RepositoryRoot"/>（ワークツリーならその根）の
/// <see cref="StartCommit"/>（含まない）から、作業中の状態まで。起点は<b>この会話で Claude がそのリポジトリで最初に作ったコミットの親</b>
/// ——まだコミットしていなければ HEAD（＝作業中の変更だけ）。
/// </summary>
/// <param name="Label">札・Diff の見出しに添える場所の名前（ワークツリーならそのフォルダー名、でなければリポジトリ名）。</param>
/// <param name="CommitCount">範囲に入るコミットの数（起点 → HEAD。人や別の会話のコミットも含む）。</param>
public sealed record ClaudeWorkScope(string RepositoryRoot, string StartCommit, string Label, bool IsWorktree, int CommitCount)
{
    /// <summary>いまのブランチ（切り離した HEAD なら null）。</summary>
    public string? Branch { get; init; }

    /// <summary>この会話で Claude が作ったコミット（完全なハッシュ・HEAD から辿れるものだけ）。コミット一覧で印を付ける。</summary>
    public IReadOnlyList<string> SessionCommits { get; init; } = [];

    /// <summary>Diff で見せられない（フォルダーが無い・git として読めない・まだコミットが無い）。札では押せない行にする。</summary>
    public bool Missing { get; init; }

    /// <summary><see cref="Missing"/> のうち、リポジトリとしては読めるがまだ 1 つもコミットが無い（<c>git init</c> した直後）。</summary>
    public bool Unborn { get; init; }

    /// <summary>
    /// この会話のファイル（絶対パス）：この場所に Claude が書いたファイル（編集・書き込みの道具）と、この会話が作ったコミットに入っているファイル。
    /// 同じリポジトリでほかのタブの Claude・人の手・コマンドが変えたものと分けるための物差し（§15.4）。Bash で書き換えてまだコミットして
    /// いないファイルは記録からは分からないので入らない。
    /// </summary>
    public IReadOnlyList<string> SessionFiles { get; init; } = [];

    /// <summary>変わったファイルの一覧（リポジトリの根からの相対パス）のうち、この会話のファイルの数。名前を変えたものは元の名前でも当てる。</summary>
    public int CountSessionFiles(IEnumerable<(string Path, string? OrigPath)> changed)
    {
        if (SessionFiles.Count == 0)
            return 0;
        var mine = new HashSet<string>(SessionFiles.Select(ClaudeWorkScopeResolver.NormalizePath), StringComparer.OrdinalIgnoreCase);
        return changed.Count(file => mine.Contains(ClaudeWorkScopeResolver.NormalizePath(Path.Combine(RepositoryRoot, file.Path)))
            || (file.OrigPath is { Length: > 0 } orig && mine.Contains(ClaudeWorkScopeResolver.NormalizePath(Path.Combine(RepositoryRoot, orig)))));
    }
}

/// <summary>会話で触った場所の全部（§15.4.1）：リポジトリ（ワークツリーを含む・触った順）と、git の外に書いたファイル。</summary>
public sealed record ClaudeWorkPlaces(IReadOnlyList<ClaudeWorkScope> Repositories, IReadOnlyList<string> OutsideGitFiles)
{
    public static readonly ClaudeWorkPlaces None = new([], []);
}

public static class ClaudeWorkScopeResolver
{
    /// <summary>
    /// 会話で触ったリポジトリを全部拾い、それぞれの範囲を決める：書いたファイルが属するリポジトリ、コミットを作った場所のリポジトリ。
    /// どちらも無ければ作業フォルダー（cwd）のリポジトリ。リポジトリの外に書いたファイルは <see cref="ClaudeWorkPlaces.OutsideGitFiles"/>。
    /// </summary>
    public static async Task<ClaudeWorkPlaces> ResolveAllAsync(GitService git, ClaudeSessionWork work)
    {
        var roots = new List<(string Root, bool IsWorktree, bool Gone)>();
        var outside = new List<string>();
        void Add(string root, bool isWorktree, bool gone)
        {
            if (!roots.Any(r => SamePath(r.Root, root)))
                roots.Add((root, isWorktree, gone));
        }
        var located = new Dictionary<string, Located>(StringComparer.OrdinalIgnoreCase);
        async Task<Located> LocateAsync(string directory)
        {
            if (!located.TryGetValue(directory, out var found))
                located[directory] = found = await LocateCoreAsync(git, directory).ConfigureAwait(false);
            return found;
        }

        foreach (var file in work.WrittenFiles)
        {
            var where = await LocateAsync(Path.GetDirectoryName(file) ?? file).ConfigureAwait(false);
            if (where.Root is { } root)
                Add(root, where.IsWorktree, false);
            else if (where.Gone is null)
                outside.Add(file);
            // 無くなった場所（消したワークツリー・片づけた作業用フォルダー）に書いただけのものは、いま見せる変更が無い。
        }
        var commitRoots = new List<(ClaudeCommitMade Commit, string? Root)>();
        var reflogs = new Dictionary<string, IReadOnlyList<ReflogEntry>>(StringComparer.OrdinalIgnoreCase);
        foreach (var commit in work.Commits)
        {
            string? root = null;
            if ((commit.Directory ?? work.Cwd) is { } directory)
            {
                var where = await LocateAsync(directory).ConfigureAwait(false);
                if (where.Root is { } found)
                    Add(root = found, where.IsWorktree, false);
                else if (where.Gone is { } gone)
                    Add(root = gone, true, true);   // コミットした場所ごと消えた：そのコミットは見えなくなっている
            }
            if (commit.Window is { } window)
            {
                // ハッシュが結果に出なかった（-q）：その間に HEAD の reflog に載ったコミットがそれ。
                if (root is not null && !roots.Any(r => r.Gone && SamePath(r.Root, root)))
                {
                    if (!reflogs.TryGetValue(root, out var reflog))
                        reflogs[root] = reflog = await ReadReflogAsync(git.For(root)).ConfigureAwait(false);
                    foreach (var hash in CommitsIn(reflog, window))
                        commitRoots.Add((commit with { Hash = hash, Window = null }, root));
                }
                continue;
            }
            commitRoots.Add((commit, root));
        }
        if (roots.Count == 0 && work.Cwd is { } cwd && await LocateAsync(cwd).ConfigureAwait(false) is { Root: { } home } at)
            Add(home, at.IsWorktree, false);

        var scopes = new List<ClaudeWorkScope>();
        foreach (var (root, isWorktree, gone) in roots)
        {
            if (gone)
            {
                scopes.Add(new ClaudeWorkScope(root, "", Path.GetFileName(root.TrimEnd('\\', '/')), isWorktree, 0) { Missing = true });
                continue;
            }
            var commits = commitRoots.Where(c => c.Root is null || SamePath(c.Root, root)).Select(c => c.Commit.Hash).ToList();
            var scope = await ResolveRepositoryAsync(git, root, isWorktree, commits).ConfigureAwait(false);
            if (!scope.Missing)
            {
                // 書いたファイルのうちこの場所のもの（入れ子のリポジトリ・ワークツリーに書いたものは、そちらの場所のもの）。
                var written = work.WrittenFiles.Where(file => FindWorkingRoot(Path.GetDirectoryName(file) ?? file) is { } at && SamePath(at.Root, root));
                var committed = await FilesOfCommitsAsync(git.For(root), root, scope.SessionCommits).ConfigureAwait(false);
                scope = scope with
                {
                    SessionFiles = written.Concat(committed).Select(NormalizePath).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
                };
            }
            scopes.Add(scope);
        }
        return new ClaudeWorkPlaces(scopes, outside);
    }

    /// <summary>フォルダーの居場所：属するリポジトリ（<see cref="Root"/>）、無くなった場所（<see cref="Gone"/>）、どちらも無ければ git の外。</summary>
    private sealed record Located(string? Root, bool IsWorktree, string? Gone);

    /// <summary>
    /// フォルダーがどのリポジトリのものか。フォルダーが無いときは、在る所まで上って見つかったリポジトリが<b>その無くなった部分を
    /// 知っている</b>（HEAD か索引に入っている＝リポジトリの中で消したもの）ときだけそのリポジトリのものとする。知らなければ
    /// 消したワークツリーや片づけた作業用フォルダーなので、外側のリポジトリの変更として数えず、無くなった場所（いちばん上の無いフォルダー）を返す。
    /// </summary>
    private static async Task<Located> LocateCoreAsync(GitService git, string directory)
    {
        var gone = TopMissing(directory);
        if (FindWorkingRoot(directory) is not { } found)
            return new Located(null, false, gone);
        if (gone is null)
            return new Located(found.Root, found.IsWorktree, null);
        var relative = Path.GetRelativePath(found.Root, gone).Replace('\\', '/');
        var repository = git.For(found.Root);
        // パスはそのまま読ませる（glob にすると、消えた a[1] を a1 があるせいで「まだある」と取り違える）。
        var inHead = await repository.RunAsync(GitCompareArgs.LiteralPathspecs, "ls-tree", "--name-only", "HEAD", "--", relative).ConfigureAwait(false);
        if (inHead.Success && inHead.Output.Trim().Length > 0)
            return new Located(found.Root, found.IsWorktree, null);
        var inIndex = await repository.RunAsync(GitCompareArgs.LiteralPathspecs, "ls-files", "--", relative).ConfigureAwait(false);
        return inIndex.Success && inIndex.Output.Trim().Length > 0
            ? new Located(found.Root, found.IsWorktree, null)
            : new Located(null, false, gone);
    }

    /// <summary><paramref name="path"/> から上って、いちばん上の無いフォルダー（在るなら null）。</summary>
    private static string? TopMissing(string path)
    {
        try
        {
            string? gone = null;
            for (var dir = new DirectoryInfo(Path.GetFullPath(path)); dir is not null && !dir.Exists; dir = dir.Parent)
                gone = dir.FullName;
            return gone;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>作業フォルダー（cwd）のリポジトリの範囲（1 つだけ欲しいとき）。無ければ触った最初のリポジトリ。</summary>
    public static async Task<ClaudeWorkScope?> ResolveAsync(GitService git, ClaudeSessionWork work)
    {
        var places = await ResolveAllAsync(git, work).ConfigureAwait(false);
        var home = work.Cwd is { } cwd ? FindWorkingRoot(cwd) : null;
        return places.Repositories.FirstOrDefault(s => home is { } h && SamePath(s.RepositoryRoot, h.Root) && !s.Missing)
               ?? places.Repositories.FirstOrDefault(s => !s.Missing);
    }

    /// <summary>1 つのリポジトリの範囲。作ったコミットが書き直されて（amend・rebase）HEAD から辿れなくなったものは飛ばし、
    /// 辿れる最初のものの親を起点にする。読めなければ <see cref="ClaudeWorkScope.Missing"/>。
    /// Stop フックのたびに呼ぶので git は数回で済ませる：ハッシュはまとめて引き、辿れるかは古い順に最初の 1 つが見つかるまで、
    /// 印を付けるコミットは起点からの一覧 1 回で決める。</summary>
    private static async Task<ClaudeWorkScope> ResolveRepositoryAsync(GitService git, string root, bool isWorktree, IReadOnlyList<string> commits)
    {
        var name = Path.GetFileName(root.TrimEnd('\\', '/'));
        if (!Directory.Exists(root))
            return new ClaudeWorkScope(root, "", name, isWorktree, 0) { Missing = true };
        var repository = git.For(root);
        if (await repository.ResolveCommitAsync("HEAD").ConfigureAwait(false) is not { } head)
        {
            // コミットがまだ無いのか、git として読めないのか。
            var readable = (await repository.RunAsync("rev-parse", "--git-dir").ConfigureAwait(false)).Success;
            return new ClaudeWorkScope(root, "", name, isWorktree, 0) { Missing = true, Unborn = readable };
        }

        var resolved = await ResolveCommitsAsync(repository, commits).ConfigureAwait(false);
        string? first = null;
        foreach (var commit in resolved)
        {
            if (await repository.IsAncestorAsync(commit, head).ConfigureAwait(false))
            {
                first = commit;
                break;
            }
        }
        var start = head;
        var made = new List<string>();
        var count = 0;
        if (first is not null)
        {
            // 根のコミット（親が無い）は起点にできないので、そのコミット自身を起点にする（それより後が見える）。
            start = await repository.ResolveCommitAsync(first + "^").ConfigureAwait(false) ?? first;
            var range = start == head ? null : await repository.RunAsync("rev-list", $"{start}..{head}", "--").ConfigureAwait(false);
            var reachable = range is { Success: true }
                ? range.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet(StringComparer.OrdinalIgnoreCase)
                : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            count = reachable.Count;
            reachable.Add(first);
            made.AddRange(resolved.Where(reachable.Contains));
        }
        var branch = await repository.GetHeadBranchAsync().ConfigureAwait(false);
        return new ClaudeWorkScope(root, start, name, isWorktree, count) { Branch = branch, SessionCommits = made };
    }

    /// <summary>記録の短いハッシュを、このリポジトリにある完全なハッシュへ（記録の順・重複なし）。無いものは落とす。git はふつう 1 回。</summary>
    private static async Task<IReadOnlyList<string>> ResolveCommitsAsync(GitService repository, IReadOnlyList<string> commits)
    {
        var hashes = commits.Where(hash => hash.Length > 0 && hash.All(Uri.IsHexDigit)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (hashes.Count == 0)
            return [];
        var result = await repository.RunAsync(["rev-list", "--no-walk=unsorted", "--ignore-missing", .. hashes, "--"]).ConfigureAwait(false);
        if (result.Success)
            return result.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(hash => hash.Length >= 40).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        // まとめて引けない（あいまいな短いハッシュなど）ときだけ 1 つずつ。
        var one = new List<string>();
        foreach (var hash in hashes)
        {
            if (await repository.ResolveCommitAsync(hash).ConfigureAwait(false) is { } full && !one.Contains(full, StringComparer.OrdinalIgnoreCase))
                one.Add(full);
        }
        return one;
    }

    /// <summary>HEAD の reflog の 1 行：入ったコミット・時刻（秒）・何で動いたか（<c>commit: 件名</c> など）。</summary>
    internal sealed record ReflogEntry(string Hash, DateTimeOffset At, string Subject);

    /// <summary>コミットを作った動き（reset・checkout は作っていない）。</summary>
    private static readonly string[] CommittingMoves = ["commit", "cherry-pick", "merge", "revert", "rebase", "am"];

    /// <summary>HEAD の reflog（新しい順）。読めなければ空。</summary>
    private static async Task<IReadOnlyList<ReflogEntry>> ReadReflogAsync(GitService repository)
    {
        var result = await repository.RunAsync("reflog", "show", "--date=unix", "--format=%H%x09%gd%x09%gs", "HEAD", "--").ConfigureAwait(false);
        return result.Success ? ParseReflog(result.Output) : [];
    }

    internal static IReadOnlyList<ReflogEntry> ParseReflog(string output)
    {
        var entries = new List<ReflogEntry>();
        foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var parts = line.Split('\t', 3);
            // %gd は --date=unix で HEAD@{1733390000}
            if (parts.Length < 3)
                continue;
            var open = parts[1].IndexOf("@{", StringComparison.Ordinal);
            if (open < 0 || !long.TryParse(parts[1].AsSpan(open + 2).TrimEnd('}'), out var seconds))
                continue;
            entries.Add(new ReflogEntry(parts[0], DateTimeOffset.FromUnixTimeSeconds(seconds), parts[2]));
        }
        return entries;
    }

    /// <summary>その間に作られたコミット（古い順・重複なし）。reflog の時刻は秒で切り捨てなので、前後に 1 秒の余裕をみる。</summary>
    internal static IReadOnlyList<string> CommitsIn(IReadOnlyList<ReflogEntry> reflog, (DateTimeOffset From, DateTimeOffset To) window)
    {
        var from = window.From.AddSeconds(-1);
        var to = window.To.AddSeconds(1);
        return reflog
            .Where(entry => entry.At >= from && entry.At <= to
                            && CommittingMoves.Any(move => entry.Subject.StartsWith(move, StringComparison.Ordinal)
                                                           && entry.Subject.Length > move.Length
                                                           && entry.Subject[move.Length] is ':' or ' '))
            .Select(entry => entry.Hash)
            .Reverse()
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>コミットに入っているファイル（絶対パス）。git は 1 回。読めなければ空。</summary>
    private static async Task<IReadOnlyList<string>> FilesOfCommitsAsync(GitService repository, string root, IReadOnlyList<string> commits)
    {
        if (commits.Count == 0)
            return [];
        // -z：引用符で囲まれたパス（タブ・改行・"を含む）をそのまま読む。
        var result = await repository.RunAsync(["log", "--no-walk=unsorted", "--format=", "--name-only", "-z", .. commits, "--"]).ConfigureAwait(false);
        return result.Success ? ParseNameList(result.Output).Select(path => Path.Combine(root, path)).ToList() : [];
    }

    /// <summary><c>--name-only -z</c> の出力（NUL 区切り・コミットの間に改行が入ることがある）。</summary>
    internal static IReadOnlyList<string> ParseNameList(string output)
        => output.Split('\0').Select(part => part.Trim('\n', '\r')).Where(part => part.Length > 0).ToList();

    /// <summary>比べるためのパスの形（区切りを \ に揃えた絶対パス）。</summary>
    internal static string NormalizePath(string path)
    {
        try { return Path.GetFullPath(path).TrimEnd('\\', '/'); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return path; }
    }

    private static bool SamePath(string left, string right)
        => string.Equals(left.TrimEnd('\\', '/'), right.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);

    /// <summary><paramref name="path"/> から上へ <c>.git</c> を探す。フォルダーならふつうのリポジトリ、ファイルならワークツリー
    /// （<c>gitdir:</c> で本体を指す）。無いフォルダー（消したファイルの親）は在る所まで上る。</summary>
    public static (string Root, bool IsWorktree)? FindWorkingRoot(string path)
    {
        try
        {
            for (var dir = new DirectoryInfo(Path.GetFullPath(path)); dir is not null; dir = dir.Parent)
            {
                var marker = Path.Combine(dir.FullName, ".git");
                if (Directory.Exists(marker))
                    return (dir.FullName, false);
                if (File.Exists(marker))
                    return (dir.FullName, true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
        }
        return null;
    }
}
