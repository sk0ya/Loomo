using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.App.Services.Infrastructure;
using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.Services;

namespace sk0ya.Loomo.App.Views;

/// <summary>
/// GitSessionView: ワークツリー（ブランチの行の印と「ワークツリー」の見出し・§24.17.3）と、比較の入口
/// （2点比較・ブランチ／コミットの「作業ツリーと比較」）。ダイアログと確認はここ、git と比較の組み立ては VM
/// （<see cref="GitSessionViewModel"/> のワークツリー部分）。
/// </summary>
public partial class GitSessionView
{
    /// <summary>メニューの対象の行のワークツリー：ブランチの行ならそれを置いているワークツリー、
    /// ワークツリーの行ならそれ自身。</summary>
    private GitWorktreeInfo? SelectedWorktree => SelectedTreeNode?.Worktree;

    // ===== 作成 =====

    private async void OnWorktreeCreate(object sender, RoutedEventArgs e) => await CreateWorktreeAsync();

    private async void OnBranchCreateWorktree(object sender, RoutedEventArgs e)
    {
        if (SelectedBranch is { } branch)
            await CreateWorktreeAsync(existingBranch: branch.Name);
    }

    private async void OnCommitCreateWorktree(object sender, RoutedEventArgs e)
    {
        if (SelectedCommit is { Hash: { } hash })
            await CreateWorktreeAsync(startPoint: hash);
    }

    private async Task CreateWorktreeAsync(string? startPoint = null, string? existingBranch = null)
    {
        if (Vm is not { } vm) return;
        var carry = await vm.LoadWorktreeCarryEntriesAsync();
        if (WorktreeCreateDialog.Prompt(Window.GetWindow(this), vm, startPoint, existingBranch, carry) is not { } result)
            return;
        await vm.CreateWorktreeAsync(result.Request, result.OpenAfter, result.CarryOver);
    }

    // ===== 比較 =====
    private async void OnWorktreeCompareFromOrigin(object sender, RoutedEventArgs e)
    {
        if (Vm is { } vm && SelectedWorktree is { } worktree)
            await vm.CompareWorktreeFromOriginAsync(worktree);
    }

    private void OnWorktreeCompare(object sender, RoutedEventArgs e)
    {
        if (SelectedWorktree is { } worktree)
            Vm?.CompareWithWorktree(worktree);
    }

    /// <summary>見出しの「⇄ 比較」。左は既定ブランチ、右はいまのワークツリー（＝右側をその場で直せる形）を初期値にする。</summary>
    private async void OnComparePoints(object sender, RoutedEventArgs e)
    {
        if (Vm is not { } vm) return;
        await ComparePointsAsync(vm, DefaultBranchEndpoint(vm), CurrentWorktreeEndpoint(vm));
    }

    /// <summary>行の「2点比較…」。左にその行、右にいまのワークツリー（その行自身なら右は空）。</summary>
    private async void OnWorktreeComparePoints(object sender, RoutedEventArgs e)
    {
        if (Vm is not { } vm || SelectedWorktree is not { } worktree) return;
        var from = GitCompareEndpoint.Worktree(worktree);
        await ComparePointsAsync(vm, from, worktree.IsCurrent ? null : CurrentWorktreeEndpoint(vm));
    }

    private async Task ComparePointsAsync(GitSessionViewModel vm, GitCompareEndpoint? from, GitCompareEndpoint? to)
    {
        if (ComparePointsDialog.Prompt(Window.GetWindow(this), vm.CompareEndpoints(), from, to) is not { } result)
            return;
        await vm.ComparePointsAsync(result.From, result.To);
    }

    private static GitCompareEndpoint? CurrentWorktreeEndpoint(GitSessionViewModel vm)
        => vm.CurrentWorktree is { } current ? GitCompareEndpoint.Worktree(current) : null;

    /// <summary>左の初期値。いまのブランチ以外で main / master があればそれ（「main からどれだけ進んだか」が
    /// いちばん多い問い）。</summary>
    private static GitCompareEndpoint? DefaultBranchEndpoint(GitSessionViewModel vm)
    {
        var locals = vm.BranchInfos.Where(b => !b.IsRemote && !b.IsCurrent).Select(b => b.Name).ToList();
        var name = GitCompareArgs.DefaultBranchCandidates.FirstOrDefault(locals.Contains);
        return name is null ? null : GitCompareEndpoint.Ref(name);
    }

    private void OnBranchCompareWorkingTree(object sender, RoutedEventArgs e)
    {
        if (SelectedBranch is { } branch)
            Vm?.CompareBranchWithWorkingTree(branch, fromMergeBase: false);
    }

