using Microsoft.Web.WebView2.Core;
using System.Text.Json;
using System.Windows.Threading;
using sk0ya.Loomo.Services.GitHub;
using sk0ya.Loomo.Services.Browser;
using System.IO;
using sk0ya.Loomo.App.ViewModels;

namespace sk0ya.Loomo.App.Services;

/// <summary>
/// ブラウザサポート（Browser ペインの右側、§41）。前に出ているブラウザのタブのページを追従元にして、そのサイトに合った道具（<see cref="BrowserSupportCatalog"/>）と、
/// ページから読み出した行の節を出す。道具は<b>ページを部屋の中へつなぐ</b>もの——PR の指摘を手元の行で、ファイルを手元のクローンのその行で、
/// CI のエラーを手元のファイルで、PR・Issue を Claude Code へ。引き直しは合図をまとめて 1 回にし、<b>右側が見えていないときは何もしない</b>
/// （見えた瞬間に追いつく。§39.2 と同じ）。
/// <para>サイトごとの中身（Azure DevOps・GitHub・CI・パッケージ）・PR の未解決の指摘（§42）・ページの指摘スレッドの右クリック（手元で開く）もここ。
/// 部屋には窓口（<c>IRoom*</c>）からだけ触れる。</para>
/// </summary>
internal sealed partial class BrowserSupportFeature
{
    private readonly BrowserSupportViewModel _browserSupport;
    private readonly FrameworkElement pane;
    private readonly ShellViewModel _vm;
    private readonly IWorkspaceService _workspace;
    private readonly sk0ya.Loomo.Services.GitService _git;
    private readonly TerminalService _terminal;
    private readonly PaneActivityTracker _paneActivity;
    private readonly ClaudeInputSender claudeInput;
    private readonly PullRequestRoom pullRequests;
    private readonly TerminalStatusBoard terminalStatus;
    private readonly AzurePullRequestsFeature azurePullRequests;
    private readonly GitHubFeature gitHub;
    private readonly IRoomWindow window;
    private readonly IRoomEditors editors;
    private readonly IRoomTerminals terminals;
    private readonly IRoomPanes panes;
    private readonly IRoomBrowser browser;
    private readonly IRoomWorkspace room;

    /// <summary>ローカルのページ（localhost・Loomo のファイル・ワークスペースのファイル）か。エラーの印を出すのはこれだけ（§45.5 と同じ線）。</summary>
    public bool IsLocalPage(string? url) => BrowserConsoleLog.IsLocalPage(url, _workspace.Folders);

    public BrowserSupportFeature(BrowserSupportViewModel model, FrameworkElement pane, ShellViewModel vm, IWorkspaceService workspace,
        sk0ya.Loomo.Services.GitService git, TerminalService terminal, PaneActivityTracker paneActivity, ClaudeInputSender claudeInput,
        PullRequestRoom pullRequests, TerminalStatusBoard terminalStatus, AzurePullRequestsFeature azurePullRequests, GitHubFeature gitHub,
        IRoomWindow window, IRoomEditors editors, IRoomTerminals terminals, IRoomPanes panes,
        IRoomBrowser browser, IRoomWorkspace room)
    {
        _browserSupport = model;
        this.pane = pane;
        _vm = vm;
        _workspace = workspace;
        _git = git;
        _terminal = terminal;
        _paneActivity = paneActivity;
        this.claudeInput = claudeInput;
        this.pullRequests = pullRequests;
        this.terminalStatus = terminalStatus;
        this.azurePullRequests = azurePullRequests;
        this.gitHub = gitHub;
        this.window = window;
        this.editors = editors;
        this.terminals = terminals;
        this.panes = panes;
        this.browser = browser;
        this.room = room;
    }

    private Dispatcher Dispatcher => window.Window.Dispatcher;
    private IEnumerable<TerminalTab> _terminalTabs => terminals.AllTabs;
    private EditorTab? _activeEditorTab => editors.ActiveTab;
    private BrowserTab? _activeBrowserTab => browser.ActiveTab;
    private ClaudeInputSender ClaudeInput => claudeInput;
    private PullRequestRoom PullRequests => pullRequests;
    private Task OpenPathInEditorAsync(string path, int line, int column, bool alignTop = false) => editors.OpenAtAsync(path, line, column, alignTop);
    private void EnsurePaneVisibleOrSwapTopLeft(PaneKind kind) => panes.EnsureVisible(kind);
    private void FocusPane(PaneKind kind) => panes.Focus(kind);
    private void GoToTerminalTab(Guid tabId) => terminals.GoTo(tabId);
    private TerminalStatusBoard TerminalStatus => terminalStatus;
    private AzurePullRequestsFeature AzurePullRequests => azurePullRequests;
    private GitHubFeature GitHub => gitHub;
    private int? TerminalShellProcessId(Guid tabId) => terminals.ShellProcessId(tabId);
    private void SelectGitRepository(string root) => _git.SetActiveRoot(root);
    private void SetPaneVisible(PaneKind kind, bool visible) { if (visible) panes.Show(kind); else panes.Hide(kind); }
    private Task<(AzureDevOpsWorkItemClient Client, System.Net.Http.Headers.AuthenticationHeaderValue Auth)?> ConnectAzureForCommentsAsync(CancellationToken ct)
        => AzureCommentConnection.ConnectAsync(_vm.WorkItems, ct);

    /// <summary>ページの中身（PR・Issue・CI のログ）を Claude Code へ渡す。知らせはブラウザサポートの欄に出す。</summary>
    private Task HandToClaudeAsync(string fileName, string markdown, Action<string>? report = null)
        => claudeInput.HandTextAsync(fileName, markdown, report ?? ReportNotice);

    /// <summary>うまくいかなかった理由・進み具合を知らせる。面が隠れていれば、その欄に書いても誰も見ないのでトーストで。</summary>
    private void ReportNotice(string message) {
        if (pane.IsVisible)
            _browserSupport.ReportStatus(message);
        else if (message.Length > 0)
            ToastService.Info(message);
    }

    /// <summary>ブラウザサポートの中身（DataContext）。</summary>
    public BrowserSupportViewModel Model => _browserSupport;

    private bool _browserSupportRefreshQueued;
    /// <summary>いま見せているページの手元のクローンのリモート名（コミット・PR を取ってくるとき）。</summary>
    private string? _browserSupportRemote;

    private const int SectionOrigin = 0, SectionReview = 5, SectionProblems = 10, SectionUsages = 30, SectionOtherProjects = 40,
        SectionPort = 50;

