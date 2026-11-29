namespace sk0ya.Loomo.App.Services;

/// <summary>
/// Azure DevOps（Azure Repos）の PR を部屋の中で読む（§24.27.1）。GitHub（§24.27・<see cref="GitHubFeature"/>）と同じ形——
/// 一覧から選ぶと、その PR でできること（概要と会話を読む・分岐点からの差分・ワークツリーで開く・ブラウザ）を並べる。
/// <para><b>読むだけ</b>。承認（vote）・コメントは持たない——共有の PAT で Azure DevOps へ書き込む口になるので、
/// それはブラウザで行う。接続（設定・PAT の候補）は Work Items ペインと同じもの（<see cref="WorkItemsViewModel.ConnectAsync"/>）。</para>
/// </summary>
internal sealed class AzurePullRequestsFeature(
    ShellViewModel vm, GitService git, EditorService editor, PullRequestRoom pullRequests,
    IRoomPalette palette, IRoomBrowser browser, IRoomPanes panes, IRoomWindow window)
{
    private const string Category = "Azure DevOps";

    /// <summary>Work Items ペインの行から PR を選べるようにする。</summary>
    public void AttachToWorkItems()
    {
        if (vm.WorkItems is { } workItems)
            workItems.PullRequestActionsRequested += pull => OpenActions(pull);
    }

    /// <summary>パレット「Azure DevOps: プルリクエスト」：自分の PR とレビューを頼まれている PR。</summary>
    public async void OpenPullRequests()
    {
        if (vm.WorkItems is not { } workItems) return;
        IReadOnlyList<PaletteCommand> loading = [new PaletteCommand(Category, "プルリクエストを読み込んでいます…", () => { })];
        palette.ShowList(loading);
        List<PaletteCommand> items;
        try
        {
            var connection = await workItems.ConnectAsync(CancellationToken.None);
            var client = workItems.Client;
            var mine = client.GetMyPullRequestsAsync(connection.OrganizationUrl, connection.Targets, connection.Auth, CancellationToken.None);
            var review = client.GetPullRequestsToReviewAsync(connection.OrganizationUrl, connection.Targets, connection.Auth, CancellationToken.None);
            var mineList = await mine;
            var mineKeys = mineList.Select(Key).ToHashSet();
            items = mineList.Select(pull => Item(pull, "自分"))
                .Concat((await review).Where(pull => !mineKeys.Contains(Key(pull))).Select(pull => Item(pull, "レビュー依頼")))
                .ToList();
            if (items.Count == 0)
                items.Add(new PaletteCommand(Category, "自分の PR・レビューを頼まれている PR はありません", () => { })
                {
                    Detail = string.Join(Environment.NewLine, connection.Targets.Select(t => $"{t.Project} / {t.Repository}")),
                });
        }
        catch (Exception ex) when (ex is AzureDevOpsException or System.Net.Http.HttpRequestException or TaskCanceledException)
        {
            items = [new PaletteCommand(Category, "プルリクエストを読めませんでした", () => { }) { Detail = ex.Message }];
        }
        if (palette.IsShowing(loading))
            palette.ShowList(items);

        static (string, string, int) Key(AzureDevOpsPullRequest pull) => (pull.Project, pull.Repository, pull.Id);
    }

    private PaletteCommand Item(AzureDevOpsPullRequest pull, string role)
    {
        var now = DateTimeOffset.Now;
        return new PaletteCommand(Category, $"PR {pull.Id} {pull.Title}", () => OpenActions(pull))
        {
            Badge = pull.IsDraft ? $"{role} 下書き" : role,
            Detail = string.Join(Environment.NewLine, new[]
            {
                $"{pull.Project} / {pull.Repository}",
                pull.Author.Length > 0 ? $"作成者: {pull.Author}" : null,
                pull.SourceBranch.Length > 0 ? $"{pull.SourceBranch} → {pull.TargetBranch}" : null,
                pull.CreatedAt is { } at ? $"作成: {RelativeAgeText.Of(now - at)}" : null,
                pull.LinkedWorkItemIds.Count > 0 ? $"Work Item: {string.Join(" ", pull.LinkedWorkItemIds.Select(id => $"AB#{id}"))}" : null,
            }.Where(line => line is not null)),
        };
    }

    private void OpenActions(AzureDevOpsPullRequest pull)
    {
        var title = $"PR {pull.Id} {pull.Title}";
        PaletteCommand Act(string label, Action run, string? detail = null)
            => new(Category, label, run) { Detail = detail ?? title };
        palette.ShowList([
            Act("概要と会話を読む（エディタ）", () => _ = OpenDocumentAsync(pull)),
            Act("差分を見る（分岐点から）", () => _ = OpenDiffAsync(pull),
                $"{title}\n{pull.TargetBranch} から分かれたあとの変更だけ（Azure Repos の「ファイル」と同じ）"),
            Act("ワークツリーで開く（別の部屋）", () => _ = OpenWorktreeAsync(pull),
                $"{title}\nブランチ pr/{pull.Id} を作ってワークツリーに置き、その部屋へ移る。今の作業ツリーには触らない"),
            Act("ブラウザで開く（承認・コメントはこちら）", () => _ = browser.OpenUrlAsync(pull.WebUrl, title), pull.WebUrl),
        ]);
    }

    private async Task OpenDocumentAsync(AzureDevOpsPullRequest pull)
    {
        if (vm.WorkItems is not { } workItems) return;
        try
        {
            var connection = await workItems.ConnectAsync(CancellationToken.None);
            var detail = await workItems.Client.GetPullRequestDetailAsync(connection.OrganizationUrl,
                new AzureDevOpsPrTarget(pull.Project, pull.Repository), pull.Id, connection.Auth, CancellationToken.None);
            panes.EnsureVisible(PaneKind.Editor);
            await editor.OpenDocumentAsync(new EditorDocument
            {
                FileName = $"PR-{detail.Summary.Id}.md",
                Content = AzureDevOpsPullRequestJson.Markdown(detail),
                OnSaved = _ => { },   // 読むための写し：保存しても Azure DevOps へは戻さない
            });
        }
        catch (Exception ex) when (ex is AzureDevOpsException or System.Net.Http.HttpRequestException or TaskCanceledException)
        {
            ShowError($"PR {pull.Id} を読めませんでした", ex.Message);
        }
    }

    /// <summary>分岐点からの差分を Diff ペインへ（ブラウザサポートの Azure DevOps の PR ページでも使う）。</summary>
    public async Task OpenDiffAsync(AzureDevOpsPullRequest pull)
    {
        // 差分は Diff ペインが Git の対象のリポジトリで読むだけなので、別のリポジトリのクローンでも対象を切り替えて出せる（§40）。
        if (await FetchAsync(pull, allowOtherRepository: true) is { } fetched)
            pullRequests.ShowDiff(fetched, pull.TargetBranch, $"PR {pull.Id}");
    }

    private async Task OpenWorktreeAsync(AzureDevOpsPullRequest pull)
    {
        if (await FetchAsync(pull) is { } fetched)
            await pullRequests.OpenWorktreeAsync($"pr/{pull.Id}", $"pr-{pull.Id}", fetched.HeadHash, ShowError);
    }

    /// <summary>元のブランチと入れ先のブランチを、その PR のリポジトリを指すリモートから取る。Azure Repos の PR は
    /// 同じリポジトリのブランチ同士なので、<c>refs/heads/…</c> をそのまま取ればよい（一覧に元のブランチ名が無い
    /// 古い応答は、ブラウザへ誘う）。
    /// <para><paramref name="allowOtherRepository"/> なら、いまの Git の対象に無くても<b>ワークスペースの全リポジトリ</b>から
    /// クローンを探し、見つかればそれを Git の対象にしてから取る（§40）。ワークツリーは Git パネルの一覧（選んでいる
    /// リポジトリの読み込み済みの状態）の上で作るので、切り替え直後の読み込み前に動かさないよう許さない。</para></summary>
    private async Task<FetchedPullRequest?> FetchAsync(AzureDevOpsPullRequest pull, bool allowOtherRepository = false)
    {
        if (pull.SourceRefName.Length == 0 || pull.TargetRefName.Length == 0)
        {
            ShowError($"PR {pull.Id} のブランチが分かりません", "ブラウザで開いて確かめてください。");
            return null;
        }
        var remoteName = PullRequestRoom.PreferOrigin(vm.GitSession.Remotes)
            .FirstOrDefault(r => AzureDevOpsPullRequestJson.RemoteMatches(r.Url, pull.Project, pull.Repository))?.Name;
        if (remoteName is null && allowOtherRepository
            && await pullRequests.FindRepositoryByRemoteAsync(url => AzureDevOpsPullRequestJson.RemoteMatches(url, pull.Project, pull.Repository)) is { } clone)
        {
            git.SetActiveRoot(clone.Root);
            remoteName = clone.Remote;
        }
        if (remoteName is null)
        {
            ShowError($"PR {pull.Id} のリポジトリが見つかりません",
                allowOtherRepository
                    ? $"ワークスペースに {pull.Project} / {pull.Repository} を指すリモートを持つリポジトリがありません。そのリポジトリのフォルダーを開いてください。"
                    : $"いまの Git の対象に {pull.Project} / {pull.Repository} を指すリモートがありません。そのリポジトリのフォルダーを開いてください。");
            return null;
        }
        return await pullRequests.FetchAsync(remoteName, pull.SourceRefName, pull.TargetRefName, $"PR {pull.Id}", ShowError);
    }

    private void ShowError(string title, string reason)
        => Dialogs.Message(window.Window, string.IsNullOrWhiteSpace(reason) ? title : $"{title}\n\n{reason.Trim()}",
            "Azure DevOps", MessageBoxButton.OK, MessageBoxImage.Warning);
}
