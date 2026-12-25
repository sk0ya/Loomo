

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.Core.Abstractions;
using sk0ya.Loomo.Services;

namespace sk0ya.Loomo.App.ViewModels;

/// <summary>Git ペインの本体に出す面。ペインヘッダーの切替で選ぶ。</summary>
public enum GitSessionMode
{
    /// <summary>コミット履歴（ブランチ一覧＋コミットグラフ＋詳細）。</summary>
    History,

    /// <summary>操作ログ（reflog）。</summary>
    Reflog,
}

/// <summary>
/// Git セッションペインの ViewModel。コミットグラフ（git log --graph）・ブランチ一覧と、
/// rebase / merge / cherry-pick / reset などサイドバーに収まらない操作を担う。
/// 名前入力（新規ブランチ等）や破壊的操作の確認はビュー側ダイアログで行い、ここは git 操作に徹する。
/// </summary>
public sealed partial class GitSessionViewModel : ObservableObject
{
    private readonly GitService _git;
    private readonly IEditorService _editor;
    private readonly GitSessionQuery _query;
    private readonly LoomoSettings? _settings;
    private readonly SettingsStore? _settingsStore;
    public GitSessionCommandHandler Commands { get; }
    public GitHistoryViewModel History { get; }
    private bool _loaded;
    private GitStatusSnapshot _status = new();
    private string? _lastWorkspaceRoot;

    /// <summary>直近に読み込んだブランチ一覧（絞り込みの元・上流の参照元）。</summary>
    private IReadOnlyList<GitBranchInfo> _allBranches = Array.Empty<GitBranchInfo>();

    [ObservableProperty] private bool _isRepository = true;
    /// <summary>リポジトリでないときの文面。所有者が違うために git が拒否しているなら、init ではなく信頼を勧める（§24.91）。</summary>
    [ObservableProperty] private string _notRepositoryMessage = NotRepositoryText(null);

    /// <param name="hasFolder">フォルダーが開かれているか。開かれていないのに「初期化できます」と勧めない（初回起動のドックの下に出る）。</param>
    internal static string NotRepositoryText(string? untrustedPath, bool hasFolder = true) => !hasFolder
        ? "フォルダーが開かれていません。フォルダーを開くと、その Git の履歴と変更がここに出ます。"
        : untrustedPath is { Length: > 0 }
        ? $"このワークスペースのリポジトリ（{untrustedPath}）は今のユーザーの持ち物ではないため、git が扱いを拒否しています。サイドバーの Git パネルから信頼できます。"
        : "このワークスペースは git リポジトリではありません。サイドバーの Git パネルから初期化できます。";
    [ObservableProperty] private string _branchLabel = "";
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string _statusMessage = "";
    [ObservableProperty] private bool _statusIsError;
    /// <summary>現在のリポジトリがGitHub.comにある場合のWeb URL。</summary>
    [ObservableProperty] private string? _gitHubRepositoryUrl;

    public bool IsGitHubRepository => !string.IsNullOrWhiteSpace(GitHubRepositoryUrl);
    public string GitHubRepositoryLabel => GitHubRepositoryUrl is { } url
        ? new Uri(url).AbsolutePath.Trim('/')
        : "";

    /// <summary>git が途中で止めている操作があるか（続行・中止バナーの表示）。種類は <see cref="GitStoppedOperation"/>。</summary>
    [ObservableProperty] private bool _operationInProgress;
    [ObservableProperty] private string _operationLabel = "";
    /// <summary>進行中操作が「スキップ」を持つか（rebase / am / cherry-pick / revert）。</summary>
    [ObservableProperty] private bool _operationCanSkip;
    [ObservableProperty] private string _operationContinueToolTip = "";
    [ObservableProperty] private string _operationSkipToolTip = "";
    [ObservableProperty] private string _operationAbortToolTip = "";

    /// <summary>下段のコミット詳細（選択コミットの <c>git show --stat</c>）を表示するか。
    /// Git ペインのタイトル領域のトグルで切り替え、設定へ永続化する。</summary>
    [ObservableProperty] private bool _commitDetailVisible = true;

    partial void OnCommitDetailVisibleChanged(bool value)
    {
        if (_settings is null) return;
        _settings.GitCommitDetailVisible = value;
        try { _settingsStore?.Save(_settings); }
        catch { /* 永続化に失敗しても表示切替自体は効かせる */ }
    }