    public void Start() {
        _browserSupport.ActionRequested += action => _ = RunBrowserSupportActionAsync(action);
        _vm.Browser.CurrentPageChanged += (_, _) => RequestBrowserSupportRefresh();
        // 題は読み込みが終わる頃に確定する（普通のページの見出し）。
        _vm.Browser.PropertyChanged += (_, e) => {
            if (e.PropertyName == nameof(BrowserViewModel.IsLoading) && !_vm.Browser.IsLoading)
                RequestBrowserSupportRefresh();
        };
        // フォルダーの出し入れでクローンの有無・パッケージの使われ方が変わる：同じページでも作り直す。
        _workspace.FoldersChanged += (_, _) => Dispatcher.BeginInvoke(() => RequestBrowserSupportRefresh(force: true));
        pane.IsVisibleChanged += (_, e) => {
            if (e.NewValue is true)
                RequestBrowserSupportRefresh();
        };
    }

    public void RequestBrowserSupportRefresh() => RequestBrowserSupportRefresh(force: false);

    /// <summary>Claude Code が動いているタブがあるか（「Claude Code へ渡す」を出すか）。ページの引き直しのほか、タブのタイトルの印が
    /// 変わったとき（起きた・終わった）とタブを閉じたときにも呼ぶ——ページを移るまで古いままにしない。</summary>
    public void UpdateBrowserSupportClaude() {
        var available = ClaudeInput.ClaudeTab() is not null;
        _browserSupport.SetClaudeAvailable(available);
        // 問題・テスト・Git・Diff の右クリックの「Claude Code へ渡す」も同じ合図で出し入れする（§24.112）。
        ClaudeHandoff.Instance.IsAvailable = available;
    }

