using System;
using System.IO;
using System.Threading.Tasks;

namespace sk0ya.Loomo.Services.ClaudeCode;

/// <summary>
/// Claude のセッションがしたことを Diff で見る範囲（§15.4）：<see cref="RepositoryRoot"/>（ワークツリーならその根）の
/// <see cref="StartCommit"/>（含まない）から、作業中の状態まで。起点は<b>この会話で Claude が最初に作ったコミットの親</b>
/// ——まだコミットしていなければ HEAD（＝作業中の変更だけ）。
/// </summary>
/// <param name="Label">札・Diff の見出しに添える場所の名前（ワークツリーならそのフォルダー名、でなければブランチ名）。</param>
/// <param name="CommitCount">範囲に入る Claude 以外も含むコミットの数（起点 → HEAD）。</param>
public sealed record ClaudeWorkScope(string RepositoryRoot, string StartCommit, string Label, bool IsWorktree, int CommitCount);

public static class ClaudeWorkScopeResolver
{
    /// <summary>
    /// <paramref name="work"/> の居場所（cwd）のリポジトリで範囲を決める。リポジトリの外・空のリポジトリなら null。
    /// 作ったコミットが書き直されて（amend・rebase）HEAD から辿れなくなったものは飛ばし、辿れる最初のものを使う。
    /// </summary>
    public static async Task<ClaudeWorkScope?> ResolveAsync(GitService git, ClaudeSessionWork work)
    {
        if (work.Cwd is not { Length: > 0 } cwd || FindWorkingRoot(cwd) is not { } found)
            return null;
        var repository = git.For(found.Root);
        if (await repository.ResolveCommitAsync("HEAD").ConfigureAwait(false) is not { } head)
            return null;

        var start = head;
        foreach (var shortHash in work.Commits)
        {
            if (await repository.ResolveCommitAsync(shortHash).ConfigureAwait(false) is not { } commit
                || !await repository.IsAncestorAsync(commit, head).ConfigureAwait(false))
                continue;
            // 根のコミット（親が無い）は起点にできないので、そのコミット自身を起点にする（それより後が見える）。
            start = await repository.ResolveCommitAsync(commit + "^").ConfigureAwait(false) ?? commit;
            break;
        }
        var count = start == head ? 0 : await repository.CountRangeCommitsAsync(start, head).ConfigureAwait(false) ?? 0;
        var branch = await repository.GetHeadBranchAsync().ConfigureAwait(false);
        var label = found.IsWorktree ? Path.GetFileName(found.Root.TrimEnd('\\', '/')) : branch ?? head[..7];
        return new ClaudeWorkScope(found.Root, start, label, found.IsWorktree, count);
    }

    /// <summary><paramref name="path"/> から上へ <c>.git</c> を探す。フォルダーならふつうのリポジトリ、ファイルならワークツリー
    /// （<c>gitdir:</c> で本体を指す）。サブモジュールの <c>.git</c> ファイルもワークツリーとして読むが、見せ方に違いは無い。</summary>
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
