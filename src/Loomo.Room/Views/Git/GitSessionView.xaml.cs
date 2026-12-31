
using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.App.Services.Infrastructure;
using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.Services;

namespace sk0ya.Loomo.App.Views;

/// <summary>
/// Git セッションペイン。コミットグラフ・ブランチ一覧の表示と、コンテキストメニューからの
/// 複雑な git 操作（rebase / merge / cherry-pick / reset 等）を受け付ける。
/// 名前入力・破壊的操作の確認ダイアログはここ（ビュー）が担い、git 実行は ViewModel に委ねる。
/// </summary>
public partial class GitSessionView : UserControl
{
    private readonly GitCommitMenu _commitMenu;
    private readonly GitBranchMenu _branchMenu;
    private GitBranchTreeMenuController _branchMenuController = null!;
    private GitSelectedLogRowPresenter _selectedLogRowPresenter = null!;
    private GitSessionColumnVisibilityController _columnVisibilityController = null!;
    private GitCommitFileInteractionPresenter _commitFilePresenter = null!;
    private readonly GitBranchLogRequestHandler _branchLogRequests = new();

    public GitSessionView()
    {
        InitializeComponent();
        var dialogs = new GitDialogs(() => Window.GetWindow(this));
        _commitMenu = new GitCommitMenu(() => Vm, dialogs,
            entries => InteractiveRebaseDialog.Show(Window.GetWindow(this), entries), hash => CreateWorktreeAsync(startPoint: hash));
        _branchMenu = new GitBranchMenu(() => Vm, dialogs, createWorktree: CreateWorktreeAsync, comparePoints: ComparePointsAsync);
        DataContextChanged += OnDataContextChanged;
        _selectedLogRowPresenter = new GitSelectedLogRowPresenter(LogList);
        _commitFilePresenter = new GitCommitFileInteractionPresenter(CommitFileList, () => Vm);
        // コミットの変更ファイルを、作業ツリーの実体としてほかのペインへ運ぶ（§24.102）。その版の中身ではない——版は「この版を開く」。
        ItemsFileDragSource.Attach(CommitFileList, item =>
            item is CommitFileNode node && Vm is { } vm
                ? CommitFileLeaves(node).Select(vm.ChangedFilePathOf).OfType<string>() : []);
        _columnVisibilityController = new GitSessionColumnVisibilityController(
            BranchSplitterColumn, BranchColumn, BranchSplitter, BranchListArea, BranchOpListGroup, BranchOpBar,
            CommitDetailSplitterColumn, CommitDetailColumn, CommitDetailSplitter, CommitDetailPanel);
        _branchMenuController = new GitBranchTreeMenuController(
            BranchList, node => _branchMenu.TreeRows(node), deferSingleClick: true);
        _branchMenuController.DoubleClickAfterMenuDismiss += source => _ = OnBranchDoubleClickAsync(source);
        _keyboardController = new GitSessionKeyboardController(
            this, LogList, BranchList, BranchFilterBox, LogFilterBox,
            () => Vm, () => SelectedTreeBranch, ShowBranchLogGuardedAsync, OpenBranchFilter,
            () => _ = SelectedTreeBranch is { } branch ? _branchMenu.DeleteAsync(branch) : Task.CompletedTask);
        MenuRow.Attach(LogList, () => _commitMenu.Rows(SelectedCommits));
        MenuRow.Attach(CommitFileList, e => _commitFilePresenter.Rows(e, _commitMenu));
        MenuRow.Attach(PullButton, _branchMenu.PullRows);
        MenuRow.Attach(PushButton, _branchMenu.PushRows);
        MenuRow.Attach(BranchOpCreate, CreateRows, PlacementMode.Right);
        MenuRow.Attach(BranchOpMore, MoreRows, PlacementMode.Right);
        SetupLogColumns();
        SetupLogColumnResize();
        SetupGraphWidthGrip();
        SetupLogFilter();
    }

    private GitSessionViewModel? Vm => DataContext as GitSessionViewModel;

    private static IEnumerable<string> CommitFileLeaves(CommitFileNode node)
        => node.NavigatePath is { } path ? [path] : node.Children.SelectMany(CommitFileLeaves);

    // ===== コミット詳細（変更ファイル一覧）のリンク描画 =====

