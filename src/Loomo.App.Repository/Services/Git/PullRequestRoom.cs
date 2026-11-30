namespace sk0ya.Loomo.App.Services;

/// <summary>取ってきた PR の先頭と基準のハッシュ。</summary>
internal sealed record FetchedPullRequest(string HeadHash, string BaseHash);

/// <summary>
/// ホスティング（GitHub §24.27・Azure DevOps §24.27.1）に依らない PR の扱い。
/// 先頭と基準を ref を作らずに取り（<c>fetch</c> → <c>FETCH_HEAD</c>）、Diff ペインの2点比較（分岐点から）で
/// 見せる・<c>pr/&lt;番号&gt;</c> ブランチのワークツリーで別の部屋として開く。
/// </summary>
internal sealed class PullRequestRoom(GitService git, GitSessionViewModel session, IRoomDiff diff)
{
    /// <summary>PR の先頭（<paramref name="headRef"/>）と基準（<paramref name="baseRef"/>）を取ってハッシュにする。
    /// 失敗は <paramref name="showError"/> で理由を出して null。</summary>
    public async Task<FetchedPullRequest?> FetchAsync(
        string remote, string headRef, string baseRef, string label, Action<string, string> showError)
    {
        var head = await FetchToHashAsync(remote, headRef);
        var @base = head.Hash is null ? head : await FetchToHashAsync(remote, baseRef);
        if (head.Hash is null || @base.Hash is null)
        {
            showError($"{label} を取得できませんでした", (head.Hash is null ? head.Error : @base.Error) ?? "");
            return null;
        }
        return new FetchedPullRequest(head.Hash, @base.Hash);
    }

    private async Task<(string? Hash, string? Error)> FetchToHashAsync(string remote, string reference)
    {
        var fetch = await git.RunAsync("fetch", "--no-tags", remote, reference);
        if (!fetch.Success) return (null, fetch.Message);
        var hash = await git.RunAsync("rev-parse", "FETCH_HEAD");
        return hash.Success ? (hash.Output.Trim(), null) : (null, hash.Message);
    }

    /// <summary>分岐点からの差分（GitHub の Files changed・Azure Repos の「ファイル」と同じ見え方）。</summary>
    public void ShowDiff(FetchedPullRequest fetched, string baseLabel, string headLabel)
        => diff.Show(new DiffOpenTarget.PointsRange(
            new GitCompareEndpoint(GitCompareEndpointKind.Ref, fetched.BaseHash, baseLabel),
            new GitCompareEndpoint(GitCompareEndpointKind.Ref, fetched.HeadHash, headLabel),
            FromMergeBase: true, headLabel));

    /// <summary>既にある <paramref name="branch"/> を PR の先頭 <paramref name="headHash"/> へ動かしてよいか。PR の先頭の祖先
    /// （PR に含まれるコミットだけ）なら null、PR に無いコミットを持っていれば止める理由。</summary>
    public static async Task<string?> BranchBlockerAsync(GitService git, string branch, string headHash)
    {
        var ancestor = await git.RunAsync("merge-base", "--is-ancestor", $"refs/heads/{branch}", headHash);
        return ancestor.Success ? null
            : $"ブランチ {branch} に PR に無いコミットがあります（手元で直したもの？）。動かすと消えるので止めました。" +
              $"残すなら別の名前を付けてから（git branch -m {branch} <新しい名前>）、もう一度押してください。";
    }

    /// <summary>リモートの URL が <paramref name="matches"/> に当たるリポジトリ（全リポジトリから・いまの対象を先に・origin を優先。§40）。
    /// Azure の PR・GitHub のページ（ブラウザサポート §41）もこれで手元のクローンを探す。</summary>
    public async Task<(string Root, string Remote)?> FindRepositoryByRemoteAsync(Func<string, bool> matches)
    {
        var selected = git.RootPath;
        // 一覧の初回はフォルダーを歩くので UI スレッドでは作らない。
        var repositories = await Task.Run(() => git.Repositories.Repositories);
        foreach (var repo in repositories.OrderBy(r => string.Equals(r.Root, selected, StringComparison.OrdinalIgnoreCase) ? 0 : 1))
        {
            var remotes = await git.For(repo).GetRemoteUrlsAsync();
            if (PreferOrigin(remotes).FirstOrDefault(r => matches(r.Url)) is { } remote)
                return (repo.Root, remote.Name);
        }
        return null;
    }

    /// <summary>origin を先頭にした並び（gh・Azure Repos が選ぶのと同じ順）。</summary>
    public static IEnumerable<GitRemoteInfo> PreferOrigin(IEnumerable<GitRemoteInfo> remotes)
        => remotes.OrderBy(r => string.Equals(r.Name, "origin", StringComparison.OrdinalIgnoreCase) ? 0 : 1);

    /// <summary><paramref name="branch"/> を PR の先頭から作ってワークツリーに置き、その部屋へ移る。今の作業ツリーには触らない。</summary>
    public async Task OpenWorktreeAsync(string branch, string folderName, string headHash, Action<string, string> showError)
    {
        if (session.Worktrees.FirstOrDefault(w => w.Branch == branch) is { } existing)
        {
            // もう置いてある：先頭が進んでいればそのワークツリーで pull してもらう（勝手に書き換えない）。
            session.OpenWorktree(existing, GitWorktreeOpenMode.Workspace);
            return;
        }
        var exists = session.BranchInfos.Any(b => !b.IsRemote && b.Name == branch);
        if (exists)
        {
            // どこにも置かれていない古いブランチは PR の今の先頭へ合わせ直す。ただし PR に無いコミットを持っていれば
            // 動かさない（置かれていなくても、そのブランチで直したコミットが reflog にしか残らなくなる）。
            if (await BranchBlockerAsync(git, branch, headHash) is { } blocked)
            {
                showError($"ブランチ {branch} を PR の先頭へ動かしませんでした", blocked);
                return;
            }
            var moved = await git.RunAsync("branch", "-f", branch, headHash);
            if (!moved.Success)
            {
                showError($"ブランチ {branch} を更新できませんでした", moved.Message);
                return;
            }
        }
        var request = new GitWorktreeAddRequest(
            exists ? GitWorktreeAddMode.ExistingBranch : GitWorktreeAddMode.NewBranch,
            session.SuggestWorktreePath(folderName), branch, exists ? null : headHash);
        // PR のワークツリーにも、リポジトリに覚えた「引き継ぐもの」を持っていく（§24.48）。
        await session.CreateWorktreeAsync(request, GitWorktreeOpenMode.Workspace, await session.LoadWorktreeCarryEntriesAsync());
    }
}
