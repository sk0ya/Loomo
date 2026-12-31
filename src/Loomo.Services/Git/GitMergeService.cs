using System.Threading.Tasks;

namespace sk0ya.Loomo.Services;

/// <summary>マージを実行する。</summary>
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
}