    /// <summary>DataContext（VM）の差し替えに追従し、CommitDetail の変化を購読し直す。</summary>
    private GitHistoryViewModel? _ownCommitsSource;

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.OldValue is GitSessionViewModel oldVm)
            oldVm.PropertyChanged -= OnVmPropertyChanged;
        if (e.NewValue is GitSessionViewModel newVm)
            newVm.PropertyChanged += OnVmPropertyChanged;
        UpdateBranchFilterRow();
        // このブランチで入れたコミットを選ぶ（§24.76）。ListView の複数選択は束縛できないのでここで選ぶ。
        if (_ownCommitsSource is not null)
            _ownCommitsSource.SelectRowsRequested -= SelectLogRows;
        _ownCommitsSource = Vm?.History;
        if (_ownCommitsSource is not null)
            _ownCommitsSource.SelectRowsRequested += SelectLogRows;
        _selectedLogRowPresenter.Attach(Vm?.History);
        _columnVisibilityController.Attach(Vm);
        AttachLogColumns(Vm);
        _logColumnResizeController?.ApplySavedWidths();
    }

    /// <summary>操作バーのいちばん上の開閉ボタン。VM 側を反転させ、
    /// 表示の反映（列を畳む／戻す）と永続化はそちらの変更通知経由で行う。</summary>
    private void OnBranchColumnToggleClick(object sender, RoutedEventArgs e)
        => _columnVisibilityController.ToggleBranchColumn();

    private void OnCommitFileDoubleClick(object sender, MouseButtonEventArgs e)
        => _commitFilePresenter.OnDoubleClick(e);

    /// <summary>右クリックでも対象行を選択状態にする（コンテキストメニューの対象を確定させる）。</summary>
    private void OnListRightClickSelect(object sender, MouseButtonEventArgs e)
        => GitSessionSelectionPresenter.SelectRowFromContextMenu(e.OriginalSource);

    // ===== ブランチ操作 =====

    /// <summary>ツリーで選択中のブランチ。フォルダノード選択中は null（各操作は何もしない）。</summary>
    private GitBranchInfo? SelectedTreeBranch => (BranchList.SelectedItem as BranchTreeNode)?.Branch;

    /// <summary>
    /// ブランチのダブルクリックはチェックアウトではなく、右側のコミットグラフをそのブランチに切り替える
    /// （ブランチの切り替え自体はヘッダーのブランチ切替コントロールから行う）。
    /// </summary>
    private async void OnBranchDoubleClick(object sender, MouseButtonEventArgs e)
        => await OnBranchDoubleClickAsync(e.OriginalSource);

    /// <summary>ダブルクリックの中身。メニューを閉じたクリックに続く2回目（WPF のダブルクリックにならない）からも来る。</summary>
    private async Task OnBranchDoubleClickAsync(object? originalSource)
    {
        if (Vm is not { } vm)
            return;

        // 連打中は SelectedItem が次のクリックで変わっている可能性があるため、
        // TreeView の現在選択ではなく、ダブルクリックされた行を対象にする。
        // ブランチを持たないワークツリーの行は「作業ツリーと比較」（並行作業の中身を見に行くのがいちばん多い用途。
        // ワークスペースごと切り替える＝部屋が入れ替わるほうは明示の操作にしておく）。
        if (GitSessionSelectionPresenter.ResolveDoubleClickedNode(originalSource) is
            { IsWorktreeItem: true, Worktree: { IsCurrent: false, Exists: true } worktree })
        {
            _branchMenuController.CancelPendingMenu();
            vm.CompareWithWorktree(worktree);
            return;
        }

        var branch = GitSessionSelectionPresenter.ResolveDoubleClickedBranch(
            originalSource, SelectedTreeBranch);
        if (branch is null)
            return;

        await ShowBranchLogGuardedAsync(vm, branch);
    }

    /// <summary>
    /// そのブランチのコミットを一覧に出す（ダブルクリックと Enter の共通経路）。
    /// async void のイベントハンドラーから例外を出すとアプリ全体が終了するので必ず受け、
    /// 連打で古い読み込みが失敗したときは<b>最新の操作のぶんだけ</b>を画面へ知らせる
    /// （さもないと、もう表示していないブランチのエラーが後から居座る）。
    /// </summary>
    private Task ShowBranchLogGuardedAsync(GitSessionViewModel vm, GitBranchInfo branch)
        => _branchLogRequests.ShowAsync(vm, branch, _branchMenuController.CancelPendingMenu);

    private async void OnShowAllBranchesLog(object sender, RoutedEventArgs e)
    {
        if (Vm is { } vm)
            await vm.ShowAllBranchesLogAsync();
    }

    /// <summary>
    /// ブランチの片付け（§24.69）。窓で選ばれたものを消す——取り込み済みは <c>-d</c>、取り込まれていないもの
    /// （窓で「取り込まれていないものも消す」を付けたときだけ来る）は <c>-D</c>。消せなかったものは理由つきで知らせる。
    /// </summary>
    private async Task CleanUpBranchesAsync()
    {
        if (Vm is not { } vm) return;
        await vm.RefreshWorktreesAsync();
        var defaultLocal = GitBranchCleanup.LocalName(await vm.GetDefaultBranchAsync());
        if (BranchCleanupDialog.Prompt(Window.GetWindow(this), vm, defaultLocal) is not { } result)
            return;
        var outcome = await vm.DeleteBranchesAsync(result.Branches, result.Force, result.Landed);
        if (outcome.Failed.Count > 0)
            LoomoMessageBox.Show(Window.GetWindow(this),
                $"{outcome.Deleted} 本を削除しました。消せなかったもの：{Environment.NewLine}{Environment.NewLine}"
                + string.Join(Environment.NewLine, outcome.Failed),
                "ブランチの片付け", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    // ===== 操作バー（ブランチ一覧の左の縦帯）=====

    private IEnumerable<MenuRow?> CreateRows() =>
    [
        new("新しいブランチ…（選んだブランチが起点。無選択なら現在ブランチ）", () => _branchMenu.CreateBranchAsync(SelectedTreeBranch)),
        new("ワークツリー…（別の場所に置いて並行作業）", () => CreateWorktreeAsync()),
        new("タグ…", () => _commitMenu.CreateTagAsync(target: null)),
    ];

    private IEnumerable<MenuRow?> MoreRows() => Vm is not { } vm ? [] :
    [
        // 左は既定ブランチ、右はいまのワークツリー（＝右側をその場で直せる形）を初期値にする。
        new("2点を選んで比較…（ブランチ・タグ・ワークツリーの作業中の状態）",
            () => ComparePointsAsync(DefaultBranchEndpoint(vm), _branchMenu.CurrentWorktree())),
        MenuRow.Separator,
        // 終わったブランチ／ワークツリーを理由・大きさつきで並べて、選んで消す（§24.69／§24.55）。
        new("ブランチの片付け…", CleanUpBranchesAsync),
        new("ワークツリーの片付け…", CleanUpWorktreesAsync),
        new("消したワークツリーを戻す…", vm.RequestWorktreeRestore),
        new("フォルダーが消えたワークツリーを一覧から外す（掃除）", vm.PruneWorktreesAsync),
        MenuRow.Separator,
        new("すべてのタグをプッシュ", () => vm.Commands.RunAsync("すべてのタグをプッシュ", "push", "--tags")),
        vm.HasSubmodules
            ? new("サブモジュールを同期", () => vm.Commands.RunAsync("サブモジュール同期", "submodule", "sync", "--recursive")) : null,
        MenuRow.Separator,
        new("すべて展開", () => SetBranchTreeExpanded(true)),
        new("すべて折りたたむ", () => SetBranchTreeExpanded(false)),
        MenuRow.Separator,
        // 相手のワークツリーでの編集は、こちらのリポジトリ監視に現れない＝±N は手で数え直す。
        new("読み直す（ワークツリーの件数も数え直す）", async () =>
        {
            await vm.RefreshWorktreesAsync();
            vm.ReloadCommand.Execute(null);
        }) { Gesture = "F5" },
    ];

    /// <summary>
    /// 一覧の開閉をまとめて切り替える。TreeViewItem ではなくモデル（<see cref="BranchTreeNode"/>）を
    /// 書き換えるのは、畳まれた枝のコンテナはまだ存在しないため——見えている行だけ開いても
    /// 「すべて」にならない。
    /// </summary>
    private void SetBranchTreeExpanded(bool expanded)
    {
        if (Vm?.PaneTree is { } tree)
            BranchTreeBuilder.SetExpandedAll(tree, expanded);
    }

    // ===== コミット操作 =====

    private IReadOnlyList<GitLogRow> SelectedCommits => GitCommitSelectionMapper.Commits(LogList.SelectedItems);

    /// <summary>
    /// コミット一覧を末尾付近までスクロールしたら次ページを追加読み込みする（無限スクロール）。
    /// 下方向のスクロール（またはビューポート縮小）でのみ判定し、追加読み込み後の伸長で連鎖発火しないよう
    /// 純粋な内容伸長（VerticalChange・ViewportHeightChange が 0）は無視する。仮想化は既定の行単位スクロール
    /// なので Extent/Offset/Viewport は行数単位だが、末尾までの残り行数で判定する式は同じく成立する。
    /// </summary>
    private void OnLogScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        if (Vm is { } vm && GitLogPagingPolicy.ShouldLoadMore(
                e.VerticalChange, e.ViewportHeightChange, e.ExtentHeight, e.VerticalOffset, e.ViewportHeight))
            _ = vm.History.LoadMoreAsync();
    }

    /// <summary>複数選択を詳細列へ渡す（2件以上なら選んだコミットぶんの変更ファイルを出す）。
    /// SelectedItems は束縛できないので、ここで VM へ写す。</summary>
    private void OnLogSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ReferenceEquals(e.OriginalSource, LogList))
            Vm?.History.SetSelectedCommits(SelectedCommits);
    }

    /// <summary>選択コミットの差分を Diff セッションへ（1件=コミットの変更、複数=端点間の比較）。</summary>
    private void OnCommitShowDiff(object sender, MouseButtonEventArgs e)
        => Vm?.OpenDiffForCommits(SelectedCommits);

    private void SelectLogRows(IReadOnlyList<GitLogRow> rows)
    {
        LogList.SelectedItems.Clear();
        foreach (var row in rows)
            LogList.SelectedItems.Add(row);
        if (rows.Count > 0)
            LogList.ScrollIntoView(rows[^1]);
    }

    /// <summary>コミットの行のビルドの印を押した（§24.93）。押下を食べて行は選ばず（詳細を読み替えない）、その実行のページを開く。</summary>
    private void OnCommitBuildMarkClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string hash }) return;
        e.Handled = true;
        Vm?.History.OpenBuild(hash);
    }
}
