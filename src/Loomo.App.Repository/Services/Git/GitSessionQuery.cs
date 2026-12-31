using sk0ya.Loomo.Services;

namespace sk0ya.Loomo.App.Services;

public sealed record GitSessionOverview(
    GitStatusSnapshot Status,
    IReadOnlyList<GitBranchInfo> Branches,
    IReadOnlyList<string> Remotes,
    IReadOnlyList<GitTagInfo> Tags,
    IReadOnlyList<GitSubmoduleInfo> Submodules);

/// <summary>Git セッションのコミット詳細と作業ツリーファイルを読み取る Query。</summary>
public sealed class GitSessionQuery
{
    private readonly GitService _git;

    public GitSessionQuery(GitService git) => _git = git;

    public Task<string> GetCommitSummaryAsync(string hash) => _git.History.GetCommitSummaryAsync(hash);

    public Task<string> GetRangeNumstatAsync(string fromHash, string toHash) =>
        _git.History.GetRangeNumstatAsync(fromHash, toHash);

    public Task<int?> CountRangeCommitsAsync(string fromHash, string toHash) =>
        _git.History.CountRangeCommitsAsync(fromHash, toHash);

    public async Task<GitSessionOverview> LoadOverviewAsync()
    {
        var status = await _git.GetStatusAsync();
        if (!status.IsRepository)
            return new(status, Array.Empty<GitBranchInfo>(), Array.Empty<string>(),
                Array.Empty<GitTagInfo>(), Array.Empty<GitSubmoduleInfo>());
        return new(status, await _git.GetBranchesAsync(), await _git.GetRemotesAsync(),
            await _git.GetTagsAsync(), await _git.GetSubmodulesAsync());
    }

    public Task<string> GetCommitPatchAsync(string hash) => _git.History.GetCommitPatchAsync(hash);

    public Task<(string? BaseRef, IReadOnlyList<string> Hashes)> GetBranchOwnCommitsAsync() => _git.GetBranchOwnCommitsAsync();

    public Task<IReadOnlyList<GitLogRow>> GetLogPageAsync(
        string? branch, int take, int skip, string? path) => _git.GetLogAsync(branch, take, skip, path);

    /// <summary>絞り込み条件込みでログの1ページを引く（条件は git 側で効く）。</summary>
    public Task<IReadOnlyList<GitLogRow>> GetLogPageAsync(GitLogQuery query) => _git.GetLogAsync(query);

    /// <summary>リネームを追った履歴の「コミットごとのパス」表。</summary>
    public Task<IReadOnlyDictionary<string, string>> GetRenameTrailAsync(string relativePath) =>
        _git.History.GetRenameTrailAsync(relativePath);

    /// <summary>そのコミット時点のファイル内容（失敗は理由付き）。</summary>
    public Task<GitCommandResult> GetFileAtRevisionAsync(string hash, string relativePath) =>
        _git.Diffs.GetFileAtRevisionAsync(hash, relativePath);

    /// <summary>リポジトリルート基準の相対パス（存在しないファイルでも解決する）。</summary>
    public string? ToFullPath(string relativePath)
    {
        var root = _git.RootPath;
        return string.IsNullOrEmpty(root)
            ? null
            : Path.GetFullPath(Path.Combine(root, relativePath));
    }

    public string? ResolveExistingChangedFile(string relativePath)
    {
        var root = _git.RootPath;
        if (string.IsNullOrEmpty(root)) return null;
        var fullPath = Path.GetFullPath(Path.Combine(root, relativePath));
        return File.Exists(fullPath) ? fullPath : null;
    }
}
