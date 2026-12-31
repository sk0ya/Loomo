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
    private async Task CreateWorktreeAsync(string? startPoint = null, string? existingBranch = null)
    {
        if (Vm is not { } vm) return;
        var carry = await vm.LoadWorktreeCarryEntriesAsync();
        if (WorktreeCreateDialog.Prompt(Window.GetWindow(this), vm, startPoint, existingBranch, carry) is not { } result)
            return;
        await vm.CreateWorktreeAsync(result.Request, result.OpenAfter, result.CarryOver);
    }

    private async Task ComparePointsAsync(GitCompareEndpoint? from, GitCompareEndpoint? to)
    {
        if (Vm is { } vm && ComparePointsDialog.Prompt(Window.GetWindow(this), vm.CompareEndpoints(), from, to) is { } result)
            await vm.ComparePointsAsync(result.From, result.To);
    }

    /// <summary>左の初期値。いまのブランチ以外で main / master があればそれ（「main からどれだけ進んだか」が
    /// いちばん多い問い）。</summary>
    private static GitCompareEndpoint? DefaultBranchEndpoint(GitSessionViewModel vm)
    {
        var locals = vm.BranchInfos.Where(b => !b.IsRemote && !b.IsCurrent).Select(b => b.Name).ToList();
        var name = GitCompareArgs.DefaultBranchCandidates.FirstOrDefault(locals.Contains);
        return name is null ? null : GitCompareEndpoint.Ref(name);
    }

    /// <summary>
    /// 片付け（§24.55）。件数付きで読み直してから窓を開き、選ばれたものを 1 つずつ消す（消すたびに部屋も片付く）。
    /// 未コミットのものは窓で「変更ごと消す」に印を付けたときだけ強制で消す。消えたものが出たら最後に掃除する。
    /// </summary>
    private async Task CleanUpWorktreesAsync()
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
}
