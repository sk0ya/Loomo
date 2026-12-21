using System.IO;
using sk0ya.Loomo.Services.GitHub;

namespace sk0ya.Loomo.App.Services;

/// <summary>
/// GitHub の PR／Issue を部屋の中で扱う（§24.27）。それまでは Git ペインの見出しから
/// ブラウザで github.com を開くだけで、PR を読む・差分を見る・手元で動かす・レビューするのは部屋の外だった。
/// <list type="bullet">
/// <item>一覧はパレット（「GitHub: プルリクエスト」「GitHub: Issue」）。選ぶと、その PR でできることを並べ直す。</item>
/// <item>概要と会話は Markdown の写しとしてエディタで開く（プレビューで読める・素材として送れる）。</item>
/// <item>差分は Diff ペインの2点比較（分岐点から）＝ GitHub の「Files changed」と同じ見え方。</item>
/// <item>手元で動かすのは「チェックアウト」（今の作業ツリー）か「ワークツリーで開く」（別の部屋）。</item>
/// <item>レビュー・コメントは gh で送る。行コメントは持たない（§24.27 の非目標）。</item>
/// </list>
/// gh の認証をそのまま使い、Loomo は資格情報を預からない。gh が無ければ入れ方を出す。
/// Git ペインの添え物（ブランチの PR の印 §24.39・コミットのビルドの印 §24.93・衝突しそうなファイル §24.40）もここでつなぐ。
/// </summary>
internal sealed class GitHubFeature(
    ShellViewModel vm, GitService git, TerminalService terminal, PullRequestRoom pullRequests,
    IRoomEditors editors, IRoomPalette palette, IRoomBrowser browser, IRoomDiff diff, IRoomStatus status, IRoomWindow window,
    Func<WorkTicket, Task> startWorkOnTicket)
{
    private const string Category = "GitHub";

    /// <summary>gh の呼び出し口（ブラウザサポートの GitHub のページでも使う）。</summary>
    public GitHubCli Cli { get; } = new();

    /// <summary>Git ペインの添え物をつなぐ。gh が無ければ PR の印は引かない（入れ方は PR の一覧を開いたときに出す）。</summary>
    public void AttachToGitPane()
    {
        vm.GitSession.PullRequestSource = folder => GitHubCli.IsInstalled
            ? Cli.ListPullRequestsAsync(folder)
            : Task.FromResult<IReadOnlyList<GitHubPullRequest>>(Array.Empty<GitHubPullRequest>());
        vm.GitSession.MergedPullRequestSource = folder => GitHubCli.IsInstalled
            ? Cli.ListMergedPullRequestsAsync(folder)
            : Task.FromResult<IReadOnlyList<GitHubMergedPullRequest>>(Array.Empty<GitHubMergedPullRequest>());
        vm.GitSession.CommitBuildSource = LoadCommitBuildsAsync;
        vm.GitSession.History.BuildOpenRequested += url => _ = browser.OpenUrlAsync(url);
        vm.GitPanel.ConflictForecastOpenRequested += OpenConflictForecast;
        vm.GitSession.BranchPullRequestOpenRequested += pr =>
        {
            if (git.RootPath is { Length: > 0 } folder)
                OpenPullRequestActions(folder, pr);
        };
    }

    /// <summary>
    /// コミット一覧のビルドの印（§24.93）。GitHub のリポジトリなら gh で Actions の実行を、Azure Repos なら Work Items と同じ接続
    /// （設定の組織 URL・PAT の候補）で Pipelines のビルドを引く。どちらでもない・引けない（gh が無い・PAT が無い）なら空——
    /// 添え物なので窓も知らせも出さない。
    /// </summary>
    private async Task<IReadOnlyList<CommitBuild>> LoadCommitBuildsAsync(string folder, IReadOnlyList<GitRemoteInfo> remotes)
    {
        var ordered = remotes.OrderBy(r => string.Equals(r.Name, "origin", StringComparison.OrdinalIgnoreCase) ? 0 : 1).ToList();
        if (ordered.Any(r => GitHostingUrl.TryGetGitHubRepositoryUrl(r.Url, out _)))
            return GitHubCli.IsInstalled ? await Cli.ListRecentRunsAsync(folder) : Array.Empty<CommitBuild>();
        if (vm.WorkItems is not { } workItems)
            return Array.Empty<CommitBuild>();
        foreach (var remote in ordered)
        {
            if (!GitHostingUrl.TryGetAzureReposTarget(remote.Url, out var project, out var repository))
                continue;
            try
            {
                var connection = await workItems.ConnectAsync(CancellationToken.None);
                return await workItems.Client.GetRecentBuildsAsync(
                    connection.OrganizationUrl, new AzureDevOpsPrTarget(project, repository), connection.Auth, CancellationToken.None);
            }
            catch (Exception ex) when (ex is AzureDevOpsException or System.Net.Http.HttpRequestException or TaskCanceledException)
            {
                return Array.Empty<CommitBuild>();   // 未設定・PAT 無し・ネットワーク。黙って印を出さない
            }
        }
        return Array.Empty<CommitBuild>();
    }

    /// <summary>分岐元とぶつかりそうなファイル（§24.40）の一覧。選ぶとそのファイルを分岐元と比べる。</summary>
    private void OpenConflictForecast(GitConflictForecast forecast)
    {
        if (git.RootPath is not { Length: > 0 } root) return;
        var items = forecast.Files.Select(path => new PaletteCommand("衝突しそう", path, () =>
            diff.Show(new DiffOpenTarget.CompareBase(new GitCompareBaseSelection(GitCompareBaseKind.Branch, forecast.Target), forecast.Target)))
        {
            Target = new PaletteTarget(Path.Combine(root, path)),
            Detail = $"{forecast.Target} へマージすると衝突する（作業ツリーには触らずに確かめた）\nEnter で {forecast.Target} との差分を開く",
        }).ToList();
        palette.ShowList(items);
    }

    /// <summary>パレット「GitHub: プルリクエスト」。</summary>
    public async void OpenPullRequests()
    {
        if (Folder() is not { } folder) return;
        var loading = ShowLoading("プルリクエストを読み込んでいます…");
        IReadOnlyList<GitHubPullRequest> pulls;
        try
        {
            pulls = await Cli.ListPullRequestsAsync(folder);
        }
        catch (Exception ex) when (ex is GitHubCliException or System.Text.Json.JsonException)
        {
            Replace(loading, Failure("プルリクエストを読めませんでした", ex.Message, "pulls"));
            return;
        }

        var now = DateTimeOffset.Now;
        var items = pulls.Select(pr => new PaletteCommand(Category, $"#{pr.Number} {pr.Title}",
            () => OpenPullRequestActions(folder, pr))
        {
            Badge = GitHubMarkdown.Badge(pr) is { Length: > 0 } badge ? badge : null,
            Detail = string.Join(Environment.NewLine, new[]
            {
                $"@{pr.Author}  {pr.HeadRef} → {pr.BaseRef}{(pr.IsCrossRepository ? "（フォークから）" : "")}",
                pr.UpdatedAt is { } at ? $"更新: {RelativeAgeText.Of(now - at)}" : null,
                $"チェック: {GitHubMarkdown.ChecksLabel(pr.Checks)}",
                GitHubMarkdown.ReviewLabel(pr.ReviewDecision) is { } review ? $"レビュー: {review}" : null,
            }.Where(line => line is not null)),
        }).ToList();
        if (items.Count == 0)
            items.Add(new PaletteCommand(Category, "オープンなプルリクエストはありません", () => { }));
        items.Add(OpenOnGitHubItem("pulls", "プルリクエストを github.com で開く"));
        Replace(loading, items);
    }

    private void OpenPullRequestActions(string folder, GitHubPullRequest pr)
    {
        var title = $"#{pr.Number} {pr.Title}";
        PaletteCommand Act(string label, Action run, string? detail = null)
            => new(Category, label, run) { Detail = detail ?? title };
        palette.ShowList([
            Act("概要と会話を読む（エディタ）", () => _ = OpenPullRequestDocumentAsync(folder, pr)),
            Act("差分を見る（分岐点から）", () => _ = OpenPullRequestDiffAsync(pr),
                $"{title}\n{pr.BaseRef} から分かれたあとの変更だけ（GitHub の Files changed と同じ）"),
            Act("ワークツリーで開く（別の部屋）", () => _ = OpenPullRequestWorktreeAsync(pr),
                $"{title}\nブランチ pr/{pr.Number} を作ってワークツリーに置き、その部屋へ移る。今の作業ツリーには触らない"),
            Act("いまの作業ツリーでチェックアウト", () => _ = CheckoutPullRequestAsync(folder, pr),
                $"{title}\ngh pr checkout {pr.Number}（未コミットの変更があると gh が断る）"),
            Act("承認する…", () => _ = ReviewPullRequestAsync(folder, pr, GitHubReviewKind.Approve)),
            Act("変更を求める…", () => _ = ReviewPullRequestAsync(folder, pr, GitHubReviewKind.RequestChanges)),
            Act("コメントする…", () => _ = CommentAsync(folder, pr.Number, isIssue: false, title)),
            Act("ブラウザで開く", () => _ = browser.OpenUrlAsync(pr.Url), pr.Url),
        ]);
    }

    private async Task OpenPullRequestDocumentAsync(string folder, GitHubPullRequest pr)
    {
        try
        {
            var detail = await Cli.GetPullRequestAsync(folder, pr.Number);
            await OpenDocumentAsync($"PR-{pr.Number}.md", GitHubMarkdown.PullRequest(detail));
        }
        catch (Exception ex) when (ex is GitHubCliException or System.Text.Json.JsonException)
        {
            ShowError($"#{pr.Number} を読めませんでした", ex.Message);
        }
    }

    /// <summary>PR の先頭と基準ブランチをリモートから取り、分岐点からの2点比較を Diff ペインへ出す。
    /// PR の先頭は <c>refs/pull/N/head</c>（フォークの PR も元のリポジトリに載る）を ref を作らずに取る。</summary>
    private async Task OpenPullRequestDiffAsync(GitHubPullRequest pr)
    {
        if (await FetchPullRequestAsync(pr) is not { } fetched) return;
        pullRequests.ShowDiff(fetched, pr.BaseRef, $"#{pr.Number}");
    }

    private async Task OpenPullRequestWorktreeAsync(GitHubPullRequest pr)
    {
        if (await FetchPullRequestAsync(pr) is not { } fetched) return;
        await pullRequests.OpenWorktreeAsync($"pr/{pr.Number}", $"pr-{pr.Number}", fetched.HeadHash, ShowError);
    }

    private async Task<FetchedPullRequest?> FetchPullRequestAsync(GitHubPullRequest pr)
    {
        if (RemoteName() is not { } remote)
        {
            ShowError("GitHub のリモートが見つかりません", "git remote に github.com を指すリモートがありません。");
            return null;
        }
        return await pullRequests.FetchAsync(remote, $"refs/pull/{pr.Number}/head", $"refs/heads/{pr.BaseRef}",
            $"#{pr.Number}", ShowError);
    }

    /// <summary>github.com を指すリモート（origin を優先）。gh が選ぶリポジトリと同じ順で選ぶ。</summary>
    private string? RemoteName()
        => vm.GitSession.Remotes
            .OrderBy(remote => string.Equals(remote.Name, "origin", StringComparison.OrdinalIgnoreCase) ? 0 : 1)
            .FirstOrDefault(remote => GitHostingUrl.TryGetGitHubRepositoryUrl(remote.Url, out _))?.Name;

    private async Task CheckoutPullRequestAsync(string folder, GitHubPullRequest pr)
    {
        var result = await Cli.CheckoutAsync(folder, pr.Number);
        if (!result.Success)
            ShowError($"#{pr.Number} をチェックアウトできませんでした", result.Message);
        else
            status.Show($"#{pr.Number} をチェックアウトしました（{pr.HeadRef}）");
    }

    private async Task ReviewPullRequestAsync(string folder, GitHubPullRequest pr, GitHubReviewKind kind)
    {
        var (caption, prompt, allowEmpty) = kind switch
        {
            GitHubReviewKind.Approve => ("承認する", "承認に添えるコメント（空でもよい）:", true),
            GitHubReviewKind.RequestChanges => ("変更を求める", "何を直してほしいか:", false),
            _ => ("レビューコメント", "コメント:", false),
        };
        var body = Dialogs.Prompt(window.Window, $"#{pr.Number} {caption}", prompt, allowEmpty: allowEmpty, multiline: true);
        if (body is null) return;
        var result = await Cli.ReviewAsync(folder, pr.Number, kind, body);
        if (!result.Success)
            ShowError($"#{pr.Number} にレビューを送れませんでした", result.Message);
        else
            status.Show($"#{pr.Number} に「{caption}」を送りました");
    }

    private async Task CommentAsync(string folder, int number, bool isIssue, string title)
    {
        var body = Dialogs.Prompt(window.Window, $"{title} にコメント", "コメント（Markdown）:", multiline: true);
        if (string.IsNullOrWhiteSpace(body)) return;
        var result = await Cli.CommentAsync(folder, number, isIssue, body);
        if (!result.Success)
            ShowError($"#{number} にコメントを送れませんでした", result.Message);
        else
            status.Show($"#{number} にコメントしました");
    }

    // ── Issue ─────────────────────────────────────────────────────

    /// <summary>パレット「GitHub: Issue」。</summary>
    public async void OpenIssues()
    {
        if (Folder() is not { } folder) return;
        var loading = ShowLoading("Issue を読み込んでいます…");
        IReadOnlyList<GitHubIssue> issues;
        try
        {
            issues = await Cli.ListIssuesAsync(folder);
        }
        catch (Exception ex) when (ex is GitHubCliException or System.Text.Json.JsonException)
        {
            Replace(loading, Failure("Issue を読めませんでした", ex.Message, "issues"));
            return;
        }

        var now = DateTimeOffset.Now;
        var items = issues.Select(issue => new PaletteCommand(Category, $"#{issue.Number} {issue.Title}",
            () => OpenIssueActions(folder, issue))
        {
            Badge = issue.CommentCount > 0 ? $"💬 {issue.CommentCount}" : null,
            Detail = string.Join(Environment.NewLine, new[]
            {
                $"@{issue.Author}",
                issue.Labels.Count > 0 ? $"ラベル: {string.Join(", ", issue.Labels)}" : null,
                issue.UpdatedAt is { } at ? $"更新: {RelativeAgeText.Of(now - at)}" : null,
            }.Where(line => line is not null)),
        }).ToList();
        if (items.Count == 0)
            items.Add(new PaletteCommand(Category, "オープンな Issue はありません", () => { }));
        items.Add(OpenOnGitHubItem("issues", "Issue を github.com で開く"));
        Replace(loading, items);
    }

    private void OpenIssueActions(string folder, GitHubIssue issue)
    {
        var title = $"#{issue.Number} {issue.Title}";
        palette.ShowList([
            new(Category, "この Issue で作業を始める（ブランチ＋ワークツリー）…",
                () => _ = startWorkOnTicket(new WorkTicket(WorkTicketSource.GitHub, issue.Number, issue.Title, issue.Url)))
            {
                Detail = $"{title}{Environment.NewLine}番号入りのブランチとワークツリーを作り、部屋として開く（望めば Claude Code も起動）",
            },
            new(Category, "本文と会話を読む（エディタ）", () => _ = OpenIssueDocumentAsync(folder, issue)) { Detail = title },
            new(Category, "コメントする…", () => _ = CommentAsync(folder, issue.Number, isIssue: true, title)) { Detail = title },
            new(Category, "ブラウザで開く", () => _ = browser.OpenUrlAsync(issue.Url)) { Detail = issue.Url },
        ]);
    }

    private async Task OpenIssueDocumentAsync(string folder, GitHubIssue issue)
    {
        try
        {
            var detail = await Cli.GetIssueAsync(folder, issue.Number);
            await OpenDocumentAsync($"Issue-{issue.Number}.md", GitHubMarkdown.Issue(detail));
        }
        catch (Exception ex) when (ex is GitHubCliException or System.Text.Json.JsonException)
        {
            ShowError($"#{issue.Number} を読めませんでした", ex.Message);
        }
    }

    // ── 共通 ──────────────────────────────────────────────────────

    /// <summary>gh を動かす場所（Git の対象フォルダー）。gh が無ければ入れ方を出して null。</summary>
    private string? Folder()
    {
        if (!GitHubCli.IsInstalled)
        {
            palette.ShowList([
                new PaletteCommand(Category, "gh（GitHub CLI）をインストール（可視ターミナルで winget）", () =>
                {
                    if (!terminal.TryRunInVisibleTerminal(GitHubCli.InstallCommand))
                        ShowError("ターミナルで実行できませんでした", $"手で実行してください: {GitHubCli.InstallCommand}");
                }) { Detail = $"{GitHubCli.InstallCommand}\n入れたら一度 gh auth login でログインしてください。Loomo は gh の認証をそのまま使います。" },
                OpenOnGitHubItem("pulls", "プルリクエストを github.com で開く"),
            ]);
            return null;
        }
        if (git.RootPath is not { Length: > 0 } folder)
        {
            ShowError("フォルダーが開かれていません", "GitHub のリポジトリのフォルダーを開いてください。");
            return null;
        }
        return folder;
    }

    private IReadOnlyList<PaletteCommand> ShowLoading(string message)
    {
        IReadOnlyList<PaletteCommand> loading = [new PaletteCommand(Category, message, () => { })];
        palette.ShowList(loading);
        return loading;
    }

    /// <summary>読み込み中の一覧を結果へ差し替える。待っている間に人がパレットを閉じた・別の一覧へ移ったなら、
    /// 開き直さない（閉じたものが勝手に戻ってこないように）。</summary>
    private void Replace(IReadOnlyList<PaletteCommand> loading, IReadOnlyList<PaletteCommand> items)
    {
        if (palette.IsShowing(loading))
            palette.ShowList(items);
    }

    private List<PaletteCommand> Failure(string title, string reason, string page) =>
    [
        new PaletteCommand(Category, title, () => { }) { Detail = reason },
        new PaletteCommand(Category, "gh にログインする（可視ターミナルで gh auth login）",
            () => terminal.TryRunInVisibleTerminal("gh auth login")) { Detail = "未ログインならこれで。Loomo は gh の認証をそのまま使います。" },
        OpenOnGitHubItem(page, "github.com で開く"),
    ];

    private PaletteCommand OpenOnGitHubItem(string page, string label)
        => new(Category, label, () =>
        {
            if (vm.GitSession.GitHubRepositoryUrl is { } url)
                _ = browser.OpenUrlAsync($"{url}/{page}");
        });

    /// <summary>GitHub から読んだ Markdown をエディタで開く（ブラウザサポートの GitHub のページでも使う）。</summary>
    public Task OpenDocumentAsync(string fileName, string markdown)
        => editors.OpenCopyAsync(fileName, markdown);   // 読むための写し：保存しても GitHub へは戻さない（コメントは別の操作で送る）

    /// <summary>gh の失敗を理由つきで見せる（ブラウザサポートの GitHub のページでも使う）。</summary>
    public void ShowError(string title, string reason)
        => Dialogs.Message(window.Window, string.IsNullOrWhiteSpace(reason) ? title : $"{title}\n\n{reason.Trim()}",
            "GitHub", MessageBoxButton.OK, MessageBoxImage.Warning);
}
