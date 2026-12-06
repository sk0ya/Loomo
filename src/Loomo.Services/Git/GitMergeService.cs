using System.Threading.Tasks;

namespace sk0ya.Loomo.Services;

/// <summary>マージ、チェリーピック、リバート操作を実行する。</summary>
public sealed class GitMergeService
{
    private readonly GitMutationExecutor _mutations;

    public GitMergeService(GitMutationExecutor mutations) => _mutations = mutations;

    public Task<GitCommandResult> MergeAsync(
        string branch, GitMergeStrategy strategy = GitMergeStrategy.Default) =>
        strategy switch
        {
            GitMergeStrategy.FastForwardOnly => _mutations.ExecuteAsync("merge", "--ff-only", branch),
            GitMergeStrategy.NoFastForward => _mutations.ExecuteAsync("merge", "--no-ff", "--no-edit", branch),
            GitMergeStrategy.Squash => _mutations.ExecuteAsync("merge", "--squash", branch),
            _ => _mutations.ExecuteAsync("merge", "--no-edit", branch),
        };

    public Task<GitCommandResult> ContinueMergeAsync() =>
        _mutations.ExecuteAsync("merge", "--continue");

    public Task<GitCommandResult> AbortMergeAsync() =>
        _mutations.ExecuteAsync("merge", "--abort");

    public Task<GitCommandResult> CherryPickAsync(string hash) =>
        _mutations.ExecuteAsync("cherry-pick", hash);

    /// <summary>コミットを作らずに変更だけ取り込む（<c>--no-commit</c>）。
    /// 取り込んだ内容をそのまま出すのではなく<b>手直ししてから</b>コミットしたいときの経路で、
    /// 結果はステージされた状態で作業ツリーに残る。</summary>
    public Task<GitCommandResult> CherryPickNoCommitAsync(string hash) =>
        _mutations.ExecuteAsync("cherry-pick", "--no-commit", hash);

    public Task<GitCommandResult> ContinueCherryPickAsync() =>
        _mutations.ExecuteAsync("cherry-pick", "--continue");

    public Task<GitCommandResult> SkipCherryPickAsync() =>
        _mutations.ExecuteAsync("cherry-pick", "--skip");

    public Task<GitCommandResult> AbortCherryPickAsync() =>
        _mutations.ExecuteAsync("cherry-pick", "--abort");

    public Task<GitCommandResult> ContinueRevertAsync() =>
        _mutations.ExecuteAsync("revert", "--continue");

    public Task<GitCommandResult> SkipRevertAsync() =>
        _mutations.ExecuteAsync("revert", "--skip");

    public Task<GitCommandResult> AbortRevertAsync() =>
        _mutations.ExecuteAsync("revert", "--abort");

    /// <summary>スカッシュマージ（<c>merge --squash</c>）を終える＝git が用意した <c>SQUASH_MSG</c> でコミットする。
    /// <c>MERGE_HEAD</c> が無いので <c>merge --continue</c> は使えない。エディタは開かない（GIT_EDITOR=true）。</summary>
    public Task<GitCommandResult> CommitSquashMergeAsync() =>
        _mutations.ExecuteAsync("commit", "--no-edit");

    /// <summary>スカッシュマージをやめる。取り込んだ変更（インデックス）を戻し、マージと関わりのない作業ツリーの変更は残す。</summary>
    public Task<GitCommandResult> AbortSquashMergeAsync() =>
        _mutations.ExecuteAsync("reset", "--merge");

    /// <summary><c>git am</c> の続き・飛ばし・中止。</summary>
    public Task<GitCommandResult> ContinueApplyMailboxAsync() =>
        _mutations.ExecuteAsync("am", "--continue");

    public Task<GitCommandResult> SkipApplyMailboxAsync() =>
        _mutations.ExecuteAsync("am", "--skip");

    public Task<GitCommandResult> AbortApplyMailboxAsync() =>
        _mutations.ExecuteAsync("am", "--abort");

    public Task<GitCommandResult> RevertAsync(string hash) =>
        _mutations.ExecuteAsync("revert", "--no-edit", hash);

    /// <summary>打ち消しコミットを作らずに、打ち消す変更だけ作業ツリーへ入れる（<c>--no-commit</c>）。</summary>
    public Task<GitCommandResult> RevertNoCommitAsync(string hash) =>
        _mutations.ExecuteAsync("revert", "--no-commit", hash);
}
