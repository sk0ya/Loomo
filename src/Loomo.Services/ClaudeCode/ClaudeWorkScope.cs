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
    /// この会話のファイル（絶対パス）：この場所に Claude が書いたファイル（編集・書き込みの道具）、この会話が作ったコミットに入っているファイル、
    /// この会話のコマンド（Bash・PowerShell）が書いたファイル——コマンドを動かしていた間に更新された変更ファイルと、コマンドに名前が出て
    /// 増えた・消えた・名前が変わったファイル。同じリポジトリでほかのタブの Claude・人の手が変えたものと分けるための物差し（§15.4）。
    /// コマンドの間に人やほかのタブが同じリポジトリを書き換えたら、それもこちらに入る（間でしか分からない）。
    /// </summary>
    public IReadOnlyList<string> SessionFiles { get; init; } = [];

    /// <summary>起点から作業中までに変わったファイル（未追跡を含む・リポジトリの根からの相対パス）。札の数に使う。</summary>
    public IReadOnlyList<GitCommitFileChange> ChangedFiles { get; init; } = [];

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
            if (commit.SearchPaths is { } searchPaths)
            {
                // 結果に出ただけのハッシュ：それを持つリポジトリが見つかったときだけコミットとして数える。
                if (await FindRepositoryWithAsync(git, commit.Hash, (commit.Directory ?? work.Cwd) is { } ran ? searchPaths.Prepend(ran) : searchPaths)
                        .ConfigureAwait(false) is { } holder)
                {
                    Add(holder.Root, holder.IsWorktree, false);
                    commitRoots.Add((commit with { SearchPaths = null }, holder.Root));
                }
                continue;
            }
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

        // コマンドで書いた場所（sed -i・cat >・スクリプト・ワークツリーへ cd して書いた等）：コマンドを動かした場所と名前の出たパスの
        // リポジトリ。書く道具でもコミットでも触っていない場所は、コマンドが書いたファイルが見つかったときだけ足す。
        var shell = new ShellEvidence(work.ShellRuns);
        var shellOnly = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (root, isWorktree) in shell.Repositories())
        {
            if (!roots.Any(r => SamePath(r.Root, root)))
            {
                Add(root, isWorktree, false);
                shellOnly.Add(root);
            }
        }
        foreach (var file in shell.OutsideGitWrites())
        {
            if (!outside.Contains(file, StringComparer.OrdinalIgnoreCase))
                outside.Add(file);
        }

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
                var repository = git.For(root);
                var changed = await ChangedFilesAsync(repository, scope.StartCommit).ConfigureAwait(false);
                // 書いたファイルのうちこの場所のもの（入れ子のリポジトリ・ワークツリーに書いたものは、そちらの場所のもの）。
                var written = work.WrittenFiles.Where(file => FindWorkingRoot(Path.GetDirectoryName(file) ?? file) is { } at && SamePath(at.Root, root));
                var committed = await FilesOfCommitsAsync(repository, root, scope.SessionCommits).ConfigureAwait(false);
                var byShell = shell.WrittenIn(root, changed).ToList();
                if (shellOnly.Contains(root) && byShell.Count == 0)
                    continue;   // コマンドで通っただけ（読んだ・ビルドした）の場所
                scope = scope with
                {
                    SessionFiles = written.Concat(committed).Concat(byShell).Select(NormalizePath).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
                    ChangedFiles = changed,
                };
            }
            else if (shellOnly.Contains(root))
                continue;
            scopes.Add(scope);
        }
        return new ClaudeWorkPlaces(scopes, outside);
    }

    /// <summary>
    /// <paramref name="hash"/> のコミットを持つリポジトリ：<paramref name="places"/>（コマンドを動かした場所、名前の出たパス）のリポジトリを
    /// 順に見て、最初に持っていたもの。同じリポジトリは 1 回だけ見る。どこにも無ければ null（文字を出しただけのコマンド）。
    /// </summary>
    private static async Task<(string Root, bool IsWorktree)?> FindRepositoryWithAsync(GitService git, string hash, IEnumerable<string> places)
    {
        if (hash.Length == 0 || !hash.All(Uri.IsHexDigit))
            return null;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var place in places)
        {
            if (FindWorkingRoot(place) is not { } at || !seen.Add(at.Root))
                continue;
            if (await git.For(at.Root).ResolveCommitAsync(hash).ConfigureAwait(false) is not null)
                return at;
        }
        return null;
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

    /// <summary>1 つのリポジトリの範囲。作ったコミットが書き直されて（amend・rebase）HEAD から辿れなくなったものは、書き直したあとの
    /// コミットへ付け替え（<see cref="FollowRewrittenAsync"/>）、見つからなければ飛ばして、辿れるうちいちばん古いものの親を起点にする。
    /// 読めなければ <see cref="ClaudeWorkScope.Missing"/>。
    /// Stop フックのたびに呼ぶので git は数回で済ませる：ハッシュはまとめて引き、辿れるかは HEAD からの一覧 1 回、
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

        // 作り直された（rebase・amend）コミットは、作り直したあとのコミットへ付け替える（古い順に並ぶ）。
        var resolved = await FollowRewrittenAsync(repository, await ResolveCommitsAsync(repository, commits).ConfigureAwait(false), head)
            .ConfigureAwait(false);
        var first = resolved.Count > 0 ? resolved[0] : null;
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

    /// <summary>書き直しを追う深さ（HEAD からのコミット数）。会話のコミットがそれより深く埋もれることはまず無い。</summary>
    private const int FollowDepth = 500;

    /// <summary>コミットの見分けに使う形：ハッシュ・作者のメール・作者の時刻（秒）・件名。</summary>
    private const string IdentityFormat = "--format=%H%x09%ae%x09%at%x09%s";

    private sealed record CommitIdentity(string Hash, string Email, string AuthorTime, string Subject)
    {
        /// <summary>作者と作者の時刻。rebase・amend・cherry-pick で作り直しても変わらない（件名は amend で変わることがある）。</summary>
        public string Author => $"{Email}\t{AuthorTime}";
        public string Full => $"{Author}\t{Subject}";
    }

    /// <summary>
    /// 会話のコミットを、<paramref name="head"/> から辿れるコミットへ当てる（HEAD に近いほど後ろ＝古い順）。辿れないもの（rebase・amend で
    /// 作り直された）は、作者と作者の時刻（rebase・amend で変わらない）が同じで HEAD から辿れるコミットが 1 つだけならそれへ付け替え、
    /// 無ければ落とす。<para>付け替えないと、リベースのあと会話のコミットが消え、起点が HEAD に戻って会話の変更がまるごと見えなくなる。
    /// 付け替え先は<b>会話のコミットだけ</b>——リベースで取り込んだほかの人のコミットは入らない。</para>
    /// </summary>
    public static async Task<IReadOnlyList<string>> FollowRewrittenAsync(GitService repository, IReadOnlyList<string> commits, string head)
    {
        if (commits.Count == 0)
            return [];
        var recent = await ReadIdentitiesAsync(repository, ["log", "-n", FollowDepth.ToString(System.Globalization.CultureInfo.InvariantCulture),
            IdentityFormat, head, "--"]).ConfigureAwait(false);
        var depth = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < recent.Count; i++)
            depth.TryAdd(recent[i].Hash, i);

        var followed = new List<string>();
        var deep = new List<string>();   // 一覧より深い（古い）が辿れるもの
        var lost = new List<string>();
        foreach (var commit in commits)
        {
            if (depth.ContainsKey(commit))
                followed.Add(commit);
            else if (await repository.IsAncestorAsync(commit, head).ConfigureAwait(false))
                deep.Add(commit);
            else
                lost.Add(commit);
        }
        if (lost.Count > 0)
        {
            var byAuthor = recent.GroupBy(c => c.Author).ToDictionary(g => g.Key, g => g.ToList());
            foreach (var old in await ReadIdentitiesAsync(repository, ["log", "--no-walk=unsorted", IdentityFormat, .. lost, "--"]).ConfigureAwait(false))
            {
                if (!byAuthor.TryGetValue(old.Author, out var same))
                    continue;
                // 同じ作者・同じ秒のコミットが幾つもあれば件名でも絞る（スクリプトで続けて作ったときなど）。
                if (same.Count > 1)
                    same = same.Where(c => c.Full == old.Full).ToList();
                if (same is [var only])
                    followed.Add(only.Hash);
            }
        }
        return deep
            .Concat(followed.Distinct(StringComparer.OrdinalIgnoreCase).OrderByDescending(hash => depth[hash]))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static async Task<IReadOnlyList<CommitIdentity>> ReadIdentitiesAsync(GitService repository, string[] args)
    {
        var result = await repository.RunAsync(args).ConfigureAwait(false);
        if (!result.Success)
            return [];
        var identities = new List<CommitIdentity>();
        foreach (var line in result.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = line.TrimEnd('\r').Split('\t', 4);
            if (parts.Length == 4 && parts[0].Length >= 40)
                identities.Add(new CommitIdentity(parts[0], parts[1], parts[2], parts[3]));
        }
        return identities;
    }

    /// <summary>HEAD の reflog の 1 行：入ったコミット・時刻（秒）・何で動いたか（<c>commit: 件名</c> など）。</summary>
    internal sealed record ReflogEntry(string Hash, DateTimeOffset At, string Subject);

    /// <summary>コミットを作った動き（reset・checkout は作っていない）。rebase は入れない：<c>rebase (start)</c> は取り込んだ先
    /// （ほかの人のコミット）へ移っただけで、<c>(pick)</c> は前からあるコミットの作り直し（会話のコミットなら
    /// <see cref="FollowRewrittenAsync"/> が元のハッシュから付け替える）。数えると、リベースで取り込んだものが会話の変更になる。</summary>
    private static readonly string[] CommittingMoves = ["commit", "cherry-pick", "merge", "revert", "am"];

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
                                                           && entry.Subject[move.Length] is ':' or ' ')
                            // 早送りのマージ（merge main: Fast-forward）はコミットを作らず、取り込んだ先へ移っただけ。
                            && !entry.Subject.EndsWith(": Fast-forward", StringComparison.Ordinal))
            .Select(entry => entry.Hash)
            .Reverse()
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>起点から作業中までに変わったファイル：<c>git diff &lt;起点&gt;</c> の一覧に未追跡（無視するものは除く）を足したもの。
    /// 未追跡は <see cref="GitCommitFileChange.Status"/> が <c>?</c>。Diff の Claude の変更の範囲（作業中を未追跡込みで固める）と同じ数になる。</summary>
    private static async Task<IReadOnlyList<GitCommitFileChange>> ChangedFilesAsync(GitService repository, string start)
    {
        repository.InvalidateReadCache();   // 基準ごとの答えを覚えているので、ターンをまたいだ古い一覧を使わない
        var files = (await repository.GetCompareChangesAsync(start).ConfigureAwait(false)).Files.ToList();
        var untracked = await repository.RunAsync("ls-files", "--others", "--exclude-standard", "-z").ConfigureAwait(false);
        if (untracked.Success)
        {
            var known = files.Select(f => f.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
            files.AddRange(ParseNameList(untracked.Output).Where(known.Add).Select(path => new GitCommitFileChange('?', path, null)));
        }
        return files;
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

    /// <summary>
    /// 会話のコマンドが書いたファイルを当てる手がかり（§15.4）：動かした間（前は 1 秒・後は 2 秒の余裕）と、コマンドに名前の出たパス。
    /// <list type="bullet">
    /// <item>在るファイル：動かした間に更新された。名前が出ていて、git の上で増えた・名前が変わった（<c>mv</c> は更新時刻を変えない）。</item>
    /// <item>消えたファイル：名前が出ていた（<c>rm</c>・<c>git rm</c>）。</item>
    /// </list>
    /// </summary>
    private sealed class ShellEvidence
    {
        private readonly IReadOnlyList<ClaudeShellRun> _runs;
        private readonly List<(DateTime From, DateTime To)> _windows;
        /// <summary>作業ツリーのファイルを書いたかもしれない間：履歴を動かす git（pull・rebase・checkout など）の間は除く
        /// ——その間に変わったファイルは取り込んだ先の中身で、会話が書いたものではない。</summary>
        private readonly List<(DateTime From, DateTime To)> _writingWindows;
        private readonly HashSet<string> _named;
        private readonly Dictionary<string, (string Root, bool IsWorktree)?> _roots = new(StringComparer.OrdinalIgnoreCase);

        public ShellEvidence(IReadOnlyList<ClaudeShellRun> runs)
        {
            _runs = runs;
            _windows = runs.Select(Window).ToList();
            _writingWindows = runs.Where(run => !run.MovesHistory).Select(Window).ToList();
            _named = new HashSet<string>(runs.SelectMany(run => run.Paths).Select(NormalizePath), StringComparer.OrdinalIgnoreCase);
        }

        private static (DateTime From, DateTime To) Window(ClaudeShellRun run)
            => (run.From.UtcDateTime.AddSeconds(-1), run.To.UtcDateTime.AddSeconds(2));

        private static bool Within((DateTime From, DateTime To) window, DateTime at) => at >= window.From && at <= window.To;

        /// <summary>フォルダーのリポジトリ（同じフォルダーは 1 回だけ探す）。</summary>
        private (string Root, bool IsWorktree)? RootOf(string directory)
        {
            if (!_roots.TryGetValue(directory, out var found))
                _roots[directory] = found = FindWorkingRoot(directory);
            return found;
        }

        /// <summary>コマンドを動かした場所と、名前の出たパスのリポジトリ（初めに出た順）。</summary>
        public IEnumerable<(string Root, bool IsWorktree)> Repositories()
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var run in _runs)
            {
                var places = run.Directory is { } directory ? run.Paths.Select(DirectoryOf).Prepend(directory) : run.Paths.Select(DirectoryOf);
                foreach (var place in places)
                {
                    if (place is not null && RootOf(place) is { } at && seen.Add(at.Root))
                        yield return at;
                }
            }
        }

        private static string? DirectoryOf(string path) => Path.GetDirectoryName(path);

        /// <summary>git の外で、名前が出ていてそのコマンドの間に更新されたファイル。</summary>
        public IEnumerable<string> OutsideGitWrites()
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < _runs.Count; i++)
            {
                foreach (var path in _runs[i].Paths)
                {
                    if (!seen.Add(path) || DirectoryOf(path) is not { } directory || !File.Exists(path) || RootOf(directory) is not null)
                        continue;
                    if (Within(_windows[i], File.GetLastWriteTimeUtc(path)))
                        yield return path;
                    else
                        seen.Remove(path);   // 後のコマンドで書いたかもしれない
                }
            }
        }

        /// <summary>この場所の変わったファイルのうち、会話のコマンドが書いたもの（絶対パス）。</summary>
        public IEnumerable<string> WrittenIn(string root, IReadOnlyList<GitCommitFileChange> changed)
        {
            if (_runs.Count == 0)
                yield break;
            foreach (var change in changed)
            {
                var path = NormalizePath(Path.Combine(root, change.Path));
                var named = _named.Contains(path)
                            || (change.OrigPath is { Length: > 0 } orig && _named.Contains(NormalizePath(Path.Combine(root, orig))));
                bool mine;
                try
                {
                    mine = File.Exists(path)
                        ? (named && change.Status != 'M') || _writingWindows.Any(window => Within(window, File.GetLastWriteTimeUtc(path)))
                        : named;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
                {
                    mine = false;
                }
                if (mine)
                    yield return path;
            }
        }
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
