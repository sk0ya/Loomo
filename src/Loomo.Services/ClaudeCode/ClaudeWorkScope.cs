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

    /// <summary>フォルダーが無い・git として読めない（消したワークツリーなど）。札では押せない行にする。</summary>
    public bool Missing { get; init; }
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
        var roots = new List<(string Root, bool IsWorktree)>();
        var outside = new List<string>();
        void Add((string Root, bool IsWorktree) found)
        {
            if (!roots.Any(r => SamePath(r.Root, found.Root)))
                roots.Add(found);
        }
        foreach (var file in work.WrittenFiles)
        {
            if (FindWorkingRoot(Path.GetDirectoryName(file) ?? file) is { } found)
                Add(found);
            else
                outside.Add(file);
        }
        var commitRoots = new List<(ClaudeCommitMade Commit, string? Root)>();
        foreach (var commit in work.Commits)
        {
            var found = (commit.Directory ?? work.Cwd) is { } where ? FindWorkingRoot(where) : null;
            if (found is { } f)
                Add(f);
            commitRoots.Add((commit, found?.Root));
        }
        if (roots.Count == 0 && work.Cwd is { } cwd && FindWorkingRoot(cwd) is { } home)
            Add(home);

        var scopes = new List<ClaudeWorkScope>();
        foreach (var (root, isWorktree) in roots)
        {
            var commits = commitRoots.Where(c => c.Root is null || SamePath(c.Root, root)).Select(c => c.Commit.Hash).ToList();
            scopes.Add(await ResolveRepositoryAsync(git, root, isWorktree, commits).ConfigureAwait(false));
        }
        return new ClaudeWorkPlaces(scopes, outside);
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
    /// 辿れる最初のものの親を起点にする。読めなければ <see cref="ClaudeWorkScope.Missing"/>。</summary>
    private static async Task<ClaudeWorkScope> ResolveRepositoryAsync(GitService git, string root, bool isWorktree, IReadOnlyList<string> commits)
    {
        var name = Path.GetFileName(root.TrimEnd('\\', '/'));
        if (!Directory.Exists(root))
            return new ClaudeWorkScope(root, "", name, isWorktree, 0) { Missing = true };
        var repository = git.For(root);
        if (await repository.ResolveCommitAsync("HEAD").ConfigureAwait(false) is not { } head)
            return new ClaudeWorkScope(root, "", name, isWorktree, 0) { Missing = true };

        var made = new List<string>();
        foreach (var shortHash in commits)
        {
            if (await repository.ResolveCommitAsync(shortHash).ConfigureAwait(false) is { } commit
                && await repository.IsAncestorAsync(commit, head).ConfigureAwait(false))
                made.Add(commit);
        }
        var start = head;
        if (made.Count > 0)
        {
            // 根のコミット（親が無い）は起点にできないので、そのコミット自身を起点にする（それより後が見える）。
            start = await repository.ResolveCommitAsync(made[0] + "^").ConfigureAwait(false) ?? made[0];
        }
        var count = start == head ? 0 : await repository.CountRangeCommitsAsync(start, head).ConfigureAwait(false) ?? 0;
        var branch = await repository.GetHeadBranchAsync().ConfigureAwait(false);
        return new ClaudeWorkScope(root, start, name, isWorktree, count) { Branch = branch, SessionCommits = made };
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
