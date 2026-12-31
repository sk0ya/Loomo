using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.Services;

namespace sk0ya.Loomo.App.Services;

/// <param name="IsRoutine">「〜が完了しました。」だけの、しばらくしたら消してよい知らせ。</param>
public sealed record GitOperationStatus(bool IsBusy, bool IsError, string Message, bool IsRoutine = false);

/// <summary>切替がローカル変更で止まったときの選択（§24.99）。</summary>
public enum CheckoutRefusalChoice
{
    Cancel,
    /// <summary>変更をスタッシュに退避して切り替える。</summary>
    Stash,
    /// <summary>変更を持ったまま切り替える（<c>git checkout -m</c>）。</summary>
    Carry,
}

/// <summary>Git セッションの更新系操作と実行状態を扱う Command Handler。</summary>
public sealed class GitSessionCommandHandler
{
    private readonly GitService _git;
    private int _busy;

    public GitSessionCommandHandler(GitService git) => _git = git;

    public event EventHandler<GitOperationStatus>? StatusChanged;

    public Task<GitCommandResult?> FetchAsync() => RunAsync("フェッチ", _git.Branches.FetchAsync);
    public Task<GitCommandResult?> PullAsync() => RunAsync("プル", _git.Branches.PullAsync);

    /// <summary>取り込み方を指定してプルする（マージ／リベース／早送りのみ）。</summary>
    public Task<GitCommandResult?> PullAsync(GitPullMode mode) =>
        RunAsync(PullLabel(mode), () => _git.Branches.PullAsync(mode));

    public Task<GitCommandResult?> PushAsync() => RunAsync("プッシュ", _git.Branches.PushAsync);

    /// <summary>作業ツリーのファイルをそのコミット時点の内容へ戻す。</summary>
    public Task<GitCommandResult?> RestoreFileAtRevisionAsync(
        string hash, string shortHash, string relativePath, string? renamedTo = null) =>
        RunAsync($"{renamedTo ?? relativePath} を {shortHash} の内容へ戻す",
            () => _git.Diffs.RestoreFileAtRevisionAsync(hash, relativePath, renamedTo));

    private static string PullLabel(GitPullMode mode) => mode switch
    {
        GitPullMode.Rebase => "プル（リベース）",
        GitPullMode.FastForwardOnly => "プル（早送りのみ）",
        _ => "プル",
    };

    /// <summary>
    /// ブランチへ切り替える。ローカル変更が切替先とぶつかって止まったら、<see cref="LocalChangesBlockCheckout"/> に
    /// 「退避して切り替える／持って切り替える／やめる」を聞いて、選ばれた方でやり直す（§24.99）。
    /// </summary>
    public async Task<GitCommandResult?> CheckoutBranchAsync(GitBranchInfo branch)
    {
        var label = $"チェックアウト {branch.Name}";
        var track = branch.IsRemote;
        var result = await RunAsync(label,
            () => track ? _git.Branches.CheckoutTrackAsync(branch.Name) : _git.Branches.CheckoutAsync(branch.Name));
        if (result is not { Success: false } || LocalChangesBlockCheckout is not { } ask
            || GitRefusal.CheckoutBlockingFiles(result.Error, out var untracked) is not { } files)
            return result;
        return ask(branch.Name, files, untracked) switch
        {
            CheckoutRefusalChoice.Stash => await RunAsync($"{label}（変更を退避）",
                () => _git.Branches.CheckoutStashingAsync(branch.Name, track)),
            CheckoutRefusalChoice.Carry => await RunAsync($"{label}（変更を持っていく）",
                () => _git.Branches.CheckoutCarryingAsync(branch.Name, track)),
            _ => result,
        };
    }

    /// <summary>切替がローカル変更で止まったときに人へ聞く口（ブランチ名・ぶつかったファイル・追跡していないファイルか）。
    /// ダイアログは App の責務なので外から渡す。null なら聞かずに git の文面のまま返す。</summary>
    public Func<string, IReadOnlyList<string>, bool, CheckoutRefusalChoice>? LocalChangesBlockCheckout { get; set; }
    public Task<GitCommandResult?> CreateBranchAsync(string name, string? startPoint = null) =>
        RunAsync($"ブランチ作成 {name}", () => _git.Branches.CreateBranchAsync(name, startPoint));
    public Task<GitCommandResult?> DeleteBranchAsync(GitBranchInfo branch, bool force) =>
        RunAsync($"ブランチ削除 {branch.Name}", () => _git.Branches.DeleteBranchAsync(branch.Name, force));

