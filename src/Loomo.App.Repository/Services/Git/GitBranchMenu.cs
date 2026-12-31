using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.App.Views;
using sk0ya.Loomo.Services;

namespace sk0ya.Loomo.App.Services;

/// <summary>
/// ブランチの列の操作：行（ブランチ・ワークツリー・タグ・サブモジュール）の右クリックの並び・確認の文面・git の呼び出し。
/// Git ペインとブランチ切替ポップアップが使う。並びはよく使うものから、取り返しのつかない削除は誤って押しにくい最下段。
/// </summary>
/// <param name="closing">ダイアログを出す・git を走らせる前にすること（ポップアップを閉じる）。</param>
internal sealed class GitBranchMenu(
    Func<GitSessionViewModel?> viewModel,
    GitDialogs dialogs,
    Action? closing = null,
    Func<string?, string?, Task>? createWorktree = null,
    Func<GitCompareEndpoint?, GitCompareEndpoint?, Task>? comparePoints = null)
{
    private GitSessionViewModel Vm => viewModel()!;

    // ===== 行の右クリック =====

    /// <summary>Git ペインのツリーの行。見出し・フォルダーでは空（メニューを出さない）。</summary>
    public IEnumerable<MenuRow?> TreeRows(BranchTreeNode node) => viewModel() is null ? [] : node switch
    {
        { Branch: { } branch } => BranchRows(branch, node.Worktree),
        { Tag: { } tag } => TagRows(tag),
        { Submodule: { } submodule } => SubmoduleRows(submodule),
        { IsWorktreeItem: true, Worktree: { } worktree } => WorktreeRows(worktree),
        _ => [],
    };

    private MenuRow?[] BranchRows(GitBranchInfo branch, GitWorktreeInfo? worktree) =>
    [
        new("このブランチのコミットを表示", () => Vm.ShowBranchLogAsync(branch)),
        MenuRow.Group("作業ツリーと比較",
            new("このブランチと比較", () => Vm.CompareBranchWithWorkingTree(branch, fromMergeBase: false)),
            new("分岐点と比較（自分が入れた変更だけ）", () => Vm.CompareBranchWithWorkingTree(branch, fromMergeBase: true))),
        // このブランチを置いているワークツリー（別の場所）。ワークツリーそのものの行では、同じ並びがいちばん上の段に出る。
        worktree is null ? null : MenuRow.Group($"ワークツリー（{worktree.FolderName}）", WorktreeRows(worktree)),
        MenuRow.Separator,
        new("チェックアウト", () => CheckoutAsync(branch)) { Enabled = !branch.IsCurrent },
        MenuRow.Group("現在のブランチへマージ",
            new("可能ならFast-forward（git の既定）", () => MergeAsync(branch, GitMergeStrategy.Default)),
            new("Fast-forwardのみでマージ", () => MergeAsync(branch, GitMergeStrategy.FastForwardOnly)),
            new("マージコミットを作成してマージ", () => MergeAsync(branch, GitMergeStrategy.NoFastForward)),
            new("スカッシュマージ（コミットは別途実行）", () => MergeAsync(branch, GitMergeStrategy.Squash)))
            with { Enabled = !branch.IsCurrent },
        ..SyncRows(branch),
        new("ここから新しいブランチを作成…", () => CreateBranchAsync(branch)),
        // git は同じブランチを 2 か所に置けないので、既に置いているブランチには出さない。
        worktree is null && !branch.IsRemote
            ? new("ワークツリーとして別の場所に置く…", () => createWorktree!(null, branch.Name)) : null,
        ..LastRows(branch, "Del"),
    ];

    /// <summary>ブランチ切替ポップアップの行。</summary>
    public IEnumerable<MenuRow?> SwitcherRows(BranchTreeNode node, Func<GitBranchInfo, Task> checkout)
        => viewModel() is null || node.Branch is not { } branch ? [] :
        [
            new("チェックアウト", () => checkout(branch)) { Enabled = !branch.IsCurrent },
            new("現在のブランチへマージ", () => MergeAsync(branch, GitMergeStrategy.Default)) { Enabled = !branch.IsCurrent },
            ..SyncRows(branch),
            new("ここから新しいブランチを作成…", () => CreateBranchAsync(branch)),
            ..LastRows(branch, null),
        ];

    private MenuRow[] SyncRows(GitBranchInfo branch)
    {
        var canPush = !branch.IsRemote && Vm.HasRemote;
        var tracked = !branch.IsRemote && branch.Upstream is not null;
        return
        [
            new("現在のブランチをこのブランチへリベース", () => RebaseAsync(branch)) { Enabled = !branch.IsCurrent },
            MenuRow.Separator,
            new("プル", () => RunAsync($"{branch.Name} をプル", git => git.Branches.PullBranchAsync(branch))) { Enabled = tracked && Vm.HasRemote },
            new("プッシュ", () => PushAsync(branch, force: false)) { Enabled = canPush },
            new("強制プッシュ（--force-with-lease）…", () => PushAsync(branch, force: true)) { Enabled = canPush },
            MenuRow.Separator,
            new("上流を設定…", () => SetUpstreamAsync(branch)) { Enabled = canPush },
            new("上流を解除", () => RunAsync($"{branch.Name} の上流を解除", git => git.Branches.UnsetUpstreamAsync(branch.Name))) { Enabled = tracked },
            MenuRow.Separator,
        ];
    }

    private MenuRow?[] LastRows(GitBranchInfo branch, string? deleteKey) =>
    [
        new("ブランチ名をコピー", () => { ClipboardText.Set(branch.Name); closing?.Invoke(); }),
        MenuRow.Separator,
        new("削除", () => DeleteAsync(branch)) { Enabled = !branch.IsCurrent && !branch.IsRemote, Gesture = deleteKey },
        branch.IsRemote ? new("リモートから削除…", () => DeleteRemoteAsync(branch)) : null,
    ];

    private MenuRow[] TagRows(GitTagInfo tag) =>
    [
        new("チェックアウト（detached）", () => Vm.Commands.RunAsync($"チェックアウト {tag.Name}", "checkout", "--detach", tag.Name)),
        new("プッシュ", () => Vm.Commands.RunAsync($"タグ {tag.Name} をプッシュ", "push", "origin", tag.Name)),
        new("タグ名をコピー", () => ClipboardText.Set(tag.Name)),
        MenuRow.Separator,
        new("削除", () => dialogs.Confirm("タグ削除", $"タグ {tag.Name} を削除しますか？")
            ? RunAsync($"タグ削除 {tag.Name}", git => git.Branches.DeleteTagAsync(tag.Name)) : Task.CompletedTask),
    ];

    private MenuRow[] SubmoduleRows(GitSubmoduleInfo submodule) =>
    [
        new("初期化", () => RunAsync($"サブモジュール初期化 {submodule.Path}", git => git.SubmoduleInitAsync(submodule.Path))),
        new("更新", () => RunAsync($"サブモジュール更新 {submodule.Path}", git => git.Submodules.UpdateAsync(submodule.Path))),
        MenuRow.Separator,
        new("パスをコピー", () => ClipboardText.Set(submodule.Path)),
    ];

    private MenuRow?[] WorktreeRows(GitWorktreeInfo worktree)
    {
        var other = !worktree.IsCurrent && worktree.Exists;
        return
        [
            // いちばん多い問い（このワークツリーで何を変えたか）。元＝作ったときの起点、記録が無ければ reflog、それも無ければ既定ブランチ。
            new("ブランチ元から入れた変更", () => Vm.CompareWorktreeFromOriginAsync(worktree))
            {
                Bold = true, Enabled = worktree.Exists && !worktree.IsBare,
                ToolTip = "ブランチ元との分岐点から、このワークツリーの作業中の状態（未コミット込み）まで",
            },
            new("作業ツリーと比較（向こうの作業中の状態）", () => Vm.CompareWithWorktree(worktree)) { Enabled = other },
            // 左にその行、右にいまのワークツリー（その行自身なら右は空）。
            new("2点比較…", () => comparePoints!(GitCompareEndpoint.Worktree(worktree), worktree.IsCurrent ? null : CurrentWorktree())),
            MenuRow.Separator,
            Open("ワークスペースとして開く", GitWorktreeOpenMode.Workspace, other),
            Open("今のワークスペースにフォルダーとして追加", GitWorktreeOpenMode.AddFolder, other),
            Open("ターミナルでこの場所へ移動", GitWorktreeOpenMode.Terminal, worktree.Exists),
            Open("このワークツリーでコマンドを実行…", GitWorktreeOpenMode.RunCommand, worktree.Exists && !worktree.IsBare)
                with { ToolTip = "ここを場所にした新しいターミナルのタブで回し、結果（✓／✗）を行に出す。コマンドはリポジトリごとに覚える" },
            Open("エクスプローラーで開く", GitWorktreeOpenMode.Explorer, worktree.Exists),
            new("パスをコピー", () => ClipboardText.Set(worktree.Path)),
            MenuRow.Separator,
            !worktree.IsLocked && !worktree.IsMain ? new("ロック…（掃除・削除から守る）", () => LockAsync(worktree)) : null,
            worktree.IsLocked ? new("ロック解除", () => RunAsync(
                $"ワークツリーのロック解除 {worktree.DisplayName}", git => git.Worktrees.UnlockAsync(worktree.Path))) : null,
            // フォルダーを動かして見失ったものを、動かした先で繋ぎ直す（§24.75）。
            worktree.IsPrunable ? new("動かした先を選んで繋ぎ直す…", () => RepairAsync(worktree)) : null,
            new("ワークツリーを削除…（ブランチは残る）", () => RemoveWorktreeAsync(worktree))
                { Enabled = worktree.CanRemove && !worktree.IsCurrent },
        ];

        MenuRow Open(string header, GitWorktreeOpenMode mode, bool enabled)
            => new(header, () => Vm.OpenWorktree(worktree, mode)) { Enabled = enabled };
    }

    // ===== 現在のブランチの同期 =====

    public MenuRow[] PullRows() =>
    [
        new("マージで取り込む（既定）", () => Vm.Commands.PullAsync(GitPullMode.Merge)),
        new("リベースで取り込む（--rebase）", () => Vm.Commands.PullAsync(GitPullMode.Rebase)),
        new("早送りできるときだけ（--ff-only）", () => Vm.Commands.PullAsync(GitPullMode.FastForwardOnly)),
    ];

    /// <summary>強制プッシュの相手は上流（表示が無ければ現在ブランチ）で、選んでいる行とは関係がない。</summary>
    public MenuRow[] PushRows() =>
    [
        new("プッシュ（既定）", () => Vm.Commands.PushAsync()),
        new("強制プッシュ（--force-with-lease）…", () =>
        {
            closing?.Invoke();
            return GitBranchDialogs.ConfirmForcePush(dialogs.Owner(), Vm.UpstreamLabel.Length > 0 ? Vm.UpstreamLabel : "現在のブランチ")
                ? RunAsync("強制プッシュ", git => git.Branches.PushAsync(force: true)) : Task.CompletedTask;
        }),
    ];

    // ===== 操作 =====

    /// <summary>別のワークツリーが持っているブランチは git がチェックアウトさせない——そこへ移る（§24.17.1）。</summary>
    public bool OpenHolder(GitBranchInfo branch)
    {
        if (Vm.WorktreeHolding(branch) is not { } holder)
            return false;
        closing?.Invoke();
        Vm.OpenWorktree(holder, GitWorktreeOpenMode.Workspace);
        return true;
    }

    private Task CheckoutAsync(GitBranchInfo branch)
        => OpenHolder(branch) ? Task.CompletedTask : Vm.Commands.CheckoutBranchAsync(branch);

    /// <summary>マージの前に衝突を予告し（§24.88）、衝突するときだけ続けるかを聞く。早送りだけなら衝突は起きないので引かない。</summary>
    private async Task MergeAsync(GitBranchInfo branch, GitMergeStrategy strategy)
    {
        closing?.Invoke();
        if (strategy == GitMergeStrategy.FastForwardOnly
            || GitMergeForecastMessage.MergeConfirmation(
                branch.Name, await Vm.Commands.ForecastBranchConflictsAsync(branch.Name)) is not { } message
            || dialogs.Confirm("マージすると衝突します", message))
            await Vm.Commands.MergeAsync(branch, strategy);
    }

    private async Task RebaseAsync(GitBranchInfo branch)
    {
        closing?.Invoke();
        var published = await Vm.Commands.PublishedWarningForRebaseAsync(branch.Name);
        var conflicts = GitMergeForecastMessage.RebaseNote(await Vm.Commands.ForecastBranchConflictsAsync(branch.Name));
        var message = $"現在のブランチを {branch.Name} の上へリベースします。コミットは作り直されます（履歴が書き換わります）。"
            + (conflicts is null ? "" : "\n\n" + conflicts) + "\n実行しますか？";
        if (dialogs.Confirm("リベース", GitPublishedHistory.Prefix(published, message), published is not null || conflicts is not null))
            await RunAsync($"{branch.Name} へリベース", git => git.Rebases.RebaseAsync(branch.Name));
    }

    private async Task PushAsync(GitBranchInfo branch, bool force)
    {
        closing?.Invoke();
        if (!force || GitBranchDialogs.ConfirmForcePush(dialogs.Owner(), branch.Name))
            await RunAsync(force ? $"{branch.Name} を強制プッシュ" : $"{branch.Name} をプッシュ",
                git => git.Branches.PushBranchAsync(branch, Vm.RemoteLabel, force));
    }

    private async Task SetUpstreamAsync(GitBranchInfo branch)
    {
        closing?.Invoke();
        if (GitBranchDialogs.PromptUpstream(dialogs.Owner(), Vm, branch) is { } upstream && !string.IsNullOrWhiteSpace(upstream))
            await RunAsync($"{branch.Name} の上流を {upstream} に設定", git => git.Branches.SetUpstreamAsync(branch.Name, upstream));
    }

    /// <summary>ブランチを作って切り替える。<paramref name="start"/> が無ければ現在のブランチから。</summary>
    public async Task CreateBranchAsync(GitBranchInfo? start)
    {
        closing?.Invoke();
        await GitCommitMenu.CreateBranchAsync(Vm, dialogs, start?.Name, start?.Name);
    }

    public async Task DeleteAsync(GitBranchInfo branch)
    {
        closing?.Invoke();
        if (!dialogs.Confirm("ブランチ削除", $"ブランチ {branch.Name} を削除しますか？"))
            return;
        if (await Vm.Commands.DeleteBranchAsync(branch, force: false) is { Success: false } result
            && GitBranchDialogs.RequiresForceDelete(result.Message)
            && dialogs.Confirm("ブランチの強制削除",
                $"{branch.Name} はマージされていないコミットを含みます。強制削除（-D）しますか？\nコミットが失われる可能性があります。"))
            await Vm.Commands.DeleteBranchAsync(branch, force: true);
    }

    /// <summary>ローカルの削除と取り違えないよう、リモートから消えることを言って確かめる。</summary>
    private async Task DeleteRemoteAsync(GitBranchInfo branch)
    {
        closing?.Invoke();
        if (dialogs.Confirm("リモートブランチの削除", $"リモート上のブランチ {branch.Name} を削除します。\n"
                + "リモートから消えるため、他の人の作業にも影響します。\n\n実行しますか？"))
            await RunAsync($"リモートから削除 {branch.Name}", git => git.Branches.DeleteRemoteBranchAsync(branch.Name));
    }

    public GitCompareEndpoint? CurrentWorktree()
        => Vm.CurrentWorktree is { } current ? GitCompareEndpoint.Worktree(current) : null;

    private async Task LockAsync(GitWorktreeInfo worktree)
    {
        if (dialogs.Prompt("ワークツリーのロック", $"{worktree.DisplayName} をロックします。理由（任意）：\n"
                + "ロック中は「掃除」で消されず、うっかり削除もできなくなります（外付けドライブ等に置いたとき向け）。",
                allowEmpty: true) is { } reason)
            await RunAsync($"ワークツリーのロック {worktree.DisplayName}", git => git.Worktrees.LockAsync(worktree.Path, reason));
    }

    private async Task RepairAsync(GitWorktreeInfo worktree)
    {
        var parent = Path.GetDirectoryName(worktree.Path);
        var picker = new Microsoft.Win32.OpenFolderDialog
        {
            Title = $"「{worktree.DisplayName}」を動かした先のフォルダーを選択",
            InitialDirectory = Directory.Exists(parent) ? parent : "",
        };
        if (picker.ShowDialog(dialogs.Owner()) == true
            && await Vm.RepairWorktreeAsync(worktree, picker.FolderName) is { } problem)
            dialogs.Problem("ワークツリーを繋ぎ直す", problem);
    }

    /// <summary>
    /// 未コミットの変更があるときは、それが消えることを警告してから強制で消す（git は変更のあるワークツリーを --force なしでは
    /// 消さない）。ブランチは残す——一緒に消すと「ワークツリーを片付けたら作業も消えた」になる。
    /// </summary>
    private async Task RemoveWorktreeAsync(GitWorktreeInfo worktree)
    {
        const string title = "ワークツリーの削除";
        if (worktree.IsLocked)
        {
            Dialogs.Message(dialogs.Owner(), $"{worktree.DisplayName} はロックされています。先に「ロック解除」してください。",
                title, MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (await Vm.NestedWorktreeProblemAsync(worktree) is { } nested)
        {
            dialogs.Problem(title, nested);
            return;
        }

        var branchNote = worktree.Branch is { } branch ? $"\nブランチ「{branch}」は残ります。" : "";
        var dirty = worktree.IsDirty;
        var message = dirty
            ? $"{worktree.DisplayName} には未コミットの変更が {worktree.ChangeCount} 件あります。\n"
              + $"30 日のあいだは「消したワークツリーを戻す…」で変更ごと戻せます（無視されたファイルは戻りません）。\n\n{worktree.Path}{branchNote}\n\n削除しますか？"
            : $"{worktree.DisplayName} を削除しますか？\nフォルダーごと消えます。\n\n{worktree.Path}{branchNote}";
        if (!dialogs.Confirm(title, message, dirty))
            return;

        // 一覧の件数が古かった（数えた後に向こうで編集された）ときは git が拒むので、改めて聞く。
        if (await Vm.RemoveWorktreeAsync(worktree, force: dirty) is { Success: false } result && !dirty
            && GitWorktreeArgs.RemoveNeedsForce(result.Message)
            && dialogs.Confirm(title, $"{worktree.DisplayName} に未コミットの変更か未追跡のファイルがあります。\n"
                + "それらごと削除しますか？（30 日のあいだは「消したワークツリーを戻す…」で戻せます）"))
            await Vm.RemoveWorktreeAsync(worktree, force: true);
    }

    private Task RunAsync(string label, Func<GitService, Task<GitCommandResult>> operation)
    {
        closing?.Invoke();
        return Vm.Commands.RunAsync(label, operation);
    }
}
