using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.Services;

namespace sk0ya.Loomo.App.Services;

/// <summary>Git の操作の確認と入力。コミット・ブランチのメニューで同じ見た目を使う。</summary>
internal sealed record GitDialogs(Func<Window?> Owner)
{
    public bool Confirm(string title, string message, bool warning = true)
        => Dialogs.Message(Owner(), message, title, MessageBoxButton.YesNo,
            warning ? MessageBoxImage.Warning : MessageBoxImage.Question) == MessageBoxResult.Yes;

    public string? Prompt(string title, string message, string initial = "", bool allowEmpty = false, bool multiline = false)
        => Dialogs.Prompt(Owner(), title, message, initial, allowEmpty: allowEmpty, multiline: multiline);

    public void Problem(string title, string message)
        => Dialogs.Message(Owner(), message, title, MessageBoxButton.OK, MessageBoxImage.Warning);
}

/// <summary>
/// コミットの操作：右クリックの並び・確認の文面・git の呼び出し。よく押す順（見る→ここから作る→取り込む→外へ出す）に上から並べ、
/// 履歴が書き換わるものは誤って押しにくい最下段へまとめる。操作ログ（<c>GitReflogView</c>）も同じ操作を使う。
/// </summary>
internal sealed class GitCommitMenu(
    Func<GitSessionViewModel?> viewModel,
    GitDialogs dialogs,
    Func<IReadOnlyList<RebasePlanEntry>, (IReadOnlyList<RebasePlanEntry> Plan, IReadOnlyDictionary<string, string> Messages)?>? rebasePlan = null,
    Func<string, Task>? createWorktree = null)
{
    private GitSessionViewModel Vm => viewModel()!;

    /// <param name="commits">選んでいるコミット（先頭が単独の操作の対象）。</param>
    public IEnumerable<MenuRow?> Rows(IReadOnlyList<GitLogRow> commits)
    {
        if (viewModel() is not { } vm || commits is not [{ Hash: { } hash } row, ..])
            return [];
        var single = commits.Count == 1;
        var gitHub = vm.IsGitHubRepository;
        return
        [
            // いまのブランチが既定ブランチから分かれて入れたコミットをまとめて選ぶ（§24.76）。
            GitBranchOwnCommits.MenuHeader(vm.History.BranchOwnCount, vm.History.BranchOwnBase) is { } own
                ? new(own, () => vm.History.SelectBranchOwnCommitsCommand.Execute(null)) : null,
            new("DIFF ペインで差分を表示（複数選択で範囲比較）", () => vm.OpenDiffForCommits(commits)) { Bold = true },
            // 複数選択は「範囲比較」の意味になるので、1 件のときだけ。右側が作業ツリーそのもの＝その場で直せる。
            single ? new("作業ツリーと比較（このコミット以降の変更すべて）", () => vm.CompareCommitWithWorkingTree(row)) : null,
            row.Author is { Length: > 0 }
                ? new("この作者のコミットだけ表示", () => vm.FilterByAuthor(row)) { Enabled = !vm.IsFilteredByAuthor(row) } : null,
            MenuRow.Separator,
            vm.IsFileHistory && single ? MenuRow.Group("この版のファイル",
                new("エディタで開く", () => vm.OpenFileAtRevisionAsync(row)),
                new("現在のファイルと比較", () => vm.CompareFileWithRevisionAsync(row)),
                new("この版の内容へ戻す…", () => RestoreFileAsync(row))) : null,
            MenuRow.Separator,
            MenuRow.Group("ここから作成",
                new("新しいブランチ…（作成して切り替え）", () => CreateBranchAsync(row)),
                new("タグ…", () => CreateTagAsync(hash)),
                new("ワークツリー…（別の場所で作業）", () => createWorktree!(hash))),
            new("チェックアウト（detached HEAD）", () => CheckoutAsync(row)),
            new("bisect：ここは良かった（いまは悪い）として始める", () => vm.StartBisectFromGoodAsync(hash))
                { ToolTip = "この版といまの HEAD の間で、最初に悪くなったコミットを二分探索で探します（git bisect）" },
            MenuRow.Separator,
            MenuRow.Group("現在のブランチへ取り込む",
                new("チェリーピック", () => RunAsync($"チェリーピック {row.ShortHash}", "cherry-pick", hash)),
                new("チェリーピック（コミットせず作業ツリーへ）",
                    () => RunAsync($"チェリーピック（コミットなし） {row.ShortHash}", "cherry-pick", "--no-commit", hash)),
                MenuRow.Separator,
                new("リバート（打ち消しコミットを作成）", () => RunAsync($"リバート {row.ShortHash}", "revert", "--no-edit", hash)),
                new("リバート（コミットせず作業ツリーへ）",
                    () => RunAsync($"リバート（コミットなし） {row.ShortHash}", "revert", "--no-commit", hash))),
            MenuRow.Separator,
            gitHub ? new("GitHub で開く", () => vm.OpenCommitOnHosting(row)) : null,
            MenuRow.Group("パッチ",
                new("エディタで開く", () => vm.OpenPatchAsync(row)),
                new("クリップボードへコピー", async () => ClipboardText.Set(await vm.GetCommitPatchAsync(row)))),
            MenuRow.Group("コピー",
                new("ハッシュ", () => ClipboardText.Set(hash)),
                new("短縮ハッシュ", () => ClipboardText.Set(row.ShortHash)),
                new("件名", () => ClipboardText.Set(row.Subject)),
                new("作成者", () => ClipboardText.Set(row.Author)),
                new("ハッシュと件名", () => ClipboardText.Set($"{row.ShortHash} {row.Subject}".Trim())),
                // 踏むとこの部屋の Git ペインでこのコミットを選ぶリンク（§24.74）。
                new("このコミットへのリンク（loomo://）", () => vm.RequestCommitLinkCopy(hash, row.Subject)),
                gitHub ? new("GitHub のリンク", () => ClipboardText.Set(vm.CommitHostingUrl(row))) : null),
            MenuRow.Separator,
            MenuRow.Group("履歴を書き換える",
                new("コミットメッセージを修正…", () => RewriteMessageAsync(row)),
                single ? new("ここからインタラクティブリベース…", () => InteractiveRebaseAsync(row)) : null,
                single ? null : new("選択したコミットをスカッシュ（1つにまとめる）…", () => SquashAsync(commits)),
                MenuRow.Separator,
                MenuRow.Group("ここまでリセット", ResetRows(row,
                    "soft（コミットだけ取り消す）", "mixed（ステージも取り消す）", "hard（作業ツリーごと捨てる）…"))),
        ];
    }

    public MenuRow[] ResetRows(GitLogRow row, string soft, string mixed, string hard) =>
    [
        new(soft, () => ResetAsync(row, "soft")),
        new(mixed, () => ResetAsync(row, "mixed")),
        new(hard, () => dialogs.Confirm("リセット (hard)",
            $"{row.ShortHash} まで hard リセットします。作業ツリー・インデックスの変更はすべて失われます。\n実行しますか？")
            ? ResetAsync(row, "hard") : Task.CompletedTask),
    ];

    private Task ResetAsync(GitLogRow row, string mode)
        => RunAsync($"リセット（{mode}）{row.ShortHash}", "reset", $"--{mode}", row.Hash!);

    public Task CreateBranchAsync(GitLogRow row) => CreateBranchAsync(Vm, dialogs, row.Hash, $"コミット {row.ShortHash}");

    public Task CheckoutAsync(GitLogRow row) => RunAsync($"チェックアウト {row.ShortHash}", "checkout", "--detach", row.Hash!);

    /// <summary>ブランチを作って切り替える。<paramref name="start"/> が null なら現在のブランチから。</summary>
    public static async Task CreateBranchAsync(GitSessionViewModel vm, GitDialogs dialogs, string? start, string? startLabel)
    {
        var from = startLabel is null ? "" : startLabel + " から作成する";
        if (dialogs.Prompt("新しいブランチ", $"{from}ブランチ名を入力してください") is { } name && !string.IsNullOrWhiteSpace(name))
            await vm.Commands.CreateBranchAsync(name, start);
    }

    /// <summary>タグ名（必須）→メッセージ（任意）の順に聞いて作る。</summary>
    public async Task CreateTagAsync(string? target)
    {
        var name = dialogs.Prompt("タグを作成", "タグ名を入力してください");
        if (!string.IsNullOrWhiteSpace(name)
            && dialogs.Prompt("タグを作成", "注釈メッセージ（空なら軽量タグ）:", allowEmpty: true) is { } message)
            await Vm.Commands.CreateTagAsync(name, target, message);
    }

    private Task RestoreFileAsync(GitLogRow row) => dialogs.Confirm("この版の内容へ戻す",
        $"{Vm.History.ScopedPath} を {row.ShortHash} の時点の内容へ戻します。\n"
        + "作業ツリーの現在の内容は失われます（履歴は書き換えません）。\n\n実行しますか？")
        ? Vm.RestoreFileAtRevisionAsync(row) : Task.CompletedTask;

    private async Task RewriteMessageAsync(GitLogRow row)
    {
        var current = await Vm.Commands.GetCommitMessageAsync(row);
        var message = dialogs.Prompt("コミットメッセージを修正",
            $"{row.ShortHash} のコミットメッセージを入力してください。\nこのコミット以降の履歴が書き換わります。", current, multiline: true);
        if (message is not null && message != current && await ConfirmRewriteAsync("コミットメッセージを修正", [row],
                $"{row.ShortHash} 以降のコミットは作り直されます（履歴が書き換わります）。\n実行しますか？", alwaysWarn: true))
            await Vm.Commands.RewriteCommitMessageAsync(row, message);
    }

    private async Task InteractiveRebaseAsync(GitLogRow row)
    {
        var (entries, error) = await Vm.Commands.GetRebaseCandidatesAsync(row);
        if (error is not null)
            ToastService.Error(error);
        else if (await ConfirmRewriteAsync("インタラクティブリベース", [row],
                     $"{row.ShortHash} から HEAD までの履歴が書き換わります。実行しますか？") && rebasePlan!(entries) is { } plan)
            await Vm.Commands.InteractiveRebaseAsync(row.Hash!, plan.Plan, plan.Messages);
    }

    private async Task SquashAsync(IReadOnlyList<GitLogRow> rows)
    {
        var message = dialogs.Prompt("スカッシュ後のコミットメッセージ", "スカッシュ後に使用するコミットメッセージを編集してください。",
            await Vm.GetCombinedCommitMessageAsync(rows), multiline: true);
        if (message is not null && await ConfirmRewriteAsync("スカッシュ", rows,
                $"選択した {rows.Count} 件のコミットを1つにまとめます。コミットは作り直されます（履歴が書き換わります）。\n実行しますか？"))
            await Vm.Commands.SquashAsync(rows, message);
    }

    /// <summary>「コミットから外す」の相手。1 コミットの詳細を出しているときだけ（範囲の詳細では対象が決まらない）。</summary>
    public GitLogRow? UncommitTarget
        => viewModel()?.History is { SelectedRange: null, SelectedLogRow: { Hash: not null } row } ? row : null;

    /// <summary>詳細に出しているコミットから、選んだファイルの変更を外して作業ツリーへ戻す（§24.62）。</summary>
    public async Task UncommitFilesAsync(IReadOnlyList<string> paths)
    {
        if (paths.Count == 0 || UncommitTarget is not { } row)
            return;
        var what = paths.Count == 1 ? paths[0] : $"{paths.Count} ファイル";
        if (await ConfirmRewriteAsync("このコミットから外す", [row],
                $"{what} の変更を {row.ShortHash} から外し、作業ツリーへ戻します（ステージはしません）。\n"
                + $"{row.ShortHash} 以降のコミットは作り直されます（履歴が書き換わります）。\n\n実行しますか？", alwaysWarn: true))
            await Vm.Commands.UncommitPathsAsync(row, paths);
    }

    /// <summary>履歴を書き換える前の確認。プッシュ済みのコミットが混じるなら、先頭でそう言う（§24.78）。</summary>
    private async Task<bool> ConfirmRewriteAsync(string title, IEnumerable<GitLogRow> rows, string message, bool alwaysWarn = false)
    {
        var published = await Vm.Commands.PublishedWarningAsync(rows.Select(r => r.Hash));
        return dialogs.Confirm(title, GitPublishedHistory.Prefix(published, message), alwaysWarn || published is not null);
    }

    private Task RunAsync(string label, params string[] arguments) => Vm.Commands.RunAsync(label, arguments);
}
