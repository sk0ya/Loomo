using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.App.Services.Infrastructure;
using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.Core.Git;
using sk0ya.Loomo.Services;

namespace sk0ya.Loomo.App.Views;

/// <summary>
/// Git ペインの「操作ログ」面。取り戻す・戻す操作はコミット一覧と同じ
/// <see cref="GitCommitMenu"/> へ、記録を <see cref="GitReflogRow.ToLogRow"/> で渡して通す
/// （確認ダイアログの文面や実行中表示まで、履歴の面と同じにするため）。
/// </summary>
public partial class GitReflogView : UserControl
{
    private readonly GitCommitMenu _commitMenu;

    public GitReflogView()
    {
        InitializeComponent();
        _commitMenu = new GitCommitMenu(() => Vm, new GitDialogs(() => Window.GetWindow(this)));
        MenuRow.Attach(ReflogList, Rows);
        MenuRow.Attach(ResetButton, () => Selected is { } row ? ResetRows(row) : [], PlacementMode.Bottom);
        MenuRow.Attach(DetailFileList, () => SelectedFile is not { } file ? [] :
        [
            new("差分を別ウィンドウで表示", OpenFileDiffWindow) { Bold = true },
            new("パスをコピー", () => ClipboardText.Set(file.Path)),
        ]);
        DataContextChanged += (_, _) =>
        {
            if (Vm?.Layout.ReflogDetailWidth is { } width)
                DetailColumn.Width = new GridLength(Math.Max(DetailColumn.MinWidth, width));
        };
    }

    private GitSessionViewModel? Vm => DataContext as GitSessionViewModel;
    private GitReflogRow? Selected => Vm?.Reflog.SelectedRow;

    // ===== 幅 =====

    /// <summary>詳細列の上限を、一覧が最小幅を保てる幅に絞る（Width＝人が決めた幅は残すので、広げ直せば戻る）。</summary>
    private void OnRootSizeChanged(object sender, SizeChangedEventArgs e)
        => DetailColumn.MaxWidth = GitSessionColumnVisibilityPresenter.SideColumnMaxWidth(
            RootGrid.ActualWidth, ListColumn.MinWidth + DetailSplitterColumn.Width.Value, DetailColumn.MinWidth);

    private void OnDetailSplitterDragCompleted(object sender, DragCompletedEventArgs e)
    {
        if (e.Canceled || !DetailColumn.Width.IsAbsolute || Vm is not { } vm) return;
        vm.Layout.ReflogDetailWidth = Math.Round(DetailColumn.Width.Value);
        vm.SaveLayout();
    }

    // ===== 一覧 =====

    private void OnListRightClickSelect(object sender, MouseButtonEventArgs e)
        => GitSessionSelectionPresenter.SelectRowFromContextMenu(e.OriginalSource);

    /// <summary>ダブルクリック＝そのコミットの差分（履歴の面と同じ）。見出し・余白では何もしない。</summary>
    private void OnRowDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (WpfTreeTraversal.FindAncestor<ListBoxItem>(e.OriginalSource as DependencyObject) is null) return;
        ShowCommitDiff();
    }

    private void OnListKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && Selected is not null)
        {
            ShowCommitDiff();
            e.Handled = true;
        }
        else if (e.Key == Key.C && Keyboard.Modifiers == ModifierKeys.Control && Selected is { } row)
        {
            ClipboardText.Set(row.Entry.Hash);
            e.Handled = true;
        }
    }

    private void OnFilterKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && Vm is { } vm && vm.Reflog.Filter.Length > 0)
        {
            vm.Reflog.Filter = "";
            e.Handled = true;
        }
        else if (e.Key == Key.Down && ReflogList.Items.Count > 0)
        {
            // 絞り込んだあと手をキーボードから離さずに一覧へ降りる（ブランチの絞り込み欄と同じ）。
            if (ReflogList.SelectedIndex < 0) ReflogList.SelectedIndex = 0;
            (ReflogList.ItemContainerGenerator.ContainerFromIndex(ReflogList.SelectedIndex) as UIElement)?.Focus();
            e.Handled = true;
        }
    }

    private IEnumerable<MenuRow?> Rows() => Vm is not { } vm || Selected is not { } row ? [] :
    [
        new("このコミットの差分を表示", ShowCommitDiff) { Bold = true },
        new("この操作で変わった内容を表示（前 → 後）", () => vm.OpenReflogOperationDiff(row)) { Enabled = row.Entry.MovedCommit },
        new("作業ツリーと比較", () => vm.CompareCommitWithWorkingTree(row.ToLogRow())),
        // どの ref からも辿れないコミットは履歴の一覧に出てこない＝押しても見つからない。
        new("コミット履歴で表示", () => vm.ShowReflogCommitInHistoryAsync(row)) { Enabled = !row.IsLost },
        MenuRow.Separator,
        new("ここから新しいブランチを作成…（取り戻す）", () => _commitMenu.CreateBranchAsync(row.ToLogRow())),
        new("チェックアウト（detached HEAD）", () => _commitMenu.CheckoutAsync(row.ToLogRow())),
        MenuRow.Group("現在のブランチをこの状態へ戻す", ResetRows(row)),
        MenuRow.Separator,
        MenuRow.Group("コピー",
            new("ハッシュ", () => ClipboardText.Set(row.Entry.Hash)),
            new("位置指定（HEAD@{n}）", () => ClipboardText.Set(row.Selector)),
            new("説明", () => ClipboardText.Set(row.Description))),
    ];

    private MenuRow[] ResetRows(GitReflogRow row) => _commitMenu.ResetRows(row.ToLogRow(),
        "soft（コミットだけ戻す・変更はステージに残す）", "mixed（ステージも戻す・変更は作業ツリーに残す）", "hard（作業ツリーごと戻す）…");

    // ===== 見る =====

    private void OnShowCommitDiff(object sender, RoutedEventArgs e) => ShowCommitDiff();

    private void ShowCommitDiff()
    {
        if (Vm is { } vm && Selected is { } row)
            vm.OpenDiffForCommits(new[] { row.ToLogRow() });
    }

    private void OnShowOperationDiff(object sender, RoutedEventArgs e)
    {
        if (Vm is { } vm && Selected is { } row)
            vm.OpenReflogOperationDiff(row);
    }

    private async void OnCreateBranch(object sender, RoutedEventArgs e)
    {
        if (Vm is not null && Selected is { } row)
            await _commitMenu.CreateBranchAsync(row.ToLogRow());
    }

    // ===== 詳細の変更ファイル =====

    private CommitFileStat? SelectedFile => DetailFileList.SelectedItem as CommitFileStat?;

    private void OnDetailFileDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (WpfTreeTraversal.FindAncestor<ListBoxItem>(e.OriginalSource as DependencyObject) is null) return;
        OpenFileDiffWindow();
    }

    private void OpenFileDiffWindow()
    {
        if (Vm is { } vm && Selected is { } row && SelectedFile is { } file)
            vm.RequestReflogFileDiffWindow(row, file.Path);
    }

}