    private void OnBranchCompareMergeBase(object sender, RoutedEventArgs e)
    {
        if (SelectedBranch is { } branch)
            Vm?.CompareBranchWithWorkingTree(branch, fromMergeBase: true);
    }

    private void OnCommitCompareWorkingTree(object sender, RoutedEventArgs e)
    {
        if (SelectedCommit is { } row)
            Vm?.CompareCommitWithWorkingTree(row);
    }

    // ===== 開く =====

    private void OnWorktreeOpenWorkspace(object sender, RoutedEventArgs e) => Open(GitWorktreeOpenMode.Workspace);
    private void OnWorktreeAddFolder(object sender, RoutedEventArgs e) => Open(GitWorktreeOpenMode.AddFolder);
    private void OnWorktreeTerminal(object sender, RoutedEventArgs e) => Open(GitWorktreeOpenMode.Terminal);
    private void OnWorktreeExplorer(object sender, RoutedEventArgs e) => Open(GitWorktreeOpenMode.Explorer);
    private void OnWorktreeRunCommand(object sender, RoutedEventArgs e) => Open(GitWorktreeOpenMode.RunCommand);

    private void Open(GitWorktreeOpenMode mode)
    {
        if (SelectedWorktree is { } worktree)
            Vm?.OpenWorktree(worktree, mode);
    }

    private void OnWorktreeCopyPath(object sender, RoutedEventArgs e) => ClipboardText.Set(SelectedWorktree?.Path);

    // ===== 管理 =====

    /// <summary>
    /// 片付け（§24.55）。件数付きで読み直してから窓を開き、選ばれたものを 1 つずつ消す（消すたびに部屋も片付く）。
    /// 未コミットのものは窓で「変更ごと消す」に印を付けたときだけ強制で消す。消えたものが出たら最後に掃除する。
    /// </summary>
    private async void OnWorktreesCleanup(object sender, RoutedEventArgs e)
    {
        if (Vm is not { } vm) return;
        await vm.RefreshWorktreesAsync();
        if (WorktreeCleanupDialog.Prompt(Window.GetWindow(this), vm) is not { } result)
            return;
        var removed = 0;
        var failed = new List<string>();
        var vanished = false;
        // 入れ子は内側から消す（中に残っていると外側を消さない）。
        foreach (var worktree in result.Worktrees.OrderByDescending(w => w.Path.Length))
        {
            if (worktree.IsPrunable)
            {
                vanished = true;
                continue;
            }
            var outcome = await vm.RemoveWorktreeAsync(worktree, force: result.Force && worktree.IsDirty);
            if (outcome is { Success: true }) removed++;
            else failed.Add($"{worktree.DisplayName}: {outcome?.Message?.Trim() ?? "削除できませんでした"}");
        }
        if (vanished)
            await vm.PruneWorktreesAsync();
        if (failed.Count > 0)
            LoomoMessageBox.Show(Window.GetWindow(this),
                $"{removed} 件を削除しました。消せなかったもの：{Environment.NewLine}{Environment.NewLine}"
                + string.Join(Environment.NewLine, failed),
                "ワークツリーの片付け", MessageBoxButton.OK, MessageBoxImage.Warning);
        await vm.RefreshWorktreesAsync();
    }

    private void OnWorktreesRestore(object sender, RoutedEventArgs e) => Vm?.RequestWorktreeRestore();

    private async void OnWorktreesPrune(object sender, RoutedEventArgs e)
    {
        if (Vm is { } vm) await vm.PruneWorktreesAsync();
    }

    private async void OnWorktreeLock(object sender, RoutedEventArgs e)
    {
        if (Vm is not { } vm || SelectedWorktree is not { } worktree) return;
        var reason = PromptGitOperation(new GitOperationPrompt(
            "ワークツリーのロック",
            $"{worktree.DisplayName} をロックします。理由（任意）：\n" +
            "ロック中は「掃除」で消されず、うっかり削除もできなくなります（外付けドライブ等に置いたとき向け）。",
            AllowEmpty: true));
        if (reason is null) return;
        await vm.LockWorktreeAsync(worktree, reason);
    }