    public Task<GitCommandResult?> MergeAsync(
        GitBranchInfo branch, GitMergeStrategy strategy = GitMergeStrategy.Default)
    {
        var label = strategy switch
        {
            GitMergeStrategy.FastForwardOnly => $"{branch.Name} をFast-forwardのみでマージ",
            GitMergeStrategy.NoFastForward => $"{branch.Name} をマージコミットを作成してマージ",
            GitMergeStrategy.Squash => $"{branch.Name} をスカッシュマージ",
            _ => $"{branch.Name} をマージ",
        };
        return RunAsync(label, async () =>
        {
            var result = await _git.Merges.MergeAsync(branch.Name, strategy);
            return strategy == GitMergeStrategy.Squash
                ? result with { Note = $"{label}してステージしました。内容を確認してコミットしてください。" } : result;
        });
    }

    public Task<(IReadOnlyList<RebasePlanEntry> Entries, string? Error)> GetRebaseCandidatesAsync(GitLogRow row) =>
        row.Hash is null
            ? Task.FromResult<(IReadOnlyList<RebasePlanEntry>, string?)>((Array.Empty<RebasePlanEntry>(), null))
            : _git.GetRebaseCandidatesAsync(row.Hash);
    public Task<GitCommandResult?> InteractiveRebaseAsync(string fromHash, IReadOnlyList<RebasePlanEntry> plan,
        IReadOnlyDictionary<string, string> messages) =>
        RunAsync("インタラクティブリベース", () => _git.Rebases.InteractiveRebaseAsync(fromHash, plan, messages));

    public Task<GitCommandResult?> CreateTagAsync(string name, string? target, string? message) =>
        RunAsync($"タグ作成 {name}", () => _git.Branches.CreateTagAsync(name, target,
            string.IsNullOrWhiteSpace(message) ? null : message));

    public Task<GitCommandResult?> AddWorktreeAsync(GitWorktreeAddRequest request) =>
        RunAsync($"ワークツリー作成 {Path.GetFileName(request.Path)}", () => _git.Worktrees.AddAsync(request));
    public Task<GitCommandResult?> RemoveWorktreeAsync(GitWorktreeInfo worktree, bool force) =>
        RunAsync($"ワークツリー削除 {worktree.DisplayName}", () => _git.Worktrees.RemoveAsync(worktree.Path, force));
    public Task<GitCommandResult?> PruneWorktreesAsync() => RunAsync("ワークツリーの掃除", _git.Worktrees.PruneAsync);
    public Task<GitCommandResult?> RepairWorktreeAsync(GitWorktreeInfo worktree, string movedPath) =>
        RunAsync($"ワークツリーを繋ぎ直す {worktree.DisplayName}", () => _git.Worktrees.RepairAsync(movedPath));
    public Task<string> GetCommitMessageAsync(GitLogRow row) => row.Hash is null
        ? Task.FromResult("") : _git.GetCommitMessageAsync(row.Hash);
    public Task<GitCommandResult?> RewriteCommitMessageAsync(GitLogRow row, string message) => row.Hash is null
        ? Task.FromResult<GitCommandResult?>(null)
        : RunAsync($"コミットメッセージ修正 {row.ShortHash}",
            () => _git.Rebases.RewriteCommitMessageAsync(row.Hash, message));
    /// <summary>コミットから選んだファイルの変更を外し、作業ツリーへ戻す（§24.62）。</summary>
    public Task<GitCommandResult?> UncommitPathsAsync(GitLogRow row, IReadOnlyList<string> paths) => row.Hash is null
        ? Task.FromResult<GitCommandResult?>(null)
        : RunAsync($"コミットから外す {row.ShortHash}（{paths.Count} ファイル）",
            () => _git.Rebases.UncommitPathsAsync(row.Hash, paths));
    /// <summary>書き換えるコミットがプッシュ済みなら、確認文の先頭に置く一文（§24.78）。どれもプッシュされていなければ null。
    /// 子孫がリモートにあれば祖先も必ずあるので、範囲のうち古いものほど引っかかる——渡された全部を見て和を取る。</summary>
    public async Task<string?> PublishedWarningAsync(IEnumerable<string?> hashes)
    {
        var remotes = new List<string>();
        foreach (var hash in hashes.OfType<string>().Distinct(StringComparer.Ordinal).Take(20))
            remotes.AddRange(await _git.GetRemoteBranchesContainingAsync(hash));
        return GitPublishedHistory.Describe(remotes.Distinct(StringComparer.Ordinal).ToList());
    }

    /// <summary><paramref name="onto"/> へのリベースで作り直すコミットがプッシュ済みなら、その一文（§24.78）。</summary>
    /// <summary>いまのブランチへ <paramref name="branch"/> を取り込んだら衝突するファイル（§24.88）。調べられなければ null。</summary>
    public async Task<GitConflictForecast?> ForecastBranchConflictsAsync(string branch)
    {
        try
        {
            var forecast = await _git.ForecastBranchConflictsAsync(branch);
            return forecast.Error is null ? forecast : null;
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or IOException)
        {
            return null;   // 予告は添え物。引けなくてもマージ・リベースそのものは止めない
        }
    }