    public void RequestBrowserSupportRefresh(bool force) {
        if (force)
            _browserSupport.Forget();
        if (_browserSupportRefreshQueued || !pane.IsVisible)
            return;
        _browserSupportRefreshQueued = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, RefreshBrowserSupport);
    }

    private void RefreshBrowserSupport() {
        _browserSupportRefreshQueued = false;
        var url = _vm.Browser.CurrentUrl;
        var page = BrowserSupportCatalog.Describe(url);
        if (page is { IsGeneric: true, Heading.Length: 0 } generic && _vm.Browser.CurrentTitle is { Length: > 0 } title)
            page = generic with { Heading = title, Detail = generic.Site, Site = "このページ" };
        UpdateBrowserSupportClaude();
        if (!_browserSupport.Show(page, url)) {
            // 同じページでも別のタブかもしれない（調べ始めた場所はタブのもの）。
            if (_browserSupport.Page is { } current)
                ShowBrowserSupportOrigin(current);
            return;
        }
        if (page is null)
            return;
        ShowBrowserSupportOrigin(page);
        _browserSupportRemote = null;
        if (page.HasRepository)
            _ = FindBrowserSupportCloneAsync(page);
        else if (page.AzureDevOps is { Kind: AzureDevOpsWebPageKind.Build })
            _ = LoadAzureBuildFailuresAsync(page);
        if (page.Package is { } package)
            _ = LoadPackageUsagesAsync(page, package);
        if (page.LocalPort > 0)
            _ = LoadLocalPortOwnersAsync(page);
    }

    /// <summary>ページのリポジトリの手元のクローンを探す（§41.3.1）。見つかったあとに要る節（Actions の失敗）もここから読む。</summary>
    private async Task FindBrowserSupportCloneAsync(BrowserSupportPage page) {
        var (label, matches) = page.GitHub is { } github
            ? (github.Slug, (Func<string, bool>)(url => GitHostingUrl.TryGetGitHubRepositoryUrl(url, out var repo)
                && string.Equals(repo, github.RepositoryUrl, StringComparison.OrdinalIgnoreCase)))
            : ($"{page.AzureDevOps!.Project} / {page.AzureDevOps.Repository}",
                url => AzureDevOpsPullRequestJson.RemoteMatches(url, page.AzureDevOps.Project, page.AzureDevOps.Repository));
        (string Root, string Remote)? clone;
        try {
            clone = await PullRequests.FindRepositoryByRemoteAsync(matches);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException) {
            _browserSupport.SetRepository(page, null, $"手元のクローンを探せませんでした: {ex.Message}");
            return;
        }
        if (!ReferenceEquals(_browserSupport.Page, page))
            return;
        _browserSupportRemote = clone?.Remote;
        _browserSupport.SetRepository(page, clone?.Root, clone is { } found
            ? $"手元のクローン: {CloneDisplayName(found.Root)} · リモート {found.Remote}"
            : $"ワークスペースに {label} のクローンがありません。差分・ファイルを開くには、そのリポジトリのフォルダーを開いてください。");
        if (page.GitHub is { Kind: GitHubWebPageKind.ActionsRun })
            _ = LoadGitHubRunFailuresAsync(page);
        if (page.AzureDevOps is { Kind: AzureDevOpsWebPageKind.PullRequest } && clone is { } local)
            _ = LoadPullRequestReviewAsync(page, local.Root, local.Remote);
    }

    /// <summary>クローンの呼び名。ワークスペースのフォルダーそのものだと表示パスは空になる（フォルダーが1つのとき）ので、フォルダー名にする。</summary>
    private string CloneDisplayName(string root) {
        var display = _workspace.ToDisplayPath(root);
        return display.Length > 0 ? display : Path.GetFileName(root.TrimEnd('\\', '/'));
    }

    private async Task RunBrowserSupportActionAsync(BrowserSupportAction action) {
        if (_browserSupport.Page is not { } page)
            return;
        var root = _browserSupport.RepositoryRoot;
        switch (action.Kind) {
            case BrowserSupportActionKind.OpenSourceFile when page.LocalFilePath is { } path:
                EnsurePaneVisibleOrSwapTopLeft(PaneKind.Editor);
                await OpenPathInEditorAsync(path, 0, 0);
                return;
        }
        if (page.AzureDevOps is { } ado)
            await RunAzureDevOpsSupportAsync(action.Kind, page, ado, root);
        else if (page.GitHub is { } github)
            await RunGitHubSupportAsync(action.Kind, page, github, root);
    }

    private async Task OpenCodeBlockInEditorAsync(BrowserCodeBlock block) {
        // ページからの写し：どこにも書き戻さない
        await editors.OpenCopyAsync("snippet" + BrowserPageCode.ExtensionFor(block.Language),
            block.Text.Replace("\r\n", "\n").Replace("\n", Environment.NewLine));
    }

    // ── どのページでも：調べ始めた場所（§41.12） ───────────────────────

    /// <summary>前面のブラウザのタブの調べ始めた場所。ファイルが消えた・ターミナルのタブを閉じたなら無いものとする。</summary>
    private BrowserSearchOrigin? CurrentSearchOrigin => SearchOriginOf(_activeBrowserTab);

    /// <summary>そのタブの調べ始めた場所（右クリックされたタブは前面のタブとは限らない）。</summary>
    private BrowserSearchOrigin? SearchOriginOf(BrowserTab? tab) => tab?.SearchOrigin switch {
        BrowserSearchOrigin.Editor e when File.Exists(e.FilePath) => e,
        BrowserSearchOrigin.Terminal t when _terminalTabs.Any(tab => tab.Id == t.TabId) => t,
        _ => null,
    };

    /// <summary>節「調べ始めた場所」：右クリック「ブラウザへ送る」で来たタブなら、その場所と「戻る」。
    /// タブの中でリンクを辿っても・子のタブへ移っても出続ける。</summary>
    private void ShowBrowserSupportOrigin(BrowserSupportPage page) {
        if (CurrentSearchOrigin is not { } origin) {
            _browserSupport.RemoveSection(page, "origin");
            return;
        }
        // 見出しはファイル名:行だけ（ワークスペースの外のファイルだと表示パスが何行にも折り返す）。場所は押す前にツールチップで。
        var (title, tip) = origin switch {
            BrowserSearchOrigin.Editor e => ($"{Path.GetFileName(e.FilePath)}:{e.Line + 1}", $"エディタのその行へ戻る（{_workspace.ToDisplayPath(e.FilePath)}）"),
            BrowserSearchOrigin.Terminal t => ($"ターミナル「{TerminalStatus.Title(t.TabId) ?? "Terminal"}」", "そのターミナルのタブへ戻る"),
            _ => ("", ""),
        };
        var row = new BrowserSupportRow(title, $"「{origin.QueryPreview}」を調べています",
            [new BrowserSupportButton("戻る", () => _ = ReturnToSearchOriginAsync(origin), tip)],
            origin is BrowserSearchOrigin.Editor ? BrowserSupportRowLook.Path : BrowserSupportRowLook.Text);
        _browserSupport.SetSection(page, "origin", "調べ始めた場所", SectionOrigin, [row], emphasis: true);
    }

    private async Task ReturnToSearchOriginAsync(BrowserSearchOrigin origin) {
        switch (origin) {
            case BrowserSearchOrigin.Editor e:
                EnsurePaneVisibleOrSwapTopLeft(PaneKind.Editor);
                await OpenPathInEditorAsync(e.FilePath, e.Line + 1, e.Column + 1);
                FocusPane(PaneKind.Editor);
                break;
            case BrowserSearchOrigin.Terminal t:
                GoToTerminalTab(t.TabId);
                break;
        }
    }

    /// <summary>ページのコードを、調べ始めた所の下の行へ差し込む（1 回の取り消せる編集）。続けて貼ったものは前に貼ったものの
    /// 下へ並ぶよう、タブの出所の「最後の行」を貼った末尾へ進める（戻る先の行は変えない）。</summary>
    private async Task PasteCodeAtSearchOriginAsync(BrowserTab browserTab, BrowserCodeBlock block) {
        if (SearchOriginOf(browserTab) is not BrowserSearchOrigin.Editor origin) {
            ToastService.Info("調べ始めたファイルが見つかりません");
            return;
        }
        EnsurePaneVisibleOrSwapTopLeft(PaneKind.Editor);
        await OpenPathInEditorAsync(origin.FilePath, 0, 0);
        if (_activeEditorTab is not { IsRealized: true } tab
            || !string.Equals(tab.PeekFilePath, origin.FilePath, StringComparison.OrdinalIgnoreCase)) {
            ToastService.Info("調べ始めたファイルを開けませんでした");
            return;
        }
        var paste = BrowserSearchOrigin.PasteBelow(tab.Control.Text, origin.EndLine, block.Text);
        var at = new LspPosition(paste.Line, paste.Column);
        if (!tab.Control.TryApplyLspTextEdits([new LspTextEdit(new LspRange(at, at), paste.Text)], expectedVersion: null, out var error)) {
            ToastService.Info($"貼れませんでした: {error}");
            return;
        }
        browserTab.SearchOrigin = origin with { EndLine = paste.LastInsertedLine };
        // 貼ったところを選んで見せる（調べたときの選択——ビジュアルモードのまま——もこれで置き換わる）。
        tab.Control.SelectRange(paste.FirstInsertedLine, 0, paste.LastInsertedLine, int.MaxValue);
        FocusPane(PaneKind.Editor);
    }

    /// <summary>コマンドを調べ始めたターミナルのタブへ入れる（Enter は押さない）。前面で何か動いているタブには打たない
    /// ——Claude Code が居れば頼みごととして送られてしまう（§38）。</summary>
    private void SendCodeToSearchOriginTerminal(BrowserSearchOrigin.Terminal origin, BrowserCodeBlock block) {
        var command = BrowserPageCode.AsCommand(block.Text);
        if (RecentTerminalCommands.IsMultiline(command)) {
            terminals.SendToPrompt(command);   // 複数行はプロンプトへ打たず、エディタの新しいタブで開く
            return;
        }
        if (_terminalTabs.FirstOrDefault(t => t.Id == origin.TabId) is not { } tab)
            return;
        if (_paneActivity.IsTerminalBusy(tab.Id)) {
            ToastService.Info("そのタブは何かを動かしているので入れませんでした");
            return;
        }
        GoToTerminalTab(tab.Id);
        tab.View.SendTerminalInput(command);
    }

    // ── localhost：このポートを動かしているターミナル ──────────────────

    /// <summary>ページのポートで待ち受けているプロセスを引き、それがどのターミナルのタブの子孫かを見る
    /// （§39.4.2 の Claude のセッション探しと同じ「シェルの PID の子孫」）。</summary>
    private async Task LoadLocalPortOwnersAsync(BrowserSupportPage page) {
        var shells = _terminalTabs
            .Select(tab => (tab.Id, Shell: TerminalShellProcessId(tab.Id), Title: TerminalStatus.Title(tab.Id) ?? "Terminal"))
            .Where(t => t.Shell is > 0)
            .ToList();
        _browserSupport.SetSection(page, "port", $"ポート {page.LocalPort} を開いているもの", SectionPort, [], "調べています…");
        List<(int Pid, string Name, (Guid Id, int? Shell, string Title)? Tab)> owners;
        try {
            owners = await Task.Run(() => {
                var processes = sk0ya.Loomo.Services.ClaudeCode.ClaudeLiveSessions.SnapshotParents();
                return ListeningPorts.OwnersOf(page.LocalPort).Select(pid => {
                    var name = processes.TryGetValue(pid, out var info) ? info.Name : "?";
                    var tab = shells.FirstOrDefault(t => t.Shell == pid
                        || sk0ya.Loomo.Services.ClaudeCode.ClaudeLiveSessions.IsDescendantOf(pid, t.Shell!.Value, processes));
                    return (pid, name, tab.Shell is null ? ((Guid, int?, string)?)null : tab);
                }).ToList();
            });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) {
            _browserSupport.SetSection(page, "port", $"ポート {page.LocalPort} を開いているもの", SectionPort, [], $"調べられませんでした: {ex.Message}");
            return;
        }
        var rows = owners.Select(owner => new BrowserSupportRow(
            $"{owner.Name}（PID {owner.Pid}）",
            owner.Tab is { } tab ? $"ターミナル「{tab.Title}」で動いています" : "Loomo のターミナルの外で動いています",
            owner.Tab is { } target ? [new BrowserSupportButton("このタブへ", () => GoToTerminalTab(target.Id))] : [])).ToList();
        _browserSupport.SetSection(page, "port", $"ポート {page.LocalPort} を開いているもの", SectionPort, rows,
            count: rows.Count > 0 ? rows.Count : null, note: rows.Count == 0 ? "このポートで待ち受けているプロセスはありません（サーバーが止まっている）。" : "");
    }

    // ── Azure DevOps ───────────────────────────────────────────────

    private async Task RunAzureDevOpsSupportAsync(BrowserSupportActionKind kind, BrowserSupportPage page, AzureDevOpsWebPage ado, string? root) {
        switch (kind) {
            case BrowserSupportActionKind.PullRequestDiff when root is not null:
                // クローン探しはパレットからの差分と同じ（いまの対象→全リポジトリ。見つかればそれを Git の対象にして取る）。
                if (await ReadBrowserSupportPullRequestAsync(ado) is { } diffDetail)
                    await AzurePullRequests.OpenDiffAsync(diffDetail.Summary);
                break;
            case BrowserSupportActionKind.PullRequestToClaude:
                if (await ReadBrowserSupportPullRequestAsync(ado) is { } detail)
                    await HandToClaudeAsync($"{ado.Project}-{ado.Repository}-PR-{detail.Summary.Id}.md", AzureDevOpsPullRequestJson.Markdown(detail));
                break;
            case BrowserSupportActionKind.OpenLocalFile when root is not null:
                await OpenBrowserSupportLocalFileAsync(AzureDevOpsWebUrl.LocalPath(root, ado.FilePath), ado.FilePath, ado.Line, ado.VersionBranch);
                break;
        }
    }

    /// <summary>ページの PR を読む（読むだけ。§24.27.1 と同じ接続）。照会先の組織はページの URL のもの——
    /// 設定の組織とは別の組織の PR を見ていることもある。</summary>
    private async Task<AzureDevOpsPullRequestDetail?> ReadBrowserSupportPullRequestAsync(AzureDevOpsWebPage ado) {
        if (_vm.WorkItems is not { } workItems)
            return null;
        try {
            var connection = await workItems.ConnectAsync(CancellationToken.None);
            return await workItems.Client.GetPullRequestDetailAsync(ado.OrganizationUrl,
                new AzureDevOpsPrTarget(ado.Project, ado.Repository), ado.PullRequestId, connection.Auth, CancellationToken.None);
        }
        catch (Exception ex) when (ex is AzureDevOpsException or System.Net.Http.HttpRequestException or TaskCanceledException) {
            ReportNotice($"PR {ado.PullRequestId} を読めませんでした: {ex.Message}");
            return null;
        }
    }

    /// <summary>パイプラインの実行の失敗（§41.5）：失敗した段と、そのエラーの場所。場所は issue に書かれていればそれ、
    /// 無ければ失敗した段のログ（先頭の 5 本まで）から拾い、ワークスペースのどれかのクローンのファイルへ直す。</summary>
    private async Task LoadAzureBuildFailuresAsync(BrowserSupportPage page) {
        var ado = page.AzureDevOps!;
        _browserSupport.SetSection(page, "problems", "エラー", SectionProblems, [], "失敗した段を読んでいます…");
        if (_vm.WorkItems is not { } workItems)
            return;
        IReadOnlyList<AzureDevOpsBuildStep> steps;
        var logs = new List<(AzureDevOpsBuildStep Step, string Text)>();
        try {
            var connection = await workItems.ConnectAsync(CancellationToken.None);
            steps = await workItems.Client.GetBuildFailuresAsync(ado.OrganizationUrl, ado.Project, ado.BuildId, connection.Auth, CancellationToken.None);
            foreach (var step in steps.Where(s => s.Failed && s.LogId > 0 && s.RecordType == "Task").Take(5))
                logs.Add((step, await workItems.Client.GetBuildLogAsync(ado.OrganizationUrl, ado.Project, ado.BuildId, step.LogId,
                    connection.Auth, CancellationToken.None)));
        }
        catch (Exception ex) when (ex is AzureDevOpsException or System.Net.Http.HttpRequestException or TaskCanceledException) {
            _browserSupport.SetSection(page, "problems", "エラー", SectionProblems, [], $"読めませんでした: {ex.Message}");
            return;
        }
        if (!ReferenceEquals(_browserSupport.Page, page))
            return;

        var problems = steps.SelectMany(s => s.Issues)
            .Select(issue => issue.SourcePath is { } path
                ? new CiLogProblem(path, issue.Line, issue.Column, issue.Type, issue.Message)
                : CiLogProblems.TryParseLine(issue.Message) ?? new CiLogProblem("", 0, 0, issue.Type, issue.Message))
            .Concat(logs.SelectMany(l => CiLogProblems.Extract(l.Text)))
            .DistinctBy(p => (p.Path, p.Line, p.Column, p.Message))
            .ToList();
        await ShowCiProblemsAsync(page, problems, root: null);
    }

    // ── GitHub ─────────────────────────────────────────────────────

    private async Task RunGitHubSupportAsync(BrowserSupportActionKind kind, BrowserSupportPage page, GitHubWebPage github, string? root) {
        if (kind is BrowserSupportActionKind.PullRequestDiff or BrowserSupportActionKind.PullRequestToClaude
                or BrowserSupportActionKind.IssueToClaude
            && !GitHubCli.IsInstalled) {
            ReportNotice($"gh（GitHub CLI）が要ります。ターミナルで {GitHubCli.InstallCommand} を実行し、gh auth login でログインしてください。");
            return;
        }
        var folder = GhFolder(root);
        try {
            switch (kind) {
                case BrowserSupportActionKind.PullRequestDiff when root is not null && _browserSupportRemote is { } remote: {
                    var detail = await GitHub.Cli.GetPullRequestAsync(folder, github.Number, github.Slug);
                    // クローンは分かっているので Git の対象にしてから取る（PR の取得・Diff ペインはその対象で動く）。
                    SelectGitRepository(root);
                    if (await PullRequests.FetchAsync(remote, $"refs/pull/{github.Number}/head", $"refs/heads/{detail.Summary.BaseRef}",
                            $"#{github.Number}", GitHub.ShowError) is { } fetched)
                        PullRequests.ShowDiff(fetched, detail.Summary.BaseRef, $"#{github.Number}");
                    break;
                }
                case BrowserSupportActionKind.PullRequestToClaude:
                    await HandToClaudeAsync($"{github.Slug}-PR-{github.Number}.md",
                        GitHubMarkdown.PullRequest(await GitHub.Cli.GetPullRequestAsync(folder, github.Number, github.Slug)));
                    break;
                case BrowserSupportActionKind.IssueToClaude:
                    await HandToClaudeAsync($"{github.Slug}-Issue-{github.Number}.md",
                        GitHubMarkdown.Issue(await GitHub.Cli.GetIssueAsync(folder, github.Number, github.Slug)));
                    break;
                case BrowserSupportActionKind.OpenLocalFile when root is not null:
                    await OpenBrowserSupportLocalFileAsync(GitHubWebUrl.LocalPath(root, github.BlobPath), github.BlobPath, github.Line, null);
                    break;
            }
        }
        catch (Exception ex) when (ex is GitHubCliException or JsonException) {
            ReportNotice($"gh で読めませんでした: {ex.Message}");
        }
    }

    /// <summary>gh を動かす場所。<c>--repo</c> で名指しするので、クローンが無ければどこでもよい（ワークスペース・一時フォルダー）。</summary>
    private string GhFolder(string? root) => root ?? _workspace.PrimaryFolder ?? Path.GetTempPath();

    /// <summary>GitHub Actions の実行の失敗：<c>gh run view --log-failed</c> からエラーの場所を拾う。</summary>
    private async Task LoadGitHubRunFailuresAsync(BrowserSupportPage page) {
        var github = page.GitHub!;
        if (!GitHubCli.IsInstalled) {
            _browserSupport.SetSection(page, "problems", "エラー", SectionProblems, [],
                $"失敗したログを読むには gh（GitHub CLI）が要ります（{GitHubCli.InstallCommand}）。");
            return;
        }
        _browserSupport.SetSection(page, "problems", "エラー", SectionProblems, [], "失敗したログを読んでいます…");
        string text;
        try {
            text = await GitHub.Cli.GetFailedRunLogAsync(GhFolder(_browserSupport.RepositoryRoot), github.RunId, github.Slug);
        }
        catch (GitHubCliException ex) {
            _browserSupport.SetSection(page, "problems", "エラー", SectionProblems, [], $"読めませんでした: {ex.Message}");
            return;
        }
        if (!ReferenceEquals(_browserSupport.Page, page))
            return;
        await ShowCiProblemsAsync(page, CiLogProblems.Extract(text), _browserSupport.RepositoryRoot);
    }

    // ── CI の共通 ──────────────────────────────────────────────────

    /// <summary>CI のエラーを、手元のファイルへ直して並べる。エージェントの上のパスは、ページのリポジトリのクローン
    /// （分からなければワークスペースの全リポジトリ）の下で後ろから一番長く一致するファイルへ（<see cref="CiLogProblems.MapToClone"/>）。</summary>
    private async Task ShowCiProblemsAsync(BrowserSupportPage page, IReadOnlyList<CiLogProblem> problems, string? root) {
        IReadOnlyList<string> roots = root is not null ? [root] : (await Task.Run(() => _git.Repositories.Repositories)).Select(r => r.Root).ToList();
        var mapped = await Task.Run(() => problems.Select(problem => (problem,
            Local: problem.Path.Length == 0 ? null : roots.Select(r => CiLogProblems.MapToClone(r, problem.Path)).FirstOrDefault(p => p is not null)))
            .ToList());
        var rows = mapped
            .OrderBy(p => p.problem.Severity == "error" ? 0 : 1)
            .Select(p => {
                var place = p.problem.Path.Length == 0 ? "" : p.problem.Line > 0 ? $"{p.problem.Path}:{p.problem.Line}" : p.problem.Path;
                var title = p.Local is { } local ? (p.problem.Line > 0 ? $"{_workspace.ToDisplayPath(local)}:{p.problem.Line}" : _workspace.ToDisplayPath(local)) : place;
                var message = (p.problem.Severity == "warning" ? "⚠ " : "✗ ") + Shorten(p.problem.Message, 300)
                    + (p.Local is null && place.Length > 0 ? "（手元に見つかりません）" : "");
                return new BrowserSupportRow(title.Length > 0 ? title : "（場所なし）", message,
                    p.Local is { } file ? [new BrowserSupportButton("開く", () => _ = OpenPathInEditorAsync(file, p.problem.Line, p.problem.Column))] : [],
                    BrowserSupportRowLook.Path);
            }).ToList();
        _browserSupport.SetSection(page, "problems", "エラー", SectionProblems, rows,
            count: rows.Count > 0 ? rows.Count : null, note: rows.Count == 0 ? "ログからエラーの場所は拾えませんでした。どの段が失敗したかと全文は、ページのログで確かめてください。" : "");

        static string Shorten(string text, int max) => text.Length > max ? text[..max] + "…" : text;
    }

    // ── リポジトリの共通 ───────────────────────────────────────────

    private async Task OpenBrowserSupportLocalFileAsync(string? path, string pagePath, int line, string? pageBranch) {
        if (path is null || !File.Exists(path)) {
            ReportNotice(pageBranch is { } branch
                ? $"手元に {pagePath} がありません（ページはブランチ {branch} のもの。手元のブランチには無いのかもしれません）。"
                : $"手元に {pagePath} がありません（手元のブランチには無いのかもしれません）。");
            return;
        }
        EnsurePaneVisibleOrSwapTopLeft(PaneKind.Editor);
        await OpenPathInEditorAsync(path, line, 0);
    }

    // ── npm／NuGet ─────────────────────────────────────────────────

    /// <summary>パッケージのページ：このワークスペースで使っている場所（版・開く・ページの版にする）と、まだ入れていない
    /// プロジェクト（追加）。追加・版の変更は見えるターミナルに打つ（<see cref="BrowserPackagePages.InstallCommand"/>）。</summary>
    private async Task LoadPackageUsagesAsync(BrowserSupportPage page, PackagePage package) {
        _browserSupport.SetSection(page, "usages", "このワークスペースで使っている場所", SectionUsages, [], "探しています…");
        var folders = _workspace.Folders.ToList();
        var scan = await Task.Run(() => BrowserPackagePages.Scan(folders, package));
        if (!ReferenceEquals(_browserSupport.Page, page))
            return;
        var safe = BrowserPackagePages.IsSafeName(package.Name) && BrowserPackagePages.IsSafeVersion(package.Version);

        var usages = scan.Usages.Take(40).Select(usage => {
            var buttons = new List<BrowserSupportButton> {
                new("開く", () => _ = OpenPathInEditorAsync(usage.FilePath, usage.Line, 0)),
            };
            if (safe && package.Version is { } version && usage.CanSetVersion && usage.Version != version)
                buttons.Add(new($"{version} にする", () => RunPackageCommand(BrowserPackagePages.InstallCommand(package, usage.FilePath, version, usage.Section)),
                    "見えるターミナルで実行する"));
            var versionText = usage.Version.Length > 0 ? usage.Version : "版の指定なし";
            return new BrowserSupportRow(_workspace.ToDisplayPath(usage.FilePath), $"{versionText}（{usage.Section}）", buttons, BrowserSupportRowLook.Path);
        }).ToList();
        _browserSupport.SetSection(page, "usages", "このワークスペースで使っている場所", SectionUsages, usages,
            count: usages.Count > 0 ? scan.Usages.Count : null, note: usages.Count == 0 ? $"このワークスペースでは {package.Name} を使っていません。" : scan.Truncated ? "大きなワークスペースなので途中まで探しました。" : "");

        // まだ入れていないプロジェクトは、少ないときだけ（大きなワークスペースで何十行も並べない。追加先が多いならターミナルで打つ方が早い）。
        var tooMany = scan.OtherProjects.Count > MaxOtherProjects;
        var others = (tooMany ? (IReadOnlyList<string>)[] : scan.OtherProjects).Select(project => new BrowserSupportRow(_workspace.ToDisplayPath(project), "",
            safe ? [new BrowserSupportButton(package.Version is { } v ? $"{v} を追加" : "追加（最新）",
                () => RunPackageCommand(BrowserPackagePages.InstallCommand(package, project, package.Version)), "見えるターミナルで実行する")] : [],
            BrowserSupportRowLook.Path)).ToList();
        if (scan.OtherProjects.Count > 0)
            _browserSupport.SetSection(page, "others", "まだ入れていないプロジェクト", SectionOtherProjects, others,
                tooMany ? $"多いので並べません。入れるプロジェクトで {(package.Ecosystem == PackageEcosystem.Npm ? "npm install" : "dotnet add package")} を実行してください。" : "",
                count: scan.OtherProjects.Count);
        else
            _browserSupport.RemoveSection(page, "others");
    }

    private const int MaxOtherProjects = 5;

    private void RunPackageCommand(string command) {
        if (_terminal.TryRunInVisibleTerminal(command)) {
            SetPaneVisible(PaneKind.Terminal, true);
            ReportNotice($"ターミナルで実行しました: {command}");
        }
        else {
            ReportNotice($"ターミナルが使えないか、何か動いています。手で実行してください: {command}");
        }
    }

    private const string ReviewSectionTitle = "未解決の指摘";

    private async Task LoadPullRequestReviewAsync(BrowserSupportPage page, string root, string remote) {
        var ado = page.AzureDevOps!;
        _browserSupport.SetSection(page, "review", ReviewSectionTitle, SectionReview, [], "PR のスレッドを読んでいます…");
        var detail = await ReviewDetailAsync(ado, refresh: true);
        if (!ReferenceEquals(_browserSupport.Page, page))
            return;
        if (detail is null) {
            _browserSupport.SetSection(page, "review", ReviewSectionTitle, SectionReview, [],
                "PR を読めませんでした（Azure DevOps の接続を確かめてください）。");
            return;
        }
        var threads = detail.Threads
            .Where(t => t.IsOpen && t.FilePath is not null && t.Line is > 0)
            .OrderBy(t => t.FilePath, StringComparer.OrdinalIgnoreCase).ThenBy(t => t.Line)
            .ToList();
        if (threads.Count == 0) {
            _browserSupport.SetSection(page, "review", ReviewSectionTitle, SectionReview, [], "コードの行に付いた未解決の指摘はありません。");
            return;
        }

        var worktrees = await _git.For(root).GetWorktreesAsync();
        if (!ReferenceEquals(_browserSupport.Page, page))
            return;
        var worktree = ReviewWorktreeChooser.Choose(worktrees, detail.Summary.SourceBranch, detail.Summary.Id);
        var main = worktrees.FirstOrDefault(w => w.IsMain);
        var openIn = worktree?.Path ?? main?.Path ?? root;
        var rows = threads.Select(thread => {
            var relative = thread.FilePath!.TrimStart('/');
            var line = thread.Line!.Value;
            return new BrowserSupportRow($"{relative}:{line}", ThreadSummary(thread),
                [new BrowserSupportButton(worktree is null ? "本体で開く" : "開く",
                    () => _ = OpenReviewThreadLocallyAsync(openIn, relative, line, detail.SourceCommit),
                    worktree is null ? $"本体（ブランチ {main?.Branch ?? "?"}）のそのファイル。PR の版と違うことがある" : null)],
                BrowserSupportRowLook.Path);
        }).ToList();
        var note = worktree is not null
            ? $"{Path.GetFileName(worktree.Path.TrimEnd('\\', '/'))}（{worktree.Branch}）で開きます。開いたファイルの行にも指摘が出ます。"
            : $"PR のブランチ {detail.Summary.SourceBranch} のワークツリーがありません。作ると PR の版で開け、行に指摘が出ます。";
        var section = _browserSupport.SetSection(page, "review", ReviewSectionTitle, SectionReview, rows, note, count: threads.Count);
        if (section is null)
            return;
        section.Buttons.Clear();
        if (worktree is null)
            section.Buttons.Add(new BrowserSupportButton("ワークツリーを作る",
                () => _ = CreateReviewWorktreeAsync(page, root, remote, detail),
                $"ブランチ pr/{detail.Summary.Id} を PR の先頭から作ってワークツリーに置く（部屋は移らない・今の作業ツリーには触らない）"));
    }

    /// <summary>行に添える一言：最初の発言者と本文の頭（返信があれば数）。</summary>
    private static string ThreadSummary(AzureDevOpsThread thread) {
        if (thread.Comments.Count == 0)
            return "";
        var first = thread.Comments[0];
        var text = string.Join(" ", ReviewThreadLocator.MarkdownToText(first.Content).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (text.Length > 140)
            text = text[..140] + "…";
        var replies = thread.Comments.Count - 1;
        return $"{first.Author}: {text}" + (replies > 0 ? $"（返信 {replies}）" : "");
    }

    /// <summary>PR の先頭から <c>pr/&lt;番号&gt;</c> を作ってワークツリーに置く（パレットの「ワークツリーで開く」と同じ名前・置き場）。
    /// パレットのほうは部屋を移るが、ここは指摘の行を開くための置き場なので移らない。リポジトリは Git の対象とは限らないので
    /// そのクローンの窓口（<see cref="GitService.For"/>）で動かす。</summary>
    private async Task CreateReviewWorktreeAsync(BrowserSupportPage page, string root, string remote, AzureDevOpsPullRequestDetail detail) {
        var id = detail.Summary.Id;
        var git = _git.For(root);
        ReportNotice($"PR {id} の先頭を {remote} から取ってきています…");
        var fetch = await git.RunAsync("fetch", "--no-tags", remote, detail.Summary.SourceRefName);
        var head = fetch.Success ? await git.RunAsync("rev-parse", "FETCH_HEAD") : fetch;
        if (!head.Success) {
            ReportNotice($"PR {id} を取ってこられませんでした: {head.Message}");
            return;
        }
        var branch = $"pr/{id}";
        var exists = (await git.RunAsync("rev-parse", "--verify", "--quiet", $"refs/heads/{branch}")).Success;
        if (exists) {
            // どこにも置かれていない古い pr/<番号>（置かれていれば指摘の節がそこを選んでいる）：PR の今の先頭へ合わせ直す。
            // ただし PR に無いコミット（手元で直したもの）を持っていれば動かさない——動かすと reflog にしか残らない。
            if (await PullRequestRoom.BranchBlockerAsync(git, branch, head.Output.Trim()) is { } blocked) {
                ReportNotice(blocked);
                return;
            }
            var moved = await git.RunAsync("branch", "-f", branch, head.Output.Trim());
            if (!moved.Success) {
                ReportNotice($"ブランチ {branch} を更新できませんでした: {moved.Message}");
                return;
            }
        }
        var main = (await git.GetWorktreesAsync()).FirstOrDefault(w => w.IsMain)?.Path ?? root;
        var path = GitWorktreeArgs.SuggestPath(main, $"pr-{id}");
        var added = await git.Worktrees.AddAsync(new GitWorktreeAddRequest(
            exists ? GitWorktreeAddMode.ExistingBranch : GitWorktreeAddMode.NewBranch, path, branch, exists ? null : head.Output.Trim()));
        if (!added.Success) {
            ReportNotice($"ワークツリーを作れませんでした: {added.Message}");
            return;
        }
        ReportNotice($"ワークツリー {path}（{branch}）を作りました。");
        if (ReferenceEquals(_browserSupport.Page, page))
            await LoadPullRequestReviewAsync(page, root, remote);
    }

    private readonly Dictionary<string, (DateTime At, Task<AzureDevOpsPullRequestDetail?> Task)> _reviewDetails = new(StringComparer.OrdinalIgnoreCase);
    private static readonly TimeSpan ReviewDetailTtl = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan ReviewMenuBudget = TimeSpan.FromSeconds(3);

    /// <summary>右クリックした所から外側へ、各段の表示文字（内側が先・長すぎる段で止める）。座標はページの CSS 座標。</summary>
    private const string ReviewAncestorTextsScript = """
(function(x,y){
  var el=document.elementFromPoint(x,y), out=[];
  for(var i=0; el && i<12; i++, el=el.parentElement){
    var t=(el.innerText||'').trim();
    if(t.length>4000) break;
    if(t.length>0 && (out.length===0 || out[out.length-1]!==t)) out.push(t);
  }
  return JSON.stringify(out);
})(%X%,%Y%)
""";

    /// <summary>PR のページなら、右クリックのメニューに「手元で開く」を足す（ほかのページでは何もしない）。</summary>
    public void AddReviewThreadMenuItems(BrowserTab tab, CoreWebView2 core, CoreWebView2ContextMenuRequestedEventArgs e) {
        if (AzureDevOpsWebUrl.TryParse(core.Source) is not { Kind: AzureDevOpsWebPageKind.PullRequest } page)
            return;
        var deferral = e.GetDeferral();
        _ = FillReviewThreadMenuAsync(tab, core, e, page, deferral);
    }

    private async Task FillReviewThreadMenuAsync(BrowserTab tab, CoreWebView2 core, CoreWebView2ContextMenuRequestedEventArgs e,
        AzureDevOpsWebPage page, CoreWebView2Deferral deferral) {
        try {
            var work = BuildReviewThreadItemsAsync(tab, core, e, page);
            if (await Task.WhenAny(work, Task.Delay(ReviewMenuBudget)) != work)
                return;   // 間に合わなければ出さない（メニューを待たせ続けない）
            var items = await work;
            for (var i = items.Count - 1; i >= 0; i--)
                e.MenuItems.Insert(0, items[i]);
            if (items.Count > 0 && e.MenuItems.Count > items.Count)
                e.MenuItems.Insert(items.Count, core.Environment.CreateContextMenuItem("", null, CoreWebView2ContextMenuItemKind.Separator));
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException or JsonException) { }
        finally {
            deferral.Complete();
        }
    }

    private async Task<List<CoreWebView2ContextMenuItem>> BuildReviewThreadItemsAsync(
        BrowserTab tab, CoreWebView2 core, CoreWebView2ContextMenuRequestedEventArgs e, AzureDevOpsWebPage page) {
        var items = new List<CoreWebView2ContextMenuItem>();
        // WebView2 の座標は DIP、elementFromPoint は CSS px（右クリックされたタブの拡大率で割る。前面のタブとは限らない）。
        var zoom = tab.View.ZoomFactor is > 0 and var z ? z : 1.0;
        var script = ReviewAncestorTextsScript
            .Replace("%X%", ((int)(e.Location.X / zoom)).ToString(System.Globalization.CultureInfo.InvariantCulture))
            .Replace("%Y%", ((int)(e.Location.Y / zoom)).ToString(System.Globalization.CultureInfo.InvariantCulture));
        var textsTask = core.ExecuteScriptAsync(script);
        var detail = await ReviewDetailAsync(page);
        var raw = await textsTask;
        if (detail is null || JsonSerializer.Deserialize<string>(raw) is not { } json)
            return items;
        var texts = JsonSerializer.Deserialize<List<string>>(json) ?? [];
        var discussionId = DiscussionIdOf(core.Source);
        var thread = ReviewThreadLocator.Find(texts, detail.Threads.Where(t => t.FilePath is not null && t.Line is > 0).ToList(), discussionId);
        if (thread is null)
            return items;

        var clone = await PullRequests.FindRepositoryByRemoteAsync(url => AzureDevOpsPullRequestJson.RemoteMatches(url, page.Project, page.Repository));
        if (clone is null)
            return items;   // 手元にクローンが無い：開く先が無い
        var worktrees = await _git.For(clone.Value.Root).GetWorktreesAsync();
        var relative = thread.FilePath!.TrimStart('/');
        var fileName = Path.GetFileName(relative);
        if (ReviewWorktreeChooser.Choose(worktrees, detail.Summary.SourceBranch, detail.Summary.Id) is { } worktree) {
            var label = $"手元で開く — {Path.GetFileName(worktree.Path.TrimEnd('\\'))}（{worktree.Branch}）の {fileName}:{thread.Line}";
            items.Add(MenuCommand(core, label, () => _ = OpenReviewThreadLocallyAsync(worktree.Path, relative, thread.Line!.Value, detail.SourceCommit)));
        }
        else {
            var main = worktrees.FirstOrDefault(w => w.IsMain)?.Path ?? clone.Value.Root;
            var branch = worktrees.FirstOrDefault(w => w.IsMain)?.Branch ?? "?";
            items.Add(MenuCommand(core, $"手元の本体で開く — {fileName}:{thread.Line}（ブランチは {branch}。PR の {detail.Summary.SourceBranch} ではない）",
                () => _ = OpenReviewThreadLocallyAsync(main, relative, thread.Line!.Value, detail.SourceCommit)));
        }
        return items;
    }

    private CoreWebView2ContextMenuItem MenuCommand(CoreWebView2 core, string label, Action action) {
        var item = core.Environment.CreateContextMenuItem(label, null, CoreWebView2ContextMenuItemKind.Command);
        item.CustomItemSelected += (_, _) => Dispatcher.BeginInvoke(action);
        return item;
    }

    /// <summary>ワークツリーのそのファイルを、PR の版の行の中身で合わせた行で開く。</summary>
    private async Task OpenReviewThreadLocallyAsync(string worktree, string relative, int line, string sourceCommit) {
        var path = Path.GetFullPath(Path.Combine(worktree, relative.Replace('/', Path.DirectorySeparatorChar)));
        if (!File.Exists(path)) {
            ToastService.Error($"手元に {relative} がありません（{worktree}）。");
            return;
        }
        IReadOnlyList<string>? prLines = null;
        if (sourceCommit.Length > 0) {
            var shown = await _git.For(worktree).RunAsync("show", $"{sourceCommit}:{relative}");
            if (shown.Success)
                prLines = shown.Output.Replace("\r\n", "\n").Split('\n');
        }
        var localLines = await File.ReadAllLinesAsync(path);
        var match = ReviewLineAnchor.Map(line, prLines, localLines);
        EnsurePaneVisibleOrSwapTopLeft(PaneKind.Editor);
        await OpenPathInEditorAsync(path, match.Line, 0);
        if (!match.Exact && prLines is not null)
            ToastService.Info("PR の版のその行が手元に見つからなかったので、行番号のまま開きました（手元の版と違うかもしれません）。");
    }

    /// <summary>PR の中身（スレッド込み）。右クリックのたびに問い合わせない（少しの間覚えておく）。
    /// <para><paramref name="refresh"/> なら覚えを使わず読み直す（ブラウザサポートの「未解決の指摘」：ページで解決した
    /// スレッドを残して見せない）。読み直したものは右クリックの覚えにもなる。</para></summary>
    private Task<AzureDevOpsPullRequestDetail?> ReviewDetailAsync(AzureDevOpsWebPage page, bool refresh = false) {
        var key = $"{page.OrganizationUrl}|{page.Project}|{page.Repository}|{page.PullRequestId}";
        if (!refresh && _reviewDetails.TryGetValue(key, out var cached) && DateTime.UtcNow - cached.At < ReviewDetailTtl)
            return cached.Task;
        var task = LoadAsync();
        _reviewDetails[key] = (DateTime.UtcNow, task);
        return task;

        async Task<AzureDevOpsPullRequestDetail?> LoadAsync() {
            if (await ConnectAzureForCommentsAsync(CancellationToken.None) is not { } connection)
                return null;
            try {
                return await connection.Client.GetPullRequestDetailAsync(page.OrganizationUrl,
                    new AzureDevOpsPrTarget(page.Project, page.Repository), page.PullRequestId, connection.Auth, CancellationToken.None);
            }
            catch (Exception ex) when (ex is AzureDevOpsException or System.Net.Http.HttpRequestException or TaskCanceledException) {
                _reviewDetails.Remove(key);
                return null;
            }
        }
    }

    private static int DiscussionIdOf(string? url)
        => url is not null && Uri.TryCreate(url, UriKind.Absolute, out var uri)
           && System.Web.HttpUtility.ParseQueryString(uri.Query)["discussionId"] is { } value && int.TryParse(value, out var id) ? id : 0;

    /// <summary>PR のページを開いたら、スレッドを先に読んでおく（右クリックのメニューを待たせない）。</summary>
    public void PrefetchReviewThreads(string? url) {
        if (AzureDevOpsWebUrl.TryParse(url) is { Kind: AzureDevOpsWebPageKind.PullRequest } page)
            _ = ReviewDetailAsync(page);
    }
}
