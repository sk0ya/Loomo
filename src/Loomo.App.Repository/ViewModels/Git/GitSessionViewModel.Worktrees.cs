using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using sk0ya.Loomo.Services;

namespace sk0ya.Loomo.App.ViewModels;

/// <summary>ワークツリーをどう開くか（行き先を決めるのは ShellWindow）。</summary>
public enum GitWorktreeOpenMode
{
    /// <summary>別のワークスペース（部屋）として開く＝そのワークツリー用の配置・タブ・軌跡を持つ。</summary>
    Workspace,

    /// <summary>今のワークスペースにフォルダーとして足す（マルチルート）。並べて見比べながら触るとき。</summary>
    AddFolder,

    /// <summary>表示ターミナルをその場所へ移す。</summary>
    Terminal,

    /// <summary>エクスプローラー（Windows）で開く。</summary>
    Explorer,

    /// <summary>そのワークツリーを場所にした新しいターミナルのタブで、決めたコマンドを回す（§24.104）。</summary>
    RunCommand,
}

/// <summary>ワークツリーを開く要求。</summary>
public sealed record GitWorktreeOpenRequest(string Path, GitWorktreeOpenMode Mode);

/// <summary>
/// Git ペインのワークツリー部分：一覧・作成・削除・ロック・掃除と、「このワークツリーと比較」「2点比較」。
/// 比較は <see cref="DiffOpenTarget"/> を出すだけで、Diff ペインの VM も比較基準の VM も直接は触らない
/// （出し先・基準の書き込みは受け手＝<see cref="DiffSessionViewModel.ShowAsync"/> の仕事）。
/// </summary>
public sealed partial class GitSessionViewModel
{
    /// <summary>ワークツリー一覧（先頭がメイン）。左列が見えている間だけ未コミットの件数まで数える。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LinkedWorktreeCount))]
    [NotifyPropertyChangedFor(nameof(SwitchableWorktrees))]
    private IReadOnlyList<GitWorktreeInfo> _worktrees = Array.Empty<GitWorktreeInfo>();

    /// <summary>ワークツリーのパス → そこで動いている Claude Code の印（§24.17.2）。この部屋のターミナルの
    /// 状態から ShellWindow が入れる（Git の VM はターミナルを知らない）。</summary>
    [ObservableProperty]
    private IReadOnlyDictionary<string, string> _worktreeAgentMarks = new Dictionary<string, string>();

    /// <summary>ワークツリーのパス → そこで最後に回したコマンドの印（§24.104・「✓ dotnet test」）。ターミナルの終了コードから
    /// ShellWindow が入れる。</summary>
    [ObservableProperty]
    private IReadOnlyDictionary<string, string> _worktreeRunMarks = new Dictionary<string, string>();

    /// <summary>メイン以外のワークツリーの数（タブの件数）。メインしか無いリポジトリでは 0。</summary>
    public int LinkedWorktreeCount => Math.Max(0, Worktrees.Count - 1);

    /// <summary>ブランチ切替ポップアップに並べる行き先（実在するワークツリー。bare は開けない）。§24.17.1</summary>
    public IReadOnlyList<GitWorktreeInfo> SwitchableWorktrees
        => Worktrees.Where(w => !w.IsBare && !w.IsPrunable).ToList();

    /// <summary>このローカルブランチを<b>別の</b>ワークツリーがチェックアウトしているならそれ。
    /// git は同じブランチを2か所に置けないので、そのブランチへの「チェックアウト」はそこへ移ることと読む。</summary>
    public GitWorktreeInfo? WorktreeHolding(GitBranchInfo branch)
        => branch.IsRemote ? null
            : Worktrees.FirstOrDefault(w => !w.IsCurrent && w.Exists
                && string.Equals(w.Branch, branch.Name, StringComparison.Ordinal));

    /// <summary>ワークツリーを開いてほしい（ワークスペース切替・フォルダー追加・ターミナル・エクスプローラー）。</summary>
    public event EventHandler<GitWorktreeOpenRequest>? WorktreeOpenRequested;

    /// <summary>いま Git 操作の対象になっているワークツリー。</summary>
    public GitWorktreeInfo? CurrentWorktree => Worktrees.FirstOrDefault(w => w.IsCurrent);