    public async Task<string?> PublishedWarningForRebaseAsync(string onto)
        => await _git.GetOldestRewrittenByRebaseAsync(onto) is { } oldest
            ? await PublishedWarningAsync([oldest])
            : null;

    public Task<GitCommandResult?> SquashAsync(IReadOnlyList<GitLogRow> rows, string message)
    {
        var hashes = rows.Where(row => row.Hash is not null).Select(row => row.Hash!).ToList();
        return hashes.Count < 2 ? Task.FromResult<GitCommandResult?>(null)
            : RunAsync($"スカッシュ（{hashes.Count} 件）", () => _git.Rebases.SquashAsync(hashes, message));
    }

    /// <summary>途中で止まっている操作の名前と git のコマンド。続行・スキップ・中止はそれに --continue／--skip／--abort を付けるだけ。</summary>
    private static (string Label, string Command)? Stopped(GitStatusSnapshot status) => status.Operation switch
    {
        GitStoppedOperation.Rebase => ("リベース", "rebase"),
        GitStoppedOperation.ApplyMailbox => ("パッチの適用（git am）", "am"),
        GitStoppedOperation.CherryPick => ("チェリーピック", "cherry-pick"),
        GitStoppedOperation.Revert => ("リバート", "revert"),
        GitStoppedOperation.Merge => ("マージ", "merge"),
        _ => null,
    };

    public Task<GitCommandResult?> ContinueAsync(GitStatusSnapshot status) => status.Operation switch
    {
        GitStoppedOperation.Rebase => RunAsync("リベース続行", _git.Rebases.ContinueAsync),
        // MERGE_HEAD が無いので merge --continue は使えない。git が用意した SQUASH_MSG でコミットする（エディタは開かない）。
        GitStoppedOperation.SquashMerge => RunAsync("スカッシュマージをコミット", "commit", "--no-edit"),
        _ => StepAsync(status, "続行", "--continue"),
    };

    /// <summary>マージに「この 1 件を飛ばす」は無い。</summary>
    public Task<GitCommandResult?> SkipAsync(GitStatusSnapshot status) => status.Operation == GitStoppedOperation.Merge
        ? Task.FromResult<GitCommandResult?>(null) : StepAsync(status, "スキップ", "--skip");

    public Task<GitCommandResult?> AbortAsync(GitStatusSnapshot status) => status.Operation switch
    {
        GitStoppedOperation.Rebase => RunAsync("リベース中止", _git.Rebases.AbortAsync),
        // 取り込んだ変更（インデックス）だけを戻し、マージと関わりのない作業ツリーの変更は残す。
        GitStoppedOperation.SquashMerge => RunAsync("スカッシュマージ中止", "reset", "--merge"),
        _ => StepAsync(status, "中止", "--abort"),
    };

    private Task<GitCommandResult?> StepAsync(GitStatusSnapshot status, string step, string option)
        => Stopped(status) is var (label, command)
            ? RunAsync(label + step, command, option) : Task.FromResult<GitCommandResult?>(null);

    /// <summary>git の 1 コマンドを、多重実行の抑止と実行中・結果の表示つきで走らせる。</summary>
    public Task<GitCommandResult?> RunAsync(string label, params string[] arguments)
        => RunAsync(label, () => _git.MutateAsync(arguments));

    public Task<GitCommandResult?> RunAsync(string label, Func<GitService, Task<GitCommandResult>> operation)
        => RunAsync(label, () => operation(_git));

    /// <summary>更新系の操作の共通の枠。実行中・結果・例外は、すべてここから <see cref="StatusChanged"/> で伝える。
    /// ほかの操作の実行中なら、何もせず null。</summary>
    public async Task<GitCommandResult?> RunAsync(string label, Func<Task<GitCommandResult>> operation)
    {
        if (Interlocked.CompareExchange(ref _busy, 1, 0) != 0) return null;
        StatusChanged?.Invoke(this, new(true, false, $"{label}を実行中…"));
        GitCommandResult result;
        try
        {
            result = await operation();
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[Git] {label} に失敗: {ex}");
            result = GitCommandResult.Fail($"{label}に失敗しました: {ex.Message}");
        }
        Interlocked.Exchange(ref _busy, 0);
        StatusChanged?.Invoke(this, result.Success
            ? new(false, false, result.Note ?? $"{label}が完了しました。", IsRoutine: result.Note is null)
            : new(false, true, result.ShortMessage));
        return result;
    }
}
