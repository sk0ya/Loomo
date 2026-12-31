
using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.Services;

namespace sk0ya.Loomo.App.Views;

/// <summary>
/// ブランチ切替ポップアップの中身。タイトルバーと Git ペインヘッダーの両方が同じものを載せる
/// （以前は同じマークアップが2箇所に写経されていて、右クリックメニューだけを共用リソースに逃がすために
/// PlacementTarget から実体を引き当てる回りくどい作りになっていた）。
///
/// 構成は上から「同期帯（フェッチ／プル／プッシュ）」「絞り込み」「ブランチ一覧」「新規作成」。
/// 同期帯を一覧の外に固定しているのは操作の対象が違うから——フェッチはリモート、プル／プッシュは
/// 現在ブランチと上流に効くもので、一覧で選んだブランチには関係がない。一覧の行（と右クリック）は
/// 逆に、選んだ1本にだけ効く操作に限る。
///
/// DataContext は <see cref="GitSessionViewModel"/>（Git ペインと共有）。git 実行は VM に委ね、
/// 名前入力・破壊的操作の確認ダイアログはここが担う。成功時の表示更新は
/// GitService.RepositoryChanged → RefreshAsync の既存経路に乗る。
/// </summary>
public partial class BranchSwitcherView : UserControl
{
    private readonly GitBranchMenu _branchMenu;

    public BranchSwitcherView()
    {
        InitializeComponent();
        _branchMenu = new GitBranchMenu(() => Vm, new GitDialogs(() => Window.GetWindow(this)), closing: Close);
        _ = new GitBranchTreeMenuController(Tree, node => _branchMenu.SwitcherRows(node, CheckoutAsync));
        MenuRow.Attach(PullOptions, _branchMenu.PullRows, PlacementMode.Bottom);
        MenuRow.Attach(PushOptions, _branchMenu.PushRows, PlacementMode.Bottom);
    }

    /// <summary>ポップアップを閉じてほしい（チェックアウト成功・ダイアログを出す直前など）。
    /// 実際に閉じるのは Popup を持つ側（ShellWindow）。</summary>
    public event EventHandler? CloseRequested;

    private GitSessionViewModel? Vm => DataContext as GitSessionViewModel;

    private void Close() => CloseRequested?.Invoke(this, EventArgs.Empty);

    /// <summary>
    /// 開く直前の初期化。前回の絞り込みが残っていると「ブランチが消えた」ように見えるので毎回消し、
    /// そのままキーボードで絞り込めるようフォーカスを入れる。
    /// </summary>
    public void PrepareForOpen()
    {
        StatusText.Visibility = Visibility.Collapsed;
        if (Vm is { } vm)
        {
            vm.BranchFilter = "";
            // ワークツリーは Loomo の外（Claude Code など）で作られ・消される。こちらのリポジトリ監視には
            // 必ずしも現れないので、開くたびに読み直す（git worktree list 1回。件数は数えない）。
            _ = vm.ReloadWorktreeListAsync();
        }
        // ポップアップが開いてレイアウトされた後でないとフォーカスが入らない
        Dispatcher.BeginInvoke(new Action(() => FilterBox.Focus()),
            System.Windows.Threading.DispatcherPriority.Input);
    }

    private void ShowError(string message)
    {
        StatusText.Text = message.Trim();
        StatusText.Visibility = Visibility.Visible;
    }

    /// <summary>Esc で絞り込みを消す（空ならポップアップごと閉じる）。</summary>
    private void OnFilterKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        if (Vm is { BranchFilter.Length: > 0 } vm)
            vm.BranchFilter = "";
        else
            Close();
        e.Handled = true;
    }

    // ===== ワークツリー =====

    /// <summary>ワークツリーの行：その部屋へ移る（無ければ今の部屋を写して作る。§24.17.1）。</summary>
    private void OnWorktreeRowClick(object sender, RoutedEventArgs e)
    {
        if (Vm is not { } vm || (sender as FrameworkElement)?.DataContext is not GitWorktreeInfo worktree)
            return;
        Close();
        if (!worktree.IsCurrent)
            vm.OpenWorktree(worktree, GitWorktreeOpenMode.Workspace);
    }

    /// <summary>失敗の理由はポップアップの中に出すので、成功するまで閉じない。</summary>
    private async Task CheckoutAsync(GitBranchInfo branch)
    {
        if (Vm is not { } vm || _branchMenu.OpenHolder(branch)) return;
        var result = await vm.Commands.CheckoutBranchAsync(branch);
        if (result is { Success: true })
            Close();
        else if (result is not null)
            ShowError(result.Message);
    }

    private async void OnNewBranchClick(object sender, RoutedEventArgs e)
    {
        if (Vm is not null)
            await _branchMenu.CreateBranchAsync(start: null);
    }
}