    /// <summary>メインのワークツリー（新しいワークツリーの既定の置き場所の起点）。</summary>
    public string? MainWorktreePath => Worktrees.FirstOrDefault(w => w.IsMain)?.Path ?? _git.RootPath;

    /// <summary>ブランチ名から作る既定の置き場所（リポジトリの隣の <c>&lt;名前&gt;.worktrees</c> の下）。</summary>
    public string SuggestWorktreePath(string? branchOrName)
        => MainWorktreePath is { } main ? GitWorktreeArgs.SuggestPath(main, branchOrName) : "";

    /// <summary>直近に読み込んだブランチ一覧（作成ダイアログがローカル／リモートを見分けるのに使う）。</summary>
    public IReadOnlyList<GitBranchInfo> BranchInfos => _allBranches;

    /// <summary>作成ダイアログで起点・既存ブランチとして選べるもの（ローカル → リモート → タグ）。</summary>
    public IReadOnlyList<string> WorktreeStartPointOptions()
        => _allBranches.Where(b => !b.IsRemote).Select(b => b.Name)
            .Concat(_allBranches.Where(b => b.IsRemote).Select(b => b.Name))
            .Concat(Tags.Select(t => t.Name))
            .Distinct(StringComparer.Ordinal)
            .ToList();

    /// <summary>既存ブランチのうち、まだどのワークツリーにもチェックアウトされていないもの
    /// （git は同じブランチを2か所に置けない）。リモート追跡ブランチも含める——選べば git が追跡ブランチを作る。</summary>
    public IReadOnlyList<string> CheckoutableBranches()
    {
        var used = Worktrees.Select(w => w.Branch).Where(b => b is not null).ToHashSet(StringComparer.Ordinal);
        return _allBranches.Where(b => !b.IsRemote && !used.Contains(b.Name)).Select(b => b.Name)
            .Concat(_allBranches.Where(b => b.IsRemote && !b.Name.EndsWith("/HEAD", StringComparison.Ordinal))
                .Select(b => b.Name))
            .Distinct(StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>2点比較の端として選べるもの：ワークツリー（いまの状態）→ ローカルブランチ → リモート → タグ。</summary>
    public IReadOnlyList<GitCompareEndpoint> CompareEndpoints()
    {
        var endpoints = Worktrees.Where(w => !w.IsBare && w.Exists)
            .Select(GitCompareEndpoint.Worktree).ToList();
        endpoints.AddRange(WorktreeStartPointOptions().Select(GitCompareEndpoint.Ref));
        return endpoints;
    }

    /// <summary>ワークツリー一覧を読み直す（左列が見えているときは件数付き）。中身が同じなら差し替えない
    /// ——差し替えると行の選択が外れ、右クリックしようとしていた行を見失う。
    /// 件数は各ワークツリーで <c>git status</c> を1回ずつ起こすので、出す場所（ブランチの行の ±N）が
    /// 見えていないときは数えない（§24.17 で WT タブを見ている間だけ数えていたのと同じ考え）。</summary>
    private async Task ReloadWorktreesAsync()
    {
        if (!IsRepository)
        {
            Worktrees = Array.Empty<GitWorktreeInfo>();
            return;
        }
        var withCounts = BranchColumnVisible;
        var list = await _git.GetWorktreesAsync(withCounts);
        if (!list.SequenceEqual(Worktrees))
        {
            Worktrees = list;
            OnPropertyChanged(nameof(CurrentWorktree));
        }
    }

    /// <summary>手動の読み直し（相手のワークツリーで編集した分の件数は、こちらの監視には現れない）。</summary>
    public Task RefreshWorktreesAsync()
    {
        _git.InvalidateReadCache();
        return ReloadWorktreesAsync();
    }

    /// <summary>ワークツリー一覧だけを読み直す（ブランチ切替ポップアップを開くたび。他のキャッシュは捨てない）。
    /// 失敗しても一覧が古いままになるだけなので、例外は飲む（投げっぱなしで呼ばれる）。</summary>
    public async Task ReloadWorktreeListAsync()
    {
        try
        {
            _git.InvalidateWorktreeCache();
            await ReloadWorktreesAsync();
        }
        catch (Exception)
        {
        }
    }

    /// <summary>ワークツリーを作る。成功したら <paramref name="openAfter"/> の開き方で開く。</summary>
    /// <summary>作成ダイアログの「引き継ぐもの」の初期値（リポジトリに覚えたもの・§24.48）。</summary>
    public Task<IReadOnlyList<string>> LoadWorktreeCarryEntriesAsync() => _git.Worktrees.GetCarryEntriesAsync();

    public async Task<bool> CreateWorktreeAsync(
        GitWorktreeAddRequest request, GitWorktreeOpenMode? openAfter, IReadOnlyList<string>? carryOver = null)
    {
        var result = await Commands.AddWorktreeAsync(request);
        if (result is not { Success: true }) return false;
        // 開く前に引き継ぐ——部屋を開いた直後からビルドも実行も動くように（§24.48）。
        if (carryOver is not null)
        {
            var carried = await _git.Worktrees.CarryOverAsync(request.Path, carryOver);
            if (CarrySummary(carried) is { } summary)
                SetStatus(summary, isError: carried.Failed.Count > 0);
        }
        if (openAfter is { } mode)
            WorktreeOpenRequested?.Invoke(this, new GitWorktreeOpenRequest(request.Path, mode));
        return true;
    }

    private static string? CarrySummary(GitWorktreeCarryResult result)
    {
        if (result.IsEmpty) return null;
        var parts = new[] { ("リンク", result.Linked), ("コピー", result.Copied), ("失敗", result.Failed) }
            .Where(part => part.Item2.Count > 0)
            .Select(part => $"{part.Item1} {string.Join(", ", part.Item2)}").ToArray();
        return parts.Length == 0
            ? "引き継ぐものはありませんでした（元に無いか、新しいワークツリーに既にあります）。"
            : "ワークツリーへ引き継ぎました: " + string.Join(" / ", parts);
    }

    /// <summary>
    /// ワークツリーを消す直前（ShellWindow が、そのフォルダーを今のワークスペースから外す）。
    /// 外さずに消すと、言語サーバー・ファイル監視・開いているタブがフォルダーを握ったままになり、
    /// Windows では削除そのものが「使用中」で失敗する。
    /// </summary>
    public event EventHandler<string>? WorktreeRemoving;

    /// <summary>ワークツリーを消し終えた（git が成功した後だけ）。そのワークツリー用の部屋を片付ける合図
    /// ——消す前に片付けると、git が断ったとき（未コミット・使用中）にワークツリーは残って部屋だけ失う。</summary>
    public event EventHandler<string>? WorktreeRemoved;

    public async Task<GitCommandResult?> RemoveWorktreeAsync(GitWorktreeInfo worktree, bool force)
    {
        if (!worktree.CanRemove || worktree.IsCurrent) return null;
        // ワークスペースから外す前に確かめる——消さないのに、開いているフォルダーだけ外れるのを避ける。
        if (await NestedWorktreeProblemAsync(worktree) is { } nested)
            return new GitCommandResult(-1, "", nested);
        WorktreeRemoving?.Invoke(this, worktree.Path);
        var result = await Commands.RemoveWorktreeAsync(worktree, force);
        if (result is { Success: true })
            WorktreeRemoved?.Invoke(this, worktree.Path);
        return result;
    }

    /// <summary>中に別のワークツリーがあるので消せない、という説明（§24.134）。無ければ null。</summary>
    public async Task<string?> NestedWorktreeProblemAsync(GitWorktreeInfo worktree)
        => GitWorktreeArgs.NestedProblem(await _git.Worktrees.FindNestedAsync(worktree.Path));

    /// <summary>「消したワークツリーを戻す…」が選ばれた（§24.134）。一覧はパレットに出すので ShellWindow が受ける。</summary>
    public event EventHandler? WorktreeRestoreRequested;

    public void RequestWorktreeRestore() => WorktreeRestoreRequested?.Invoke(this, EventArgs.Empty);

    public Task<GitCommandResult?> PruneWorktreesAsync() => Commands.PruneWorktreesAsync();

    /// <summary>動かしたワークツリーを繋ぎ直した（旧パス → 新パス・§24.75）。部屋の付け替えは一覧を持つ ShellWindow。</summary>
    public event EventHandler<(string OldPath, string NewPath)>? WorktreeMoved;

    /// <summary>
    /// フォルダーが消えた（動かした）ワークツリーを、動かした先で繋ぎ直す（§24.75・Tower 14.1 の Repair Worktree）。
    /// 選んだフォルダーがワークツリーらしくなければ git を呼ばずに理由を返す。繋ぎ直したら一覧を読み直す。
    /// </summary>
    public async Task<string?> RepairWorktreeAsync(GitWorktreeInfo worktree, string movedPath)
    {
        if (GitWorktreeArgs.RepairTargetProblem(movedPath) is { } problem)
            return problem;
        var result = await Commands.RepairWorktreeAsync(worktree, movedPath);
        if (result is not { Success: true })
            return result?.Message.Trim() is { Length: > 0 } message ? message : "繋ぎ直せませんでした。";
        await RefreshWorktreesAsync();
        WorktreeMoved?.Invoke(this, (worktree.Path, System.IO.Path.GetFullPath(movedPath)));
        return null;
    }

    /// <summary>ワークツリーのパス → その部屋（ワークスペース）を最後に開いた時刻。部屋が無ければ null。
    /// 片付け（§24.55）の「最後に触った」に使う。部屋の一覧を持つ ShellWindow が入れる。</summary>
    public Func<string, DateTime?>? WorktreeRoomLastUsed { get; set; }

    /// <summary>片付けの材料（大きさ・最後のコミット・取り込み済みか）を集める（§24.55）。</summary>
    public Task<IReadOnlyList<GitWorktreeUsage>> InspectWorktreesAsync(
        IReadOnlyList<GitWorktreeInfo> worktrees, IProgress<GitWorktreeUsage>? progress,
        System.Threading.CancellationToken cancellationToken)
        => _git.InspectWorktreesAsync(worktrees, progress, cancellationToken);

    public void OpenWorktree(GitWorktreeInfo worktree, GitWorktreeOpenMode mode)
    {
        if (!worktree.Exists)
        {
            SetStatus($"ワークツリー「{worktree.DisplayName}」のフォルダーがありません（「掃除」で一覧から外せます）。", isError: true);
            return;
        }
        WorktreeOpenRequested?.Invoke(this, new GitWorktreeOpenRequest(worktree.Path, mode));
    }

    /// <summary>このワークツリーのいまの状態（未コミット・未追跡込み）と、自分の作業ツリーを比べる。
    /// 右側は自分の作業ツリーなので、見ながらその場で取り込める。</summary>
    public void CompareWithWorktree(GitWorktreeInfo worktree)
    {
        if (worktree.IsCurrent)
        {
            SetStatus("いま開いているワークツリー自身です。別のワークツリーを選んでください。", isError: true);
            return;
        }
        DiffOpenRequested?.Invoke(this, new DiffOpenTarget.CompareBase(
            new GitCompareBaseSelection(GitCompareBaseKind.Worktree, worktree.Path), worktree.DisplayName));
    }

    /// <summary>コミットと作業ツリーを比べる（コミット以降にコミット済み・未コミットの変更を全部）。</summary>
    public void CompareCommitWithWorkingTree(GitLogRow row)
    {
        if (row.Hash is not { } hash) return;
        DiffOpenRequested?.Invoke(this, new DiffOpenTarget.CompareBase(
            new GitCompareBaseSelection(GitCompareBaseKind.Revision, hash), row.ShortHash ?? DiffOpenTarget.Short(hash)));
    }

    /// <summary>ブランチと作業ツリーを比べる。<paramref name="fromMergeBase"/> なら分岐点から
    /// （＝このブランチで自分が入れた変更だけ）。</summary>
    public void CompareBranchWithWorkingTree(GitBranchInfo branch, bool fromMergeBase)
        => DiffOpenRequested?.Invoke(this, new DiffOpenTarget.CompareBase(
            new GitCompareBaseSelection(fromMergeBase ? GitCompareBaseKind.MergeBase : GitCompareBaseKind.Branch, branch.Name),
            branch.Name));

    /// <summary>
    /// 2点比較（素直な「左と右の差」）。<b>右（to）がいま開いているワークツリーなら比較基準として開く</b>——
    /// 右側が作業ツリーそのものになり、差分を見ながらその場で編集できる。それ以外は2つを固めたコミット範囲
    /// として（読み取り専用で）開く。「分かれてから入れた変更だけ」は別の問いなので、ここではなく
    /// <see cref="CompareWorktreeFromOriginAsync"/>（ワークツリー）とブランチの「分岐点と比較」が受け持つ。
    /// </summary>
    public Task ComparePointsAsync(GitCompareEndpoint from, GitCompareEndpoint to)
        => OpenComparisonAsync(from, to, fromMergeBase: false, label: null);

    /// <summary>
    /// 「ブランチ元から入れた変更」：そのワークツリーのブランチが分かれた元（覚えていた起点 → reflog →
    /// 既定ブランチ）との<b>分岐点</b>から、ワークツリーの作業中の状態（未コミット・未追跡込み）まで。
    /// 元を推定で決めたときは、何と比べているかを状態欄で名乗る（黙って main と比べない）。
    /// </summary>
    public async Task CompareWorktreeFromOriginAsync(GitWorktreeInfo worktree)
    {
        if (!worktree.Exists || worktree.IsBare) return;
        var origin = await _git.Compares.ResolveBranchOriginAsync(worktree);
        if (origin is null)
        {
            SetStatus($"{worktree.DisplayName} のブランチ元が分かりません（既定ブランチも見つかりません）。"
                + "「2点比較…」で比べる相手を選んでください。", isError: true);
            return;
        }
        SetStatus(origin.Source == GitBranchOriginSource.DefaultBranch
            ? $"{worktree.DisplayName} のブランチ元は記録が無いので、既定ブランチ {origin.Reference} から比べます。"
            : "", isError: false);
        await OpenComparisonAsync(GitCompareEndpoint.Ref(origin.Reference), GitCompareEndpoint.Worktree(worktree),
            fromMergeBase: true, label: $"{origin.Reference} から入れた変更");
    }

    private async Task OpenComparisonAsync(
        GitCompareEndpoint from, GitCompareEndpoint to, bool fromMergeBase, string? label)
    {
        if (await AsCompareBaseAsync(from, to, fromMergeBase) is { } selection)
        {
            DiffOpenRequested?.Invoke(this, new DiffOpenTarget.CompareBase(selection, label ?? from.Label));
            return;
        }
        // 解決（作業ツリーを固める・分岐点）は Diff ペインが進捗と中止付きで行う。ここで待つと、
        // 大きなリポジトリではペインに何も出ないまま時間だけが過ぎる。
        label ??= $"{from.Label} → {to.Label}";
        DiffOpenRequested?.Invoke(this, new DiffOpenTarget.PointsRange(from, to, fromMergeBase, label));
    }

    /// <summary>
    /// 2点比較が「比較基準 ↔ 自分の作業ツリー」で言い表せるならその基準（言い表せなければ null）。
    /// ブランチ／分岐点の基準は<b>ブランチ一覧に在る名前だけ</b>——タグやハッシュを入れると、比較基準の VM が
    /// 候補を読み直したときに「消えた枝」として既定ブランチへすり替えてしまう。それらはリビジョン基準で表す。
    /// </summary>
    private async Task<GitCompareBaseSelection?> AsCompareBaseAsync(
        GitCompareEndpoint from, GitCompareEndpoint to, bool fromMergeBase)
    {
        if (to.Kind != GitCompareEndpointKind.Worktree || CurrentWorktree is not { } current
            || !current.IsSamePath(to.Value))
            return null;

        if (from.Kind == GitCompareEndpointKind.Worktree)
            return fromMergeBase || current.IsSamePath(from.Value)
                ? null
                : new GitCompareBaseSelection(GitCompareBaseKind.Worktree, from.Value);

        var isBranch = (await _git.GetComparableRefsAsync()).Contains(from.Value, StringComparer.Ordinal);
        if (fromMergeBase)
            return isBranch ? new GitCompareBaseSelection(GitCompareBaseKind.MergeBase, from.Value) : null;
        return new GitCompareBaseSelection(
            isBranch ? GitCompareBaseKind.Branch : GitCompareBaseKind.Revision, from.Value);
    }

    private void SetStatus(string message, bool isError)
    {
        StatusMessage = message;
        StatusIsError = isError;
    }
}