    /// <summary>
    /// 本体に出している面（履歴／操作ログ）。ペインヘッダーの切替で選び、設定へ持ち越す。
    /// 操作ログは見えたときに初めて読む（履歴しか使わない人に reflog の読み込みを払わせない）。
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsHistoryMode))]
    [NotifyPropertyChangedFor(nameof(IsReflogMode))]
    private GitSessionMode _mode;

    public bool IsHistoryMode => Mode == GitSessionMode.History;

    /// <summary>ヘッダーの切替ボタンが結ぶ先。押し直しで外れないよう、false の書き込みは無視する
    /// （2つのボタンで1つの面を選ぶ＝どちらかが必ず押されている）。</summary>
    public bool IsReflogMode
    {
        get => Mode == GitSessionMode.Reflog;
        set { if (value) Mode = GitSessionMode.Reflog; else OnPropertyChanged(); }
    }

    /// <summary><see cref="IsReflogMode"/> の対。</summary>
    public bool IsHistoryModeChecked
    {
        get => Mode == GitSessionMode.History;
        set { if (value) Mode = GitSessionMode.History; else OnPropertyChanged(); }
    }

    /// <summary>操作ログ面。</summary>
    public GitReflogViewModel Reflog { get; }

    partial void OnModeChanged(GitSessionMode value)
    {
        OnPropertyChanged(nameof(IsHistoryModeChecked));
        if (value == GitSessionMode.Reflog && _loaded && IsRepository)
            _ = Reflog.EnsureLoadedAsync();
        if (_settings is null) return;
        _settings.GitSessionMode = value.ToString();
        try { _settingsStore?.Save(_settings); }
        catch { /* 永続化に失敗しても切替自体は効かせる */ }
    }

    /// <summary>左列のブランチ一覧（タグ／リモート／サブモジュールを含む縦列）を表示するか。
    /// コミット一覧の見出し「コミット」の左の開閉ボタンで切り替え、設定へ永続化する。</summary>
    [ObservableProperty] private bool _branchColumnVisible = true;

    partial void OnBranchColumnVisibleChanged(bool value)
    {
        // ワークツリーの未コミット件数は左列が見えている間だけ数える（畳んでいる間は数えても出す場所が無い）。
        if (value && _loaded && IsRepository)
            _ = ReloadWorktreesAsync();
        if (_settings is null) return;
        _settings.GitBranchColumnVisible = value;
        try { _settingsStore?.Save(_settings); }
        catch { /* 永続化に失敗しても表示切替自体は効かせる */ }
    }

    /// <summary>人が決めた幅（左列・詳細列・グラフ・一覧の列）。ビューが境界のドラッグを終えたときに
    /// 書き換え、<see cref="SaveLayout"/> で残す。設定が無い（テスト等）ときはこのインスタンス限りの入れ物。</summary>
    public GitPaneLayoutSettings Layout { get; }

    /// <summary><see cref="Layout"/> を設定へ書き出す。ドラッグ中の毎回ではなく、終えたときだけ呼ぶ。</summary>
    public void SaveLayout()
    {
        if (_settings is null) return;
        try { _settingsStore?.Save(_settings); }
        catch { /* 永続化に失敗しても幅の変更自体は効かせる */ }
    }

    /// <summary>コミット一覧の列の並び（隠している列も含む。<see cref="GitLogColumnLayout"/>）。</summary>
    public IReadOnlyList<string> LogColumnOrder { get; private set; } = GitLogColumnLayout.DefaultOrder;

    /// <summary>コミット一覧で隠している列。</summary>
    public IReadOnlyList<string> LogHiddenColumns { get; private set; } = [];

    /// <summary>列の並び・表示が変わった（ビューはこれを受けて GridView の列を組み直す）。</summary>
    public event EventHandler? LogColumnsChanged;

    /// <summary>列の並び・表示を変えて設定へ永続化する。</summary>
    public void SetLogColumns(IReadOnlyList<string> order, IReadOnlyList<string> hidden)
    {
        order = GitLogColumnLayout.NormalizeOrder(order);
        hidden = GitLogColumnLayout.NormalizeHidden(hidden);
        if (order.SequenceEqual(LogColumnOrder) && hidden.SequenceEqual(LogHiddenColumns)) return;
        LogColumnOrder = order;
        LogHiddenColumns = hidden;
        LogColumnsChanged?.Invoke(this, EventArgs.Empty);
        if (_settings is null) return;
        _settings.GitLogColumns.Order = order.ToList();
        _settings.GitLogColumns.Hidden = hidden.ToList();
        try { _settingsStore?.Save(_settings); }
        catch { /* 永続化に失敗しても表示の変更自体は効かせる */ }
    }

    /// <summary>サブモジュールが1つも無いか。</summary>
    public bool HasSubmodules => Submodules.Count > 0;

    /// <summary>ブランチ一覧のツリー（ローカル／リモートの見出し、その中を "/" でフォルダ化）。</summary>
    [ObservableProperty] private IReadOnlyList<BranchTreeNode> _branchTree = Array.Empty<BranchTreeNode>();

    /// <summary>
    /// ブランチ切替ポップアップ用の絞り込み語。ポップアップは開くたびに
    /// <see cref="BranchSwitcherView.PrepareForOpen"/> がこれを空へ戻す（前回の絞り込みが残っていると
    /// 「ブランチが消えた」ように見えるため）。
    /// </summary>
    [ObservableProperty] private string _branchFilter = "";

    /// <summary>絞り込み後のブランチ一覧。空語なら <see cref="BranchTree"/> と同一インスタンス。</summary>
    [ObservableProperty] private IReadOnlyList<BranchTreeNode> _filteredBranchTree = Array.Empty<BranchTreeNode>();

    /// <summary>
    /// Git ペイン左列のブランチ一覧の絞り込み語。<b>ポップアップの <see cref="BranchFilter"/> とは
    /// 別に持つ</b>——同じ状態にすると、ブランチを切り替えようとポップアップを開いた瞬間に
    /// （開くたびに空へ戻す作りなので）ペインで打った絞り込みが消える。用途も違って、
    /// あちらは「切り替える1本を探す」使い捨て、こちらは「この範囲を見ている」という持続する状態。
    /// </summary>
    [ObservableProperty] private string _paneBranchFilter = "";

    /// <summary>ペイン左列の絞り込み後のブランチ一覧。空語なら <see cref="BranchTree"/> と同一インスタンス
    /// （作り直さない＝フォルダの開閉と選択が生きる）。</summary>
    [ObservableProperty] private IReadOnlyList<BranchTreeNode> _paneFilteredBranchTree = Array.Empty<BranchTreeNode>();

    /// <summary>
    /// ペイン左列に実際に出すツリー：<see cref="PaneFilteredBranchTree"/> の後ろに「ワークツリー」（ブランチを
    /// 持たないもの）「タグ」「サブモジュール」の見出しを足したもの（§24.17.3、<see cref="GitPaneTreeComposer"/>）。
    /// 足すものが無ければ <see cref="PaneFilteredBranchTree"/> と同一インスタンス。
    /// </summary>
    [ObservableProperty] private IReadOnlyList<BranchTreeNode> _paneTree = Array.Empty<BranchTreeNode>();

    partial void OnPaneFilteredBranchTreeChanged(IReadOnlyList<BranchTreeNode> value) => UpdatePaneTree();
    partial void OnBranchTreeChanged(IReadOnlyList<BranchTreeNode> value) => ApplyWorktreeMarks();
    partial void OnFilteredBranchTreeChanged(IReadOnlyList<BranchTreeNode> value) => ApplyWorktreeMarks();
    partial void OnTagsChanged(IReadOnlyList<GitTagInfo> value) => UpdatePaneTree();
    partial void OnSubmodulesChanged(IReadOnlyList<GitSubmoduleInfo> value) => UpdatePaneTree();
    partial void OnWorktreesChanged(IReadOnlyList<GitWorktreeInfo> value) => UpdatePaneTree();
    partial void OnWorktreeAgentMarksChanged(IReadOnlyDictionary<string, string> value) => ApplyWorktreeMarks();
    partial void OnWorktreeRunMarksChanged(IReadOnlyDictionary<string, string> value) => ApplyWorktreeMarks();

    private void UpdatePaneTree()
    {
        PaneTree = GitPaneTreeComposer.Compose(PaneTree, PaneFilteredBranchTree,
            HasPaneBranchFilter ? PaneBranchFilter : null, _allBranches, Worktrees, Tags, Submodules);
        ApplyWorktreeMarks();
    }

    /// <summary>ブランチの行にワークツリーの印を付け直す。絞り込みのツリーは別のノードなので、それぞれに付ける。</summary>
    private void ApplyWorktreeMarks()
    {
        GitPaneTreeComposer.ApplyWorktreeMarks(BranchTree, Worktrees, WorktreeAgentMarks, WorktreeRunMarks);
        if (!ReferenceEquals(FilteredBranchTree, BranchTree))
            GitPaneTreeComposer.ApplyWorktreeMarks(FilteredBranchTree, Worktrees, WorktreeAgentMarks, WorktreeRunMarks);
        if (!ReferenceEquals(PaneTree, BranchTree))
            GitPaneTreeComposer.ApplyWorktreeMarks(PaneTree, Worktrees, WorktreeAgentMarks, WorktreeRunMarks);
    }

    /// <summary>絞り込み中か（解除ボタンの出し入れ）。判定は一覧を絞る側と<b>同じ述語</b>にする
    /// ——空白だけを打ったときに「✕ は出るが一覧は絞られていない」という嘘になる。</summary>
    public bool HasPaneBranchFilter => !string.IsNullOrWhiteSpace(PaneBranchFilter);

    /// <summary>現在ブランチの上流との差。ポップアップの同期帯がプル／プッシュの件数として出す。</summary>
    [ObservableProperty] private int _ahead;
    [ObservableProperty] private int _behind;

    /// <summary>
    /// 同期の相手になるリモート名（現在ブランチの上流があればその、無ければ最初のリモート）。
    /// リモートが1つも無ければ空＝フェッチ／プル／プッシュは無効。
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRemote))]
    private string _remoteLabel = "";

    /// <summary>現在ブランチの上流（例: origin/main）。未設定なら空。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SyncTargetLabel))]
    private string _upstreamLabel = "";

    public bool HasRemote => RemoteLabel.Length > 0;

    /// <summary>同期帯の副題：プル／プッシュが実際に相手にする ref。上流未設定はそう明示する
    /// （PushAsync が -u origin HEAD で作りに行くため、押せないわけではない）。</summary>
    public string SyncTargetLabel => UpstreamLabel.Length > 0 ? UpstreamLabel : "上流未設定";

    /// <summary>タグ一覧（作成日の新しい順、フラット表示）。</summary>
    [ObservableProperty] private IReadOnlyList<GitTagInfo> _tags = Array.Empty<GitTagInfo>();

    /// <summary>リモート一覧（名前＋fetch URL）。追加・URL 変更・削除の対象。</summary>
    [ObservableProperty] private IReadOnlyList<GitRemoteInfo> _remotes = Array.Empty<GitRemoteInfo>();

    /// <summary>サブモジュール一覧（0件ならビュー側でタブごと隠す）。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSubmodules))]
    private IReadOnlyList<GitSubmoduleInfo> _submodules = Array.Empty<GitSubmoduleInfo>();

    /// <summary>Git 操作の対象フォルダーの切替 UI 状態。サイドバー Git パネル（<see cref="GitPanelViewModel"/>）
    /// と共有する（どちらから切り替えても両方に反映される）。</summary>
    /// <summary>リポジトリの帯（§40.8.4）。Git パネル・ブランチ切替と同じインスタンス。</summary>
    public GitRepositoryStripViewModel Repositories { get; }

    public GitSessionViewModel(GitService git, IEditorService editor,
        GitSessionQuery query, GitSessionCommandHandler commands, GitHistoryViewModel history,
        GitRepositoryStripViewModel repositories,
        LoomoSettings? settings = null, SettingsStore? settingsStore = null)
    {
        _git = git;
        _editor = editor;
        _query = query;
        Commands = commands;
        History = history;
        Repositories = repositories;
        _settings = settings;
        _settingsStore = settingsStore;
        // 保存された表示状態を初期反映する（field 直接代入なので OnCommitDetailVisibleChanged＝永続化は走らない）。
        _commitDetailVisible = settings?.GitCommitDetailVisible ?? true;
        _branchColumnVisible = settings?.GitBranchColumnVisible ?? true;
        LogColumnOrder = GitLogColumnLayout.NormalizeOrder(settings?.GitLogColumns.Order);
        LogHiddenColumns = GitLogColumnLayout.NormalizeHidden(settings?.GitLogColumns.Hidden);
        Layout = settings?.GitLayout ?? new GitPaneLayoutSettings();
        History.GraphWidth = Layout.GraphWidth;
        // 読めない値（手書き・古い版）は既定へ落とす。ここで例外にすると起動ごと落ちる。
        // IsDefined まで見るのは、TryParse が "7" のような数値文字列を<b>成功させて</b>
        // 定義の無い値を返すため。
        _mode = Enum.TryParse<GitSessionMode>(settings?.GitSessionMode, out var mode) && Enum.IsDefined(mode)
            ? mode : GitSessionMode.History;
        Reflog = new GitReflogViewModel(git);
        Commands.StatusChanged += (_, status) =>
        {
            IsBusy = status.IsBusy;
            StatusIsError = status.IsError;
            StatusMessage = status.Message;
        };
        _git.RepositoryChanged += OnRepositoryChanged;
        // 対象のリポジトリが替わった（起動時にワークスペースのフォルダーが入った・リポジトリの切替）ときも読み直す。
        // GitService は読み込みのキャッシュを捨てるだけなので、ここで読み直さないと、フォルダーが入る前に読んだ
        // 「リポジトリではありません」が、ファイル監視の通知が来るまで（起動直後で 1〜3 秒）出たままになっていた。
        _git.ActiveRootChanged += OnRepositoryChanged;
    }

    /// <summary>差分を見せてほしい（何を見せるかだけを渡す。Diff ペインへ出すか、ペインが隠れていれば
    /// 別ウィンドウで開くかは ShellWindow が決める）。</summary>
    public event EventHandler<DiffOpenTarget>? DiffOpenRequested;

    /// <summary>コミット詳細の1ファイルを、独立した差分ウィンドウで見たい
    /// （ShellWindow が切り離しウィンドウを開く）。ペインの表示対象は動かさない。</summary>
    public event EventHandler<CommitFileDiffRequest>? DiffWindowRequested;

    /// <summary>GitHubのページを内蔵ブラウザで開く要求。</summary>
    public event EventHandler<string>? OpenHostingUrlRequested;

    /// <summary>
    /// リポジトリ状態が変わった可能性がある（<see cref="GitService.RepositoryChanged"/> をそのまま中継）。
    /// ShellWindow はこれで開いているエディタタブをディスクの最新内容へ追従させる（チェックアウト等で
    /// ファイルが書き換わる／消える／元に戻るケースの取りこぼし対策）。UI スレッドとは限らないので
    /// 購読側でディスパッチすること。
    /// </summary>
    public event EventHandler? RepositoryChanged
    {
        add => _git.RepositoryChanged += value;
        remove => _git.RepositoryChanged -= value;
    }

    private IDisposable? _live;

    /// <summary>Git ペインが初めて表示されたときに読み込む（以降は RepositoryChanged で追従）。</summary>
    public void EnsureLoaded()
    {
        if (_loaded) return;
        _loaded = true;
        _ = RefreshAsync();
    }

    /// <summary>Git ペインが見えている間のライブ監視を開始する。</summary>
    public void StartLiveTracking()
    {
        if (_live is not null) return;
        _git.InvalidateReadCache();
        _live = _git.TrackLiveChanges();
    }

    /// <summary>Git ペインが隠れたらライブ監視を止める。</summary>
    public void StopLiveTracking()
    {
        _live?.Dispose();
        _live = null;
    }

    private void OnRepositoryChanged(object? sender, EventArgs e)
    {
        if (!_loaded) return;
        var app = Application.Current;
        if (app is null) return;
        app.Dispatcher.BeginInvoke(new Action(() => _ = RefreshAsync()));
    }

    /// <summary>部屋が一つも無い（＝本当にフォルダーが無い）。立っていないのに対象が空なのは部屋の復元中。</summary>
    private bool _noFolder;

    /// <summary>部屋が一つも無いことを Git 欄に出す（「フォルダーが開かれていません」）。フォルダーが入れば普通に読む。</summary>
    public void ShowNoFolder()
    {
        _noFolder = true;
        if (_loaded) _ = RefreshAsync();
    }

    private async Task RefreshAsync()
    {
        _loaded = true;

        var workspaceRoot = _git.RootPath;
        // 対象が空なのに部屋が無いと知らされていない＝起動直後の部屋の復元中。ここで「リポジトリではない」「フォルダーが
        // 開かれていません」と決めると、フォルダーが入るまでの一瞬、嘘が出る。何も決めずに待つ（入れば ActiveRootChanged で読み直す）。
        if (string.IsNullOrEmpty(workspaceRoot) && !_noFolder)
            return;
        if (_lastWorkspaceRoot is not null &&
            !string.Equals(_lastWorkspaceRoot, workspaceRoot, StringComparison.OrdinalIgnoreCase))
        {
            History.ResetPathScope();
        }
        _lastWorkspaceRoot = workspaceRoot;

        var overview = await _query.LoadOverviewAsync();
        _status = overview.Status;
        IsRepository = _status.IsRepository;
        NotRepositoryMessage = NotRepositoryText(_status.UntrustedPath, hasFolder: !string.IsNullOrEmpty(workspaceRoot));

        if (!_status.IsRepository)
        {
            BranchLabel = "";
            _allBranches = Array.Empty<GitBranchInfo>();
            BranchTree = Array.Empty<BranchTreeNode>();
            FilteredBranchTree = BranchTree;
            // 控え（組み直しを抑えるための前回入力）も一緒に落とす。property だけ書き換えると
            // 「控えは在るのに画面はそれと違う」状態になり、次の更新が早期 return で空のまま居座る。
            _paneFilterSource = null;
            _paneFilterTerm = "";
            PaneFilteredBranchTree = BranchTree;
            RemoteLabel = "";
            UpstreamLabel = "";
            Ahead = Behind = 0;
            GitHubRepositoryUrl = null;
            Tags = Array.Empty<GitTagInfo>();
            Remotes = Array.Empty<GitRemoteInfo>();
            Submodules = Array.Empty<GitSubmoduleInfo>();
            Worktrees = Array.Empty<GitWorktreeInfo>();
            History.Clear();
            Reflog.Clear();
            OperationInProgress = false;
            BisectInProgress = false;
            BisectLabel = "";
            return;
        }

        Ahead = _status.Ahead;
        Behind = _status.Behind;
        BranchLabel = (Ahead, Behind) switch
        {
            (0, 0) => _status.Branch,
            (var a, 0) => $"{_status.Branch} ↑{a}",
            (0, var b) => $"{_status.Branch} ↓{b}",
            var (a, b) => $"{_status.Branch} ↑{a} ↓{b}",
        };

        OperationInProgress = _status.OperationInProgress;
        OperationLabel = GitStoppedOperationText.Label(_status.Operation);
        OperationContinueToolTip = GitStoppedOperationText.ContinueToolTip(_status.Operation);
        OperationSkipToolTip = GitStoppedOperationText.SkipToolTip(_status.Operation);
        OperationAbortToolTip = GitStoppedOperationText.AbortToolTip(_status.Operation);
        OperationCanSkip = GitStoppedOperations.CanSkip(_status.Operation);
        await RefreshBisectStateAsync();

        // 構成が変わらなければ同一インスタンスが返り、ビュー（開閉・選択）はそのまま保たれる
        _allBranches = overview.Branches;
        BranchTree = BranchTreeBuilder.Update(BranchTree, _allBranches);
        UpdateFilteredBranchTree();
        UpdatePaneFilteredBranchTree();
        ApplyBranchPullRequests();
        UpdateRemote(overview.Remotes);
        var remoteUrls = await _git.GetRemoteUrlsAsync();
        Remotes = remoteUrls;
        GitHubRepositoryUrl = remoteUrls
            .OrderBy(remote => string.Equals(remote.Name, "origin", StringComparison.OrdinalIgnoreCase) ? 0 : 1)
            .Select(remote => GitHostingUrl.TryGetGitHubRepositoryUrl(remote.Url, out var url) ? url : null)
            .FirstOrDefault(url => url is not null);
        _ = RefreshBranchPullRequestsAsync();
        _ = RefreshCommitBuildsAsync(remoteUrls);
        Tags = overview.Tags;
        Submodules = overview.Submodules;
        await ReloadWorktreesAsync();

        Reflog.SetBranches(_allBranches.Where(b => !b.IsRemote).Select(b => b.Name));
        // 操作ログは見えている間だけ追従する。隠れている間の操作は、次に見えたとき読み直す
        // （EnsureLoaded が「未読」に戻した状態から読む）。
        if (IsReflogMode)
            await Reflog.ReloadAsync();
        else
            Reflog.MarkStale();

        await History.ReloadAsync();
    }

    /// <summary>
    /// 同期の相手（リモート・上流）を決める。上流があればそのリモート、無ければ最初のリモート
    /// （push が -u origin HEAD で作りに行く先と一致させる）。
    /// </summary>
    private void UpdateRemote(IReadOnlyList<string> remotes)
    {
        var current = _allBranches.FirstOrDefault(b => b.IsCurrent);
        UpstreamLabel = current?.Upstream ?? "";

        var fromUpstream = UpstreamLabel.Length > 0 ? UpstreamLabel.Split('/')[0] : null;
        RemoteLabel = fromUpstream is not null && remotes.Contains(fromUpstream)
            ? fromUpstream
            : remotes.FirstOrDefault() ?? "";
    }

    // ===== ブランチの PR（§24.39） =====

    /// <summary>オープンな PR を引く口（ShellWindow が gh をつなぐ）。null なら引かない。</summary>
    public Func<string, Task<IReadOnlyList<Loomo.Services.GitHub.GitHubPullRequest>>>? PullRequestSource { get; set; }

    /// <summary>
    /// コミットのビルド（CI）を引く口（§24.93。ShellWindow が gh／Azure DevOps をつなぐ）。リモートの一覧を渡すので、どちらで引くかは
    /// 口の側が決める。null なら引かない。
    /// </summary>
    public Func<string, IReadOnlyList<GitRemoteInfo>, Task<IReadOnlyList<CommitBuild>>>? CommitBuildSource { get; set; }

    private string? _buildsRoot;
    private DateTime _buildsFetchedUtc;
    private bool _buildsLoading;

    /// <summary>間を空けてビルドの様子を引き直す（PR の印と同じ間隔）。失敗は黙って印を出さない——添え物なので一覧を止めない。</summary>
    private async Task RefreshCommitBuildsAsync(IReadOnlyList<GitRemoteInfo> remotes, bool force = false)
    {
        var root = _git.RootPath;
        if (CommitBuildSource is null || string.IsNullOrEmpty(root) || remotes.Count == 0)
        {
            History.SetBuilds(new Dictionary<string, CommitBuildSummary>());
            _buildsRoot = root;
            return;
        }
        var sameRoot = string.Equals(root, _buildsRoot, StringComparison.OrdinalIgnoreCase);
        if (_buildsLoading || (!force && sameRoot && DateTime.UtcNow - _buildsFetchedUtc < PullRequestRefreshInterval))
            return;
        if (!sameRoot)
            History.SetBuilds(new Dictionary<string, CommitBuildSummary>());
        _buildsRoot = root;
        _buildsLoading = true;
        _buildsFetchedUtc = DateTime.UtcNow;
        try
        {
            var builds = await CommitBuildSource(root, remotes);
            if (string.Equals(_git.RootPath, root, StringComparison.OrdinalIgnoreCase))
                History.SetBuilds(CommitBuildMarks.Summarize(builds));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            System.Diagnostics.Debug.WriteLine($"[Git] ビルドの取得に失敗: {ex.Message}");
        }
        finally
        {
            _buildsLoading = false;
        }
    }

    /// <summary>PR の印を押した（§24.27 の操作を開く）。</summary>
    public event Action<Loomo.Services.GitHub.GitHubPullRequest>? BranchPullRequestOpenRequested;

    /// <summary>同じリポジトリを引き直すまでの間（保存のたびに走る RefreshAsync から gh を毎回起こさない）。</summary>
    internal static readonly TimeSpan PullRequestRefreshInterval = TimeSpan.FromMinutes(2);

    private IReadOnlyDictionary<string, Loomo.Services.GitHub.GitHubPullRequest> _branchPullRequests =
        new Dictionary<string, Loomo.Services.GitHub.GitHubPullRequest>();
    private string? _pullRequestsRoot;
    private DateTime _pullRequestsFetchedUtc;
    private bool _pullRequestsLoading;

    /// <summary>GitHub のリポジトリなら、間を空けて PR を引き直す。失敗（未ログイン・ネットワーク）は黙って印を出さない
    /// ——添え物なので一覧を止めない。間を空けるのは失敗しても同じ（何度も gh を起こさない）。</summary>
    private async Task RefreshBranchPullRequestsAsync(bool force = false)
    {
        var root = _git.RootPath;
        if (PullRequestSource is null || !IsGitHubRepository || string.IsNullOrEmpty(root))
        {
            SetBranchPullRequests(new Dictionary<string, Loomo.Services.GitHub.GitHubPullRequest>(), root);
            return;
        }
        var sameRoot = string.Equals(root, _pullRequestsRoot, StringComparison.OrdinalIgnoreCase);
        if (_pullRequestsLoading || (!force && sameRoot && DateTime.UtcNow - _pullRequestsFetchedUtc < PullRequestRefreshInterval))
            return;
        if (!sameRoot)
            SetBranchPullRequests(new Dictionary<string, Loomo.Services.GitHub.GitHubPullRequest>(), root);
        _pullRequestsLoading = true;
        _pullRequestsFetchedUtc = DateTime.UtcNow;
        try
        {
            var pulls = await PullRequestSource(root);
            // 待っている間に対象のリポジトリが替わっていたら捨てる（前のリポジトリの PR を今の一覧に付けない）。
            if (string.Equals(_git.RootPath, root, StringComparison.OrdinalIgnoreCase))
                SetBranchPullRequests(BranchPullRequests.ByHead(pulls), root);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            System.Diagnostics.Debug.WriteLine($"[Git] PR の取得に失敗: {ex.Message}");
        }
        finally
        {
            _pullRequestsLoading = false;
        }
    }

    private void SetBranchPullRequests(IReadOnlyDictionary<string, Loomo.Services.GitHub.GitHubPullRequest> byHead, string? root)
    {
        _branchPullRequests = byHead;
        _pullRequestsRoot = root;
        ApplyBranchPullRequests();
    }

    /// <summary>いまのツリー（全体・サイドバーの絞り込み・ペインの絞り込み）に PR を付け直す。
    /// 絞り込みのツリーは別のノードなので、それぞれに付ける。</summary>
    private void ApplyBranchPullRequests()
    {
        BranchPullRequests.Apply(BranchTree, _branchPullRequests);
        if (!ReferenceEquals(FilteredBranchTree, BranchTree))
            BranchPullRequests.Apply(FilteredBranchTree, _branchPullRequests);
        if (!ReferenceEquals(PaneFilteredBranchTree, BranchTree))
            BranchPullRequests.Apply(PaneFilteredBranchTree, _branchPullRequests);
    }

    [RelayCommand]
    private void OpenBranchPullRequest(BranchTreeNode? node)
    {
        if (node?.PullRequest is { } pr)
            BranchPullRequestOpenRequested?.Invoke(pr);
    }

    partial void OnBranchFilterChanged(string value)
    {
        UpdateFilteredBranchTree();
        ApplyBranchPullRequests();   // 絞り込みのツリーは作り直したノードなので付け直す
    }

    partial void OnPaneBranchFilterChanged(string value)
    {
        OnPropertyChanged(nameof(HasPaneBranchFilter));
        UpdatePaneFilteredBranchTree();
        ApplyBranchPullRequests();
    }

    /// <summary>絞り込みを解除して一覧を元のツリーへ戻す（ペイン左列の「✕」と Esc から）。</summary>
    [RelayCommand]
    private void ClearPaneBranchFilter() => PaneBranchFilter = "";

    partial void OnGitHubRepositoryUrlChanged(string? value)
    {
        OnPropertyChanged(nameof(IsGitHubRepository));
        OnPropertyChanged(nameof(GitHubRepositoryLabel));
    }

    /// <summary>空語のときは <see cref="BranchTree"/> をそのまま指す（作り直さない＝開閉状態が生きる）。</summary>
    private void UpdateFilteredBranchTree() =>
        FilteredBranchTree = string.IsNullOrWhiteSpace(BranchFilter)
            ? BranchTree
            : BranchTreeBuilder.BuildFiltered(_allBranches, BranchFilter);

    /// <summary>最後に絞り込み結果を組んだときの入力（元ツリーと語）。同じなら組み直さないための控え。</summary>
    private IReadOnlyList<BranchTreeNode>? _paneFilterSource;
    private string _paneFilterTerm = "";

    /// <summary>
    /// <see cref="UpdateFilteredBranchTree"/> のペイン左列版。ただしこちらは<b>組み直しを抑える</b>
    /// ——<see cref="RefreshAsync"/> は <c>RepositoryChanged</c> のたびに走り、それはファイルを保存した
    /// だけでも飛ぶ。毎回新しいリストを入れると TreeView がコンテナを作り直し、絞り込んで選んだ行の
    /// 選択もフォーカスも（出かけていた操作メニューごと）落ちる。ブランチ構成が変わらない限り
    /// <see cref="BranchTree"/> は同一インスタンスなので（<see cref="BranchTreeBuilder.Update"/>）、
    /// それと語の組が前回と同じなら何もしない。
    /// </summary>
    private void UpdatePaneFilteredBranchTree()
    {
        if (string.IsNullOrWhiteSpace(PaneBranchFilter))
        {
            _paneFilterSource = null;
            _paneFilterTerm = "";
            PaneFilteredBranchTree = BranchTree;
            return;
        }

        var term = PaneBranchFilter.Trim();
        if (ReferenceEquals(_paneFilterSource, BranchTree) && _paneFilterTerm == term)
            return;

        _paneFilterSource = BranchTree;
        _paneFilterTerm = term;
        PaneFilteredBranchTree = BranchTreeBuilder.BuildFiltered(_allBranches, term);
    }

    public Task LoadMoreLogAsync() => History.LoadMoreAsync();
    public Task ShowBranchLogAsync(GitBranchInfo branch) => History.ShowBranchAsync(branch);
    public Task ShowAllBranchesLogAsync() => History.ShowAllBranchesAsync();

    public async Task ShowPathHistoryAsync(string fullPath, string? selectCommitHash = null,
        (int Start, int End)? lineRange = null)
    {
        // マルチルート：fullPath が現在の対象と違うワークスペースフォルダーに属していたら、
        // そのフォルダーのリポジトリへ Git 操作対象を切り替えてから履歴を引く
        // （さもないと現在の対象リポジトリへ誤って git log -- path が飛ぶ）。
        _git.SetActiveRootForPath(fullPath);
        var root = _git.RootPath;
        if (string.IsNullOrEmpty(root)) return;
        _loaded = true;
        await RefreshAsync();
        await History.ShowPathAsync(root, fullPath, selectCommitHash, lineRange);
    }

    public async Task SelectCommitAsync(string hash)
    {
        if (!_loaded) { _loaded = true; await RefreshAsync(); }
        await History.SelectCommitAsync(hash);
    }

    /// <summary>「このコミットへのリンク」を写してほしい（§24.74）。写すのは部屋を知っている ShellWindow。</summary>
    public event Action<string, string?>? CommitLinkCopyRequested;

    public void RequestCommitLinkCopy(string hash, string? subject) => CommitLinkCopyRequested?.Invoke(hash, subject);

    /// <summary>いま Git 操作の対象にしているリポジトリのフォルダー（コミットへのリンクを写すとき・§24.74）。</summary>
    public string? RepositoryRoot => _git.RootPath;

    /// <summary>コミットへのリンク（§24.74）を踏んだ：そのリポジトリへ対象を切り替えてコミットを選ぶ。選べたら true。</summary>
    public async Task<bool> SelectCommitInRepositoryAsync(string repository, string hash)
    {
        _git.SetActiveRootForPath(repository);
        if (string.IsNullOrEmpty(_git.RootPath)) return false;
        _loaded = true;
        await RefreshAsync();
        await History.SelectCommitAsync(hash);
        return History.SelectedLogRow?.Hash is { } selected && selected.StartsWith(hash, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Claude の変更の札の「Git」（§15.4）：そのリポジトリ（ワークツリーならその根）へ対象を切り替え、渡したコミットを履歴で選ぶ。
    /// 切り替えられなかった（ワークスペースの外・Git ペインをほかのリポジトリに固定している）なら null、切り替えたら選べたコミットの数。</summary>
    public async Task<int?> SelectCommitsInRepositoryAsync(string repository, IReadOnlyList<string> hashes)
    {
        _git.SetActiveRootForPath(repository);
        if (_git.RootPath is not { Length: > 0 } root || !SameFolder(root, repository)) return null;
        _loaded = true;
        await RefreshAsync();
        return await History.SelectCommitsAsync(hashes);
    }

    private static bool SameFolder(string a, string b)
        => string.Equals(Path.GetFullPath(a).TrimEnd('\\', '/'), Path.GetFullPath(b).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);

    /// <summary>コミットの変更ファイルの、作業ツリーの実体（ドラッグで運ぶ・§24.102）。無ければ null。</summary>
    public string? ChangedFilePathOf(string relativePath) => _query.ResolveExistingChangedFile(relativePath);

    /// <summary>
    /// コミット詳細（変更ファイル一覧）でクリックされた相対パスを、リポジトリルート基準で解決し
    /// エディタで開く。現在の作業ツリーに存在しない（削除済み・過去の名前）場合はメッセージのみ。
    /// </summary>
    public async Task OpenChangedFileAsync(string relativePath)
    {
        var full = _query.ResolveExistingChangedFile(relativePath);
        if (full is null)
        {
            StatusIsError = true;
            StatusMessage = $"ファイルが見つかりません: {relativePath}";
            return;
        }
        await _editor.OpenFileAsync(full);
    }

    // ===== 同期 =====

    /// <summary>
    /// 手で読み直す（コミット一覧の ⟳）。監視（RepositoryChanged）は取りこぼしうる——ペインが
    /// 隠れている間の外部の commit、監視対象外の変化——ので、読み取りキャッシュごと捨てて
    /// 状態・ブランチ・コミット一覧をまとめて引き直す。失敗しても一覧は前の内容のまま残す。
    /// </summary>
    [RelayCommand]
    private async Task ReloadAsync()
    {
        _git.InvalidateReadCache();
        try { await RefreshAsync(); }
        catch (Exception) { }
    }

    [RelayCommand] private Task FetchAsync() => Commands.FetchAsync();
    [RelayCommand] private Task PullAsync() => Commands.PullAsync();
    [RelayCommand] private Task PushAsync() => Commands.PushAsync();

    /// <summary>取り込み方を選んでプルする（ビューのプルボタンのメニューから）。</summary>
    public Task<GitCommandResult?> PullWithModeAsync(GitPullMode mode) => Commands.PullAsync(mode);

    /// <summary>強制プッシュ（<c>--force-with-lease</c>）。確認ダイアログはビュー側で出す。</summary>
    public Task<GitCommandResult?> PushForceAsync() => Commands.PushForceAsync();

    public Task<GitCommandResult?> PullBranchAsync(GitBranchInfo branch) =>
        Commands.PullBranchAsync(branch);

    public Task<GitCommandResult?> PushBranchAsync(GitBranchInfo branch, bool force = false) =>
        Commands.PushBranchAsync(branch, RemoteLabel, force);

    public Task<GitCommandResult?> DeleteRemoteBranchAsync(GitBranchInfo branch) =>
        Commands.DeleteRemoteBranchAsync(branch);

    public Task<GitCommandResult?> SetUpstreamAsync(GitBranchInfo branch, string upstream) =>
        Commands.SetUpstreamAsync(branch, upstream);

    public Task<GitCommandResult?> UnsetUpstreamAsync(GitBranchInfo branch) =>
        Commands.UnsetUpstreamAsync(branch);

    /// <summary>
    /// 上流の候補（リモート追跡ブランチ名）。上流を設定するダイアログの初期値・候補表示に使う。
    /// </summary>
    public IReadOnlyList<string> RemoteBranchNames =>
        _allBranches.Where(branch => branch.IsRemote).Select(branch => branch.Name).ToList();

    [RelayCommand]
    private void OpenPullRequests()
    {
        if (GitHubRepositoryUrl is { } url)
            OpenHostingUrlRequested?.Invoke(this, $"{url}/pulls");
    }

    [RelayCommand]
    private void OpenIssues()
    {
        if (GitHubRepositoryUrl is { } url)
            OpenHostingUrlRequested?.Invoke(this, $"{url}/issues");
    }

    public async Task<string> GetCombinedCommitMessageAsync(IReadOnlyList<GitLogRow> rows)
    {
        var commits = rows.Where(r => r.Hash is not null)
            .OrderByDescending(r => History.LogRows.IndexOf(r)) // 一覧は新しい順なので、古いコミットから連結
            .ToList();
        var messages = await Task.WhenAll(commits.Select(c => Commands.GetCommitMessageAsync(c)));
        return string.Join("\n\n", messages.Where(m => !string.IsNullOrWhiteSpace(m)));
    }

    /// <summary>
    /// 選択コミットの差分の表示を要求する（出し先は ShellWindow が決める）。
    /// 1件ならそのコミットの変更、2件以上なら一覧上の端点（最古と最新）のスナップショット比較。
    /// </summary>
    public void OpenDiffForCommits(IReadOnlyList<GitLogRow> rows)
    {
        var commits = rows.Where(r => r.Hash is not null).ToList();
        if (commits.Count == 0)
            return;

        if (commits.Count == 1)
        {
            var c = commits[0];
            DiffOpenRequested?.Invoke(this,
                new DiffOpenTarget.CommitRange(null, c.Hash!, $"コミット {c.ShortHash}"));
        }
        else
        {
            // LogRows は新しい順なので、一覧上の位置から両端（最新・最古）を決める
            var ordered = commits.OrderBy(c => History.LogRows.IndexOf(c)).ToList();
            var newest = ordered[0];
            var oldest = ordered[^1];
            DiffOpenRequested?.Invoke(this, new DiffOpenTarget.CommitRange(
                oldest.Hash!, newest.Hash!, $"{oldest.ShortHash} → {newest.ShortHash}"));
        }
    }

    /// <summary>
    /// コミット詳細の変更ファイル一覧から、そのファイル1つの差分を<b>別ウィンドウ</b>で開く。
    /// 対象は「一覧で選んでいるコミット × 渡されたパス」。削除されたファイルでも差分は見られるので、
    /// 作業ツリーに実体があるかは問わない（<see cref="GitSessionQuery.ToFullPath"/> で素直に解決する）。
    /// </summary>
    public void RequestChangedFileDiffWindow(string relativePath)
    {
        if (_query.ToFullPath(relativePath) is not { } fullPath) return;
        // 複数選択中は、詳細の一覧と同じ範囲（最古の親 → 最新）でそのファイルを見せる。
        if (History.SelectedRange is { } range)
        {
            DiffWindowRequested?.Invoke(this,
                new CommitFileDiffRequest(range.ToHash, range.Label, fullPath, range.FromHash));
            return;
        }
        if (History.SelectedLogRow is not { Hash: { } hash } row) return;
        DiffWindowRequested?.Invoke(this,
            new CommitFileDiffRequest(hash, $"コミット {row.ShortHash}", fullPath));
    }

    // ===== 操作ログ（reflog）から =====

    /// <summary>
    /// 「この操作で何が変わったか」——操作の前に ref が指していたコミットから、後のコミットまでの差分。
    /// リセットやリベースの前後を見比べるのはこれ（コミット1つの差分では、操作の影響が見えない）。
    /// </summary>
    public void OpenReflogOperationDiff(GitReflogRow row)
    {
        if (row.Entry is not { PreviousHash: { } previous } entry || !entry.MovedCommit) return;
        var from = previous[..Math.Min(7, previous.Length)];
        DiffOpenRequested?.Invoke(this, new DiffOpenTarget.CommitRange(
            previous, entry.Hash, $"{entry.Selector} の前後（{from} → {entry.ShortHash}）"));
    }

    /// <summary>操作ログで選んだ記録のコミットの1ファイルを差分ウィンドウで（コミット詳細と同じ経路）。</summary>
    public void RequestReflogFileDiffWindow(GitReflogRow row, string relativePath)
    {
        if (_query.ToFullPath(relativePath) is not { } fullPath) return;
        DiffWindowRequested?.Invoke(this,
            new CommitFileDiffRequest(row.Entry.Hash, $"コミット {row.ShortHash}", fullPath));
    }

    /// <summary>そのコミットを履歴の面で開く（履歴へ切り替えて、一覧のその行を選ぶ）。
    /// どの ref からも辿れないコミットは一覧に出てこないので、呼ぶ前に <see cref="GitReflogRow.IsLost"/> を見る。</summary>
    public async Task ShowReflogCommitInHistoryAsync(GitReflogRow row)
    {
        Mode = GitSessionMode.History;
        // ブランチ・パス・絞り込みのスコープは SelectCommitAsync が外す（残っていると手繰れない）。
        await History.SelectCommitAsync(row.Entry.Hash);
    }

    /// <summary>一覧の絞り込みをこのコミットの作者だけに切り替える（絞り込み帯の作者欄と同じ状態になる）。</summary>
    public void FilterByAuthor(GitLogRow row)
    {
        if (row.Author is { Length: > 0 } author)
            History.AuthorSelection = author;
    }

    /// <summary>作者の絞り込みが既にこのコミットの作者になっているか（メニューの有効・無効に使う）。</summary>
    public bool IsFilteredByAuthor(GitLogRow row) =>
        row.Author is { Length: > 0 } author &&
        string.Equals(History.AuthorSelection, author, StringComparison.Ordinal);

    /// <summary>このコミットの GitHub 上のページ。GitHub リポジトリでなければ null。</summary>
    public string? CommitHostingUrl(GitLogRow row) =>
        GitHubRepositoryUrl is { } url && row.Hash is { Length: > 0 } hash ? $"{url}/commit/{hash}" : null;

    /// <summary>このコミットの GitHub ページを内蔵ブラウザで開く。</summary>
    public void OpenCommitOnHosting(GitLogRow row)
    {
        if (CommitHostingUrl(row) is { } url)
            OpenHostingUrlRequested?.Invoke(this, url);
    }

    /// <summary>コミットのフルパッチ本文（クリップボードへ渡す用）。</summary>
    public Task<string> GetCommitPatchAsync(GitLogRow row) =>
        row.Hash is null ? Task.FromResult("") : _query.GetCommitPatchAsync(row.Hash);

    /// <summary>コミットのフルパッチをエディタの仮想ドキュメントで開く。</summary>
    public async Task OpenPatchAsync(GitLogRow row)
    {
        if (row.Hash is null) return;
        var patch = await _query.GetCommitPatchAsync(row.Hash);
        await _editor.OpenDocumentAsync(new EditorDocument
        {
            FileName = $"commit-{row.ShortHash}.diff",
            Content = patch,
            OnSaved = _ => { },  // 読み取り専用の用途
        });
    }

    // ===== 特定リビジョンのファイル =====
    //
    // ファイル履歴（パス絞り込み）中だけ意味を持つ操作。Rider の File History と同じ3点——
    // その頃の中身を「開く」「今と比べる」「戻す」。コミット詳細の変更ファイル一覧が
    // 現在の版しか開けなかったので、過去の版に手が届く経路がここまで無かった。

    /// <summary>ファイル履歴を見ている（＝この節の操作が使える）か。</summary>
    public bool IsFileHistory => History.IsFileScoped;

    /// <summary>そのコミット時点の内容をエディタの仮想ドキュメントで開く（読み取り専用の用途）。</summary>
    public async Task OpenFileAtRevisionAsync(GitLogRow row)
    {
        if (await RevisionTargetAsync(row) is not { } target) return;
        var (hash, shortHash, path) = target;

        var result = await _query.GetFileAtRevisionAsync(hash, path);
        if (!result.Success)
        {
            SetError(result.Message);
            return;
        }

        var name = System.IO.Path.GetFileNameWithoutExtension(path);
        var extension = System.IO.Path.GetExtension(path);
        await _editor.OpenDocumentAsync(new EditorDocument
        {
            FileName = $"{name}@{shortHash}{extension}",
            Content = result.Output,
            OnSaved = _ => { },  // 過去の版なので保存先は無い
        });
    }

    /// <summary>
    /// そのコミット時点の内容と、いまの作業ツリーの内容を見比べる（Diff ペイン、隠れていれば別ウィンドウ）。
    /// git の差分テキストではなく<b>2つの本文の比較</b>として渡すので、左右入替や行ジャンプなど
    /// アドホック比較の道具立てがそのまま効く。
    /// </summary>
    public async Task CompareFileWithRevisionAsync(GitLogRow row)
    {
        if (await RevisionTargetAsync(row) is not { } target) return;
        var (hash, shortHash, path) = target;

        var result = await _query.GetFileAtRevisionAsync(hash, path);
        if (!result.Success)
        {
            SetError(result.Message);
            return;
        }

        var fullPath = _query.ToFullPath(path);
        var (currentTitle, currentText) = await ReadWorkingTreeAsync(fullPath);
        var name = System.IO.Path.GetFileName(path);
        DiffOpenRequested?.Invoke(this, new DiffOpenTarget.Comparison(new DiffComparison(
            $"{name}@{shortHash}", result.Output, currentTitle, currentText,
            FilePath: fullPath ?? "", FileIsLeft: false)));
    }

    /// <summary>作業ツリーのファイルをそのコミット時点の内容へ戻す（確認はビュー側で済ませて呼ぶ）。</summary>
    public async Task RestoreFileAtRevisionAsync(GitLogRow row)
    {
        if (await RevisionTargetAsync(row) is not { } target) return;
        var (hash, shortHash, path) = target;
        // path はその版での名前。書き戻し先はいまの名前なので、両方を渡す。
        await Commands.RestoreFileAtRevisionAsync(hash, shortHash, path, History.ScopedPath);
    }

    /// <summary>この節の操作の前提（ファイル履歴＋コミット行）が揃っているか。揃っていなければ null。
    ///
    /// <para>パスは<b>そのコミット時点の名前</b>を返す。ファイル履歴は <c>--follow</c> でリネームを
    /// 追って並べているので、いまの名前のまま <c>git show &lt;hash&gt;:&lt;path&gt;</c> を投げると、
    /// リネーム前の行では必ず「このファイルはありません」になる（追跡で拾えるようにした行が、
    /// そっくり操作できない行になっていた）。</para></summary>
    private async Task<(string Hash, string ShortHash, string Path)?> RevisionTargetAsync(GitLogRow row)
    {
        if (row.Hash is not { } hash || History.ScopedPath is not { Length: > 0 } path
            || !History.IsFileScoped)
            return null;
        return (hash, row.ShortHash ?? hash[..Math.Min(7, hash.Length)],
            await ResolveRevisionPathAsync(hash, path));
    }

    /// <summary>いまのパス絞り込みに対するリネーム追跡表（引けたら覚えておく。パスが変われば作り直す）。</summary>
    private string? _renameTrailPath;
    private IReadOnlyDictionary<string, string> _renameTrail =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    private async Task<string> ResolveRevisionPathAsync(string hash, string currentPath)
    {
        if (!string.Equals(_renameTrailPath, currentPath, StringComparison.OrdinalIgnoreCase))
        {
            _renameTrail = await _query.GetRenameTrailAsync(currentPath);
            _renameTrailPath = currentPath;
        }
        // 表に無いコミット（追跡が使えない git 構成・表が引けなかった）はいまの名前で試す。
        return _renameTrail.TryGetValue(hash, out var atRevision) ? atRevision : currentPath;
    }

    private static async Task<(string Title, string Text)> ReadWorkingTreeAsync(string? fullPath)
    {
        if (fullPath is null || !System.IO.File.Exists(fullPath))
            return ("現在（作業ツリーに無し）", "");
        try
        {
            return ("現在", await System.IO.File.ReadAllTextAsync(fullPath));
        }
        catch (Exception exception)
        {
            return ("現在（読み取り失敗）", exception.Message);
        }
    }

    private void SetError(string message)
    {
        StatusIsError = true;
        StatusMessage = message;
    }

    // ===== 進行中操作 =====

    [RelayCommand] private Task ContinueOperationAsync() => Commands.ContinueAsync(_status);
    [RelayCommand] private Task SkipOperationAsync() => Commands.SkipAsync(_status);
    [RelayCommand] private Task AbortOperationAsync() => Commands.AbortAsync(_status);

}

/// <summary>1コミットの1ファイルを差分ウィンドウで開く要求。</summary>
/// <param name="Hash">対象コミット（親との差分を見る）。</param>
/// <param name="Label">ウィンドウ・ヘッダーに出す対象の呼び名（「コミット 0c92f1e」）。</param>
/// <param name="FullPath">対象ファイルの絶対パス。マルチルートで対象リポジトリを決めるのにも使う。</param>
/// <param name="FromHash">複数コミットを選んでいるときの範囲の起点（含まない）。null なら <paramref name="Hash"/> 1コミット。</param>
public readonly record struct CommitFileDiffRequest(string Hash, string Label, string FullPath, string? FromHash = null);