    /// <summary>フォルダーが消えた（動かした）ワークツリーを、動かした先を選んで繋ぎ直す（§24.75）。</summary>
    private async void OnWorktreeRepair(object sender, RoutedEventArgs e)
    {
        if (Vm is not { } vm || SelectedWorktree is not { IsPrunable: true } worktree)
            return;
        var parent = System.IO.Path.GetDirectoryName(worktree.Path);
        var picker = new Microsoft.Win32.OpenFolderDialog
        {
            Title = $"「{worktree.DisplayName}」を動かした先のフォルダーを選択",
            InitialDirectory = parent is not null && System.IO.Directory.Exists(parent) ? parent : "",
        };
        if (picker.ShowDialog(Window.GetWindow(this)) != true)
            return;
        if (await vm.RepairWorktreeAsync(worktree, picker.FolderName) is { } problem)
            LoomoMessageBox.Show(Window.GetWindow(this), problem, "ワークツリーを繋ぎ直す", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    private async void OnWorktreeUnlock(object sender, RoutedEventArgs e)
    {
        if (Vm is { } vm && SelectedWorktree is { } worktree)
            await vm.UnlockWorktreeAsync(worktree);
    }

    /// <summary>
    /// 削除。未コミットの変更があるときは、それが消えることを警告してから強制で消す
    /// （git は変更のあるワークツリーを --force なしでは消さない）。ブランチは残す——ブランチの削除は
    /// ブランチ一覧の仕事で、ここで一緒に消すと「ワークツリーを片付けたら作業も消えた」になる。
    /// </summary>
    private async void OnWorktreeRemove(object sender, RoutedEventArgs e)
    {
        if (Vm is not { } vm || SelectedWorktree is not { } worktree) return;
        if (!worktree.CanRemove || worktree.IsCurrent)
            return;
        if (worktree.IsLocked)
        {
            LoomoMessageBox.Show(Window.GetWindow(this),
                $"{worktree.DisplayName} はロックされています。先に「ロック解除」してください。",
                "ワークツリーの削除", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (await vm.NestedWorktreeProblemAsync(worktree) is { } nested)
        {
            LoomoMessageBox.Show(Window.GetWindow(this), nested, "ワークツリーの削除", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var branchNote = worktree.Branch is { } branch ? $"\nブランチ「{branch}」は残ります。" : "";
        var dirty = worktree.IsDirty;
        var message = dirty
            ? $"{worktree.DisplayName} には未コミットの変更が {worktree.ChangeCount} 件あります。\n" +
              $"30 日のあいだは「消したワークツリーを戻す…」で変更ごと戻せます（無視されたファイルは戻りません）。\n\n{worktree.Path}{branchNote}\n\n削除しますか？"
            : $"{worktree.DisplayName} を削除しますか？\nフォルダーごと消えます。\n\n{worktree.Path}{branchNote}";
        if (!ConfirmGitOperation(new GitOperationConfirmation("ワークツリーの削除", message,
                dirty ? GitConfirmationSeverity.Warning : GitConfirmationSeverity.Question)))
            return;

        var result = await vm.RemoveWorktreeAsync(worktree, force: dirty);
        // 一覧の件数が古かった（数えた後に向こうで編集された）ときは git が拒むので、改めて聞く。
        if (result is { Success: false } && !dirty && GitWorktreeArgs.RemoveNeedsForce(result.Message)
            && ConfirmGitOperation(new GitOperationConfirmation("ワークツリーの削除",
                $"{worktree.DisplayName} に未コミットの変更か未追跡のファイルがあります。\n" +
                "それらごと削除しますか？（30 日のあいだは「消したワークツリーを戻す…」で戻せます）", GitConfirmationSeverity.Warning)))
            await vm.RemoveWorktreeAsync(worktree, force: true);
    }

    /// <summary>ワークツリーの項目を行の状態に合わせる（押せるのに何も起きない項目を作らない）。</summary>
    private void PrepareWorktreeMenu(GitWorktreeInfo worktree)
    {
        var other = !worktree.IsCurrent && worktree.Exists;
        WorktreeMenuCompareFromOrigin.IsEnabled = worktree.Exists && !worktree.IsBare;
        WorktreeMenuCompare.IsEnabled = other;
        WorktreeMenuOpenWorkspace.IsEnabled = other;
        WorktreeMenuAddFolder.IsEnabled = other;
        WorktreeMenuTerminal.IsEnabled = worktree.Exists;
        WorktreeMenuRunCommand.IsEnabled = worktree.Exists && !worktree.IsBare;
        WorktreeMenuExplorer.IsEnabled = worktree.Exists;
        WorktreeMenuLock.Visibility = !worktree.IsLocked && !worktree.IsMain ? Visibility.Visible : Visibility.Collapsed;
        WorktreeMenuUnlock.Visibility = worktree.IsLocked ? Visibility.Visible : Visibility.Collapsed;
        WorktreeMenuRemove.IsEnabled = worktree.CanRemove && !worktree.IsCurrent;
        WorktreeMenuRepair.Visibility = worktree.IsPrunable ? Visibility.Visible : Visibility.Collapsed;
    }
}
