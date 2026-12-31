using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using sk0ya.Loomo.Core.Abstractions;
using sk0ya.Loomo.Core.Files;
using sk0ya.Loomo.Core.Diff;

namespace sk0ya.Loomo.Services;

/// <summary>
/// git CLI を独立した非対話プロセスで実行する Git クライアントサービス。
/// DI のシングルトンは「ワークスペースの窓口」で、対象は <see cref="RootPath"/>（Git パネルで選んでいる
/// ワークスペースフォルダー、無ければプライマリ）。<b>新しいコードは対象を明示する</b>：<see cref="For(string)"/>／
/// <see cref="ForPath"/> でリポジトリに固定した窓口を得て使う（§40.5）。<see cref="RootPath"/>／
/// <see cref="SetActiveRoot"/> は移行が済むまでの互換の口（§40.11 P7 で消す）。
/// 変更の操作と覚えない照会は、領域ごとのサービス（<see cref="Branches"/>・<see cref="Commits"/>・<see cref="Worktrees"/> など）を直接呼ぶ。
/// ここに置くのは、覚えて共有する照会と、複数の領域にまたがるものだけ。
/// 表示ターミナルには一切流さない（AI と同様、人間のターミナルを汚さない方針）。
/// 認証プロンプト・エディタ起動で固まらないよう GIT_TERMINAL_PROMPT=0 / GIT_EDITOR=true を強制する
/// （資格情報の問いは端末ではなく部屋の入力欄へ回す・§24.101）
/// （rebase --continue 等のメッセージ編集は既定メッセージのまま確定される）。
/// </summary>
public sealed class GitService
{
    private readonly IWorkspaceService _workspace;
    private readonly GitRootState _rootState;
    private readonly GitCommandRunner _runner;
    public GitStatusService Status { get; }
    public GitHistoryService History { get; }
    public GitBranchService Branches { get; }
    private readonly GitMutationExecutor _mutations;
    public GitPatchService Patches { get; }
    private readonly GitConflictForecastService _forecasts;
    /// <summary>上流との衝突の予告（§24.64）。分岐元の予告と前回の答えを取り合わないよう別に持つ。</summary>
    private readonly GitConflictForecastService _upstreamForecasts;
    /// <summary>右クリックで選んだブランチとの衝突の予告（§24.88）。上の 2 つと前回の答えを取り合わないよう別に持つ。</summary>
    private readonly GitConflictForecastService _branchForecasts;
    public GitMergeService Merges { get; }
    public GitSubmoduleService Submodules { get; }
    public GitCommitService Commits { get; }
    public GitStashService Stashes { get; }
    public GitDiffService Diffs { get; }
    private readonly GitConflictSideOriginService _conflictOrigins;
    public GitRebaseService Rebases { get; }
    public GitCompareService Compares { get; }
    public GitWorktreeService Worktrees { get; }
    public GitCloneService Clones { get; }
    public GitReflogService Reflog { get; }
    private readonly GitRepositoryMonitor _monitor;
    private readonly GitAskPassServer? _askPass;
    private readonly GitRepositoryCatalog _catalog;
    /// <summary>リポジトリ固定の窓口（<see cref="For(string)"/> で得たもの）なら、それを作ったワークスペースの
    /// <see cref="GitService"/>。ワークスペースの窓口自身は null。</summary>
    private readonly GitService? _owner;
    /// <summary>リポジトリ固定の窓口（作業ツリーの根 → 窓口）。ワークスペースの窓口だけが持つ。
    /// 同じリポジトリには同じインスタンスを返す——照会のキャッシュと監視を共有するため。</summary>
    private readonly Dictionary<string, GitService> _scoped = new(StringComparer.OrdinalIgnoreCase);

    // GitService は Singleton なので、Git パネル・セッション・Diff が同じ照会結果を共有する。
    // 変更通知（または Git 対象ルート変更）でまとめて破棄する。
    private readonly object _readCacheGate = new();
    private Task<GitStatusSnapshot>? _cachedStatus;
    private Task<IReadOnlyList<string>>? _cachedRemotes;
    private Task<IReadOnlyList<GitRemoteInfo>>? _cachedRemoteUrls;
    private Task<IReadOnlyList<GitBranchInfo>>? _cachedBranches;
    private Task<IReadOnlyList<GitTagInfo>>? _cachedTags;
    private Task<IReadOnlyList<GitSubmoduleInfo>>? _cachedSubmodules;
    private Task<IReadOnlyList<GitStashEntry>>? _cachedStashes;
    private Task<IReadOnlyList<string>>? _cachedComparableRefs;
    private Task<IReadOnlyList<GitWorktreeInfo>>? _cachedWorktrees;
    private Task<IReadOnlyList<GitWorktreeInfo>>? _cachedWorktreesWithCounts;
    private readonly Dictionary<string, Task<IReadOnlyList<GitLogRow>>> _cachedLogs = new();
    private readonly Dictionary<string, Task<string>> _cachedCommitMessages =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Task<string?>> _cachedDefaultBranches = new();
    private readonly Dictionary<GitCompareBaseSelection, Task<GitCompareResolution>>
        _cachedCompareResolutions = new();
    private readonly Dictionary<string, Task<GitCompareChanges>> _cachedCompareChanges =
        new(StringComparer.Ordinal);

    /// <param name="askPass">資格情報の問いを部屋の中で受ける口（§24.101）。テストなど null なら、対話が要る操作はその場で失敗する。</param>
    /// <param name="catalog">ワークスペースのリポジトリ一覧（§40.4）。null なら自分で持つ（テスト用）。</param>
    public GitService(IWorkspaceService workspace, GitAskPassServer? askPass = null, GitRepositoryCatalog? catalog = null)
        : this(workspace, catalog ?? new GitRepositoryCatalog(workspace), askPass)
    {
    }

    private GitService(IWorkspaceService workspace, GitRepositoryCatalog catalog, GitAskPassServer? askPass)
        : this(workspace,
            // 対象にはワークスペースフォルダーのほか、一覧が見つけたリポジトリの根（入れ子）も選べる（§40.8.3）。
            new GitRootState(workspace,
                root => catalog.Repositories.Any(r => string.Equals(r.Root, root, StringComparison.OrdinalIgnoreCase)),
                path => catalog.RepositoryFor(path)?.Root),
            askPass, catalog, owner: null)
    {
    }

    private GitService(
        IWorkspaceService workspace,
        GitRootState rootState,
        GitAskPassServer? askPass,
        GitRepositoryCatalog catalog,
        GitService? owner)
    {
        _workspace = workspace;
        _rootState = rootState;
        _askPass = askPass;
        _catalog = catalog;
        _owner = owner;
        _runner = new GitCommandRunner(_rootState, askPass);
        Status = new GitStatusService(_runner, _rootState);
        History = new GitHistoryService(_runner);
        _mutations = new GitMutationExecutor(_runner);
        Branches = new GitBranchService(_runner, _mutations);
        Merges = new GitMergeService(_mutations);
        Submodules = new GitSubmoduleService(_runner, _mutations);
        Commits = new GitCommitService(_rootState, _runner, _mutations);
        Stashes = new GitStashService(_runner, _mutations);
        Patches = new GitPatchService(_runner, _mutations);
        _forecasts = new GitConflictForecastService(_runner);
        _upstreamForecasts = new GitConflictForecastService(_runner);
        _branchForecasts = new GitConflictForecastService(_runner);
        Diffs = new GitDiffService(_rootState, _runner, _mutations);
        _conflictOrigins = new GitConflictSideOriginService(_runner);
        Rebases = new GitRebaseService(_runner, _mutations);
        Worktrees = new GitWorktreeService(_rootState, _runner, _mutations);
        Compares = new GitCompareService(_runner, Worktrees);
        _compareProgress = new CompareProgressRelay(message => CompareProgress?.Invoke(this, message));
        Clones = new GitCloneService(_runner);
        Reflog = new GitReflogService(_runner);
        _monitor = new GitRepositoryMonitor(_rootState, _runner);
        _rootState.Changed += (_, _) => InvalidateReadCache();
        _monitor.RepositoryChanged += (_, _) =>
        {
            InvalidateReadCache();
            RepositoryChanged?.Invoke(this, EventArgs.Empty);
        };
        _mutations.RepositoryChanged += (_, _) =>
        {
            InvalidateReadCache();
            RepositoryChanged?.Invoke(this, EventArgs.Empty);
        };
        _mutations.OperationExecuted += (_, e) => OperationExecuted?.Invoke(this, e);
    }

    public event EventHandler? RepositoryChanged;

    public event EventHandler<GitOperationEventArgs>? OperationExecuted;

    /// <summary>Git 操作の対象フォルダーが切り替わったとき（マルチルートの明示切替）。</summary>
    public event EventHandler? ActiveRootChanged
    {
        add => _rootState.Changed += value;
        remove => _rootState.Changed -= value;
    }

    /// <summary>Git の画面が出ている間、短い間隔で変化を見る。隠れたら破棄する。</summary>
    public IDisposable TrackLiveChanges() => _monitor.TrackLiveChanges();

    /// <summary>画面が出ていない間も、長い間隔で変化を見る（<see cref="CheckForChanges"/> の取りこぼしへの備え）。</summary>
    public IDisposable TrackChangesInBackground() => _monitor.TrackInBackground();

    /// <summary>いますぐ 1 回見比べ、変わっていれば <see cref="RepositoryChanged"/> を起こす。</summary>
    public void CheckForChanges() => _monitor.CheckNow();

    // ===== リポジトリを明示する窓口（§40.5） =====

    /// <summary>ワークスペースのリポジトリ一覧（§40.4）。「このパスはどのリポジトリか」はここに問う。</summary>
    public GitRepositoryCatalog Repositories => _catalog;

    /// <summary>対象が固定された窓口か（<see cref="For(string)"/> で得たものか）。固定の窓口では
    /// <see cref="SetActiveRoot"/>／<see cref="SetActiveRootForPath"/> は何もしない。</summary>
    public bool IsRepositoryScoped => _rootState.IsFixed;

    /// <summary>
    /// <paramref name="repositoryRoot"/>（作業ツリーの根）に<b>固定した</b>窓口。対象を暗黙の
    /// 「いま選んでいるリポジトリ」（<see cref="RootPath"/>）に頼らず、明示して git を起こすための入口。
    /// 同じリポジトリには同じインスタンスを返す（照会のキャッシュと変更の監視を共有する）。
    /// <para>一覧（<see cref="Repositories"/>）に無い根でも作る——クローンした直後など、一覧の作り直しより
    /// 先に操作したい場面があるため。</para>
    /// </summary>
    public GitService For(string repositoryRoot)
    {
        if (_owner is not null)
            return _owner.For(repositoryRoot);
        var root = WorkspacePaths.Normalize(repositoryRoot);
        if (root.Length == 0)
            throw new ArgumentException("リポジトリの根が空です。", nameof(repositoryRoot));
        lock (_scoped)
        {
            if (!_scoped.TryGetValue(root, out var scoped))
            {
                scoped = new GitService(_workspace, new GitRootState(root), _askPass, _catalog, owner: this);
                // 固定の窓口で起きた変更（差分ペインのステージ・印からの fetch）も、ワークスペースの窓口の購読者
                // （差分ペイン・ツリー）へ知らせる——購読者は窓口ごとに購読し直さなくてよい（§40.8.5）。
                scoped.RepositoryChanged += (_, _) => RepositoryChanged?.Invoke(this, EventArgs.Empty);
                _scoped[root] = scoped;
            }
            return scoped;
        }
    }

    /// <summary><paramref name="repository"/> に固定した窓口。</summary>
    public GitService For(GitRepositoryInfo repository) => For(repository.Root);

    /// <summary><paramref name="path"/> が属するリポジトリ（いちばん深いもの）に固定した窓口。
    /// どのリポジトリにも属さなければ null。</summary>
    public GitService? ForPath(string path)
        => _catalog.RepositoryFor(path) is { } repository ? For(repository) : null;

    /// <summary>この窓口の対象。リポジトリ固定の窓口ではその根。ワークスペースの窓口では「いま選んでいる
    /// フォルダー」で、<b>互換の口</b>——新しいコードは <see cref="ForPath"/> で対象を明示する（§40.3 規約2）。</summary>
    public string? RootPath => _rootState.CurrentRoot;

    /// <summary>Git 操作の対象フォルダーを明示的に切り替える（ワークスペースフォルダーでなければ無視）。</summary>
    public void SetActiveRoot(string? path) => _rootState.SetRoot(path);

    /// <summary>fullPath を含むリポジトリ（無ければワークスペースフォルダー）へ Git 操作対象を切り替える（該当が無ければ何もしない）。
    /// ブレーム・履歴などファイル起点の操作を、現在の対象と違うフォルダーのファイルに対して行うときに使う。</summary>
    public void SetActiveRootForPath(string fullPath) => _rootState.SelectForPath(fullPath);

    /// <summary>作業ツリーの状態。<b>一時的な失敗は覚えない</b>——rebase 中や index.lock 競合で
    /// 一度でも失敗すると「リポジトリではない」がキャッシュに焼き付き、更新ボタンを押しても
    /// 同じ嘘が返り続けて Git パネルが空のまま復帰しなくなるため（本当にリポジトリでない場所の
    /// 答えは安定しているので、そちらは従来どおり覚える）。</summary>
    public Task<GitStatusSnapshot> GetStatusAsync()
    {
        lock (_readCacheGate)
        {
            // 引くときに見る。完了のあとで外すと、答えを受け取ってすぐ引き直した人がまだ残っている失敗を掴む。
            if (_cachedStatus is { IsFaulted: true } or { IsCanceled: true } or { IsCompletedSuccessfully: true, Result.QueryFailed: true })
                _cachedStatus = null;
            return _cachedStatus ??= Status.GetStatusAsync();
        }
    }

    /// <summary>いまのブランチを <paramref name="target"/> へマージしたら衝突するファイル（§24.40）。作業ツリーには触らない。</summary>
    public Task<GitConflictForecast> ForecastConflictsAsync(string target) => _forecasts.ForecastAsync(target);

    /// <summary>上流（<c>@{upstream}</c>）を取り込んだら衝突するファイル（§24.64）。作業ツリーには触らない。</summary>
    public Task<GitConflictForecast> ForecastUpstreamConflictsAsync(string upstream) => _upstreamForecasts.ForecastAsync(upstream);

    /// <summary>いまのブランチへ <paramref name="branch"/> をマージ・リベースしたら衝突するファイル（§24.88）。作業ツリーには触らない。</summary>
    public Task<GitConflictForecast> ForecastBranchConflictsAsync(string branch) => _branchForecasts.ForecastAsync(branch);

    /// <summary>上流にあって手元に無いコミット（新しい順・最大 <paramref name="max"/> 件・§24.64）。</summary>
    public async Task<IReadOnlyList<GitIncomingCommit>> GetIncomingCommitsAsync(string upstream, int max = 20)
    {
        var result = await _runner.RunAsync(
            "log", $"-n{max}", "--format=%h%x1f%s%x1f%an", $"HEAD..{upstream}").ConfigureAwait(false);
        if (!result.Success) return Array.Empty<GitIncomingCommit>();
        return result.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.TrimEnd('\r').Split('\u001f'))
            .Where(fields => fields.Length >= 3)
            .Select(fields => new GitIncomingCommit(fields[0], fields[1], fields[2]))
            .ToList();
    }

    /// <summary><paramref name="hash"/> を含むリモート追跡ブランチ（<c>origin/main</c> 等、<c>origin/HEAD</c> は除く・§24.78）。
    /// 空なら、そのコミットはまだどこにもプッシュされていない。調べられなければ空（警告を出さないだけで、止めはしない）。</summary>
    public async Task<IReadOnlyList<string>> GetRemoteBranchesContainingAsync(string hash)
    {
        var result = await _runner.RunAsync(
            "branch", "-r", "--contains", hash, "--format=%(refname:short)").ConfigureAwait(false);
        if (!result.Success) return Array.Empty<string>();
        return GitPublishedHistory.ParseRemoteBranches(result.Output);
    }

    /// <summary>いまのブランチを <paramref name="onto"/> へリベースしたら作り直されるコミットのうち、いちばん古いもの（§24.78）。
    /// 作り直すものが無ければ null。</summary>
    public async Task<string?> GetOldestRewrittenByRebaseAsync(string onto)
    {
        var result = await _runner.RunAsync("rev-list", "--reverse", $"{onto}..HEAD", "--").ConfigureAwait(false);
        if (!result.Success) return null;
        return result.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault();
    }

    /// <summary><paramref name="revision"/>（ハッシュ・ref・<c>abc^</c> など）をコミットの完全なハッシュへ。無い・コミットでなければ null。</summary>
    public async Task<string?> ResolveCommitAsync(string revision)
    {
        if (string.IsNullOrWhiteSpace(revision) || revision.StartsWith('-')) return null;
        var result = await _runner.RunAsync("rev-parse", "--verify", "--quiet", $"{revision}^{{commit}}").ConfigureAwait(false);
        var hash = result.Output.Trim();
        return result.Success && hash.Length >= 40 ? hash : null;
    }

    /// <summary><paramref name="ancestor"/> が <paramref name="descendant"/> の祖先（同じものを含む）か。調べられなければ false。</summary>
    public async Task<bool> IsAncestorAsync(string ancestor, string descendant)
    {
        var result = await _runner.RunAsync("merge-base", "--is-ancestor", ancestor, descendant).ConfigureAwait(false);
        return result.Success;
    }

    /// <summary>2 つのコミットの分岐点（無関係な履歴・解決できなければ null）。</summary>
    public async Task<string?> GetMergeBaseAsync(string left, string right)
    {
        if (left.StartsWith('-') || right.StartsWith('-')) return null;
        var result = await _runner.RunAsync("merge-base", left, right).ConfigureAwait(false);
        var hash = result.Output.Trim();
        return result.Success && hash.Length >= 40 ? hash : null;
    }

    /// <summary>このリポジトリでコミットに使われる名前とメールと、その出どころ（<see cref="GitCommitIdentity"/>）。
    /// どちらも未設定なら git は終了コード 1 で何も出さないので、それも「未設定」として返す。</summary>
    public async Task<GitCommitIdentity> GetCommitIdentityAsync()
    {
        var result = await _runner.RunAsync(
            "config", "--show-scope", "--show-origin", "--get-regexp", @"^user\.(name|email)$").ConfigureAwait(false);
        return GitCommitIdentity.Parse(result.Output);
    }

    /// <summary>いまのブランチの名前（切り離した HEAD・空のリポジトリなら null）。</summary>
    public async Task<string?> GetHeadBranchAsync()
    {
        var result = await _runner.RunAsync("symbolic-ref", "--quiet", "--short", "HEAD").ConfigureAwait(false);
        var name = result.Output.Trim();
        return result.Success && name.Length > 0 ? name : null;
    }

    public Task<GitPatchPreview> PreviewPatchFileAsync(string patchFile) => Patches.PreviewFileAsync(patchFile);

    /// <summary>作業ツリーの未コミットの変更（未追跡を含む）を選んだパスに絞ってパッチとして書く（§24.79）。</summary>
    public Task<GitCommandResult> WriteWorkingPatchAsync(IReadOnlyList<string> paths, string outputPath) =>
        Patches.WriteWorkingPatchAsync(paths, outputPath);

    public Task<IReadOnlyList<string>> GetRemotesAsync() =>
        Cached(ref _cachedRemotes, Branches.GetRemotesAsync);

    public Task<IReadOnlyList<GitRemoteInfo>> GetRemoteUrlsAsync() =>
        Cached(ref _cachedRemoteUrls, Branches.GetRemoteUrlsAsync);

    public Task<IReadOnlyList<GitBranchInfo>> GetBranchesAsync() =>
        Cached(ref _cachedBranches, Branches.GetBranchesAsync);

    internal static (int Ahead, int Behind, bool Gone) ParseTrack(string track)
        => GitBranchService.ParseTrack(track);

    public Task<IReadOnlyList<GitTagInfo>> GetTagsAsync() =>
        Cached(ref _cachedTags, Branches.GetTagsAsync);

    public Task<IReadOnlyList<GitSubmoduleInfo>> GetSubmodulesAsync() =>
        Cached(ref _cachedSubmodules, Submodules.GetSubmodulesAsync);

    public async Task<IReadOnlyList<GitLogRow>> GetLogAsync(
        string? branchRef = null, int limit = 300, int skip = 0, string? pathFilter = null)
        => await History.GetLogAsync(branchRef, limit, skip, pathFilter).ConfigureAwait(false);

    /// <summary>絞り込み条件付きでコミットログを引く（作者・本文・日付は git 側で篩われる）。
    /// git が失敗して返った空一覧は覚えない——「0 件」と取り違えると、一度の失敗で履歴が
    /// 消えたまま戻らなくなる。</summary>
    public Task<IReadOnlyList<GitLogRow>> GetLogAsync(GitLogQuery query)
    {
        var key = string.Join('\0', query.ToArguments());
        return CachedByKey(_cachedLogs, key,
            () => History.GetLogResultAsync(query),
            result => result.Failed,
            result => result.Rows);
    }

    // ===== 操作ログ（reflog） =====
    //
    // 覚えない（キャッシュしない）。操作ログは「いまやった操作」が先頭に来るのを見に行く面なので、
    // 古い答えを返すと、やったばかりの操作が載っていない＝取り戻したいものが見つからない。

    // ===== 特定リビジョンのファイル =====

    /// <summary>ある版（<paramref name="revision"/>）のファイル（リポジトリの根からの <paramref name="repositoryPath"/>）を、
    /// バイトのまま <paramref name="outputPath"/> へ書く。画像・PDF の差分を並べるため（§24.116）。
    /// 失敗の <see cref="GitCommandResult.Error"/> が <see cref="ObjectTooLargeMessage"/> なら大きすぎた。</summary>
    public Task<GitCommandResult> WriteFileAtRevisionAsync(
        string revision, string repositoryPath, string outputPath, long maxBytes) =>
        _runner.WriteObjectAsync($"{revision}:{repositoryPath.Replace('\\', '/')}", outputPath, maxBytes);

    public const string ObjectTooLargeMessage = GitCommandRunner.GitObjectTooLarge;

    // ===== 比較基準（作業ツリー／ブランチ／分岐点） =====

    /// <summary>比較基準として選べる ref（ローカル＋リモート追跡ブランチ）。</summary>
    public Task<IReadOnlyList<string>> GetComparableRefsAsync() =>
        Cached(ref _cachedComparableRefs, Compares.GetComparableRefsAsync);

    /// <summary>既定ブランチの推定（origin/HEAD → main → master …）。無ければ null。</summary>
    public Task<string?> GetDefaultBranchAsync(IReadOnlyList<string>? availableRefs = null)
    {
        var key = availableRefs is null ? "" : string.Join('\0', availableRefs);
        return CachedByKey(_cachedDefaultBranches, key, () => Compares.GetDefaultBranchAsync(availableRefs));
    }

    /// <summary>比較基準を実際の ref へ解決する（失敗は理由付きで返る）。作業ツリー比較は覚えない——
    /// 相手の作業ツリーはこちらのリポジトリ監視に現れない所で編集されるので、毎回固め直す
    /// （中身が同じなら同じ tree ハッシュが返るので、一覧が作り直されることはない）。</summary>
    public Task<GitCompareResolution> ResolveCompareBaseAsync(GitCompareBaseSelection selection)
    {
        var token = CompareToken;
        if (selection.IsVolatile)
            return Compares.ResolveAsync(selection, _compareProgress, token);
        // 中止は答えではない——覚えると、次に同じ基準を選んでも git を起動しないまま「中止しました」が返り続ける。
        return CachedByKey(_cachedCompareResolutions, selection,
            () => Compares.ResolveAsync(selection, _compareProgress, token),
            resolution => resolution.IsCanceled, resolution => resolution);
    }

    /// <summary>2点比較を <c>git diff</c> に渡せる2つのハッシュへ解決する（失敗は理由付き）。</summary>
    public Task<GitCompareRange> ResolveCompareRangeAsync(
        GitCompareEndpoint from, GitCompareEndpoint to, bool fromMergeBase) =>
        Compares.ResolveRangeAsync(from, to, fromMergeBase, _compareProgress, CompareToken);

    /// <summary>エディタのガター用：ディスク上のファイル1つを <paramref name="baseRef"/> と比べた unified diff
    /// （二点記法＝未コミットの編集も含む。§24.11 と同じ）。<paramref name="repositoryFolder"/> で git を動かす——
    /// 対象フォルダーの切替を待たずに、基準を解決したときのリポジトリで引くため。</summary>
    public Task<GitCommandResult> GetFileDiffAgainstAsync(string repositoryFolder, string baseRef, string filePath) =>
        _runner.RunInAsync(repositoryFolder, null, null, CancellationToken.None,
            GitCompareArgs.LiteralPathspecs, "diff", "--no-ext-diff", "--no-color", baseRef, "--", filePath);

    /// <summary>エディタの git（blame・ガター・ブランチ名・<c>:Git</c> 系）：<paramref name="folder"/> で git を動かす。
    /// どのリポジトリかは git 自身に決めさせる——ワークツリーやサブモジュールの <c>.git</c> はファイルなので、
    /// フォルダーを探して決めると「リポジトリの外」と誤る。</summary>
    internal Task<GitCommandResult> RunInFolderAsync(string folder, params string[] args) =>
        _runner.RunInAsync(folder, null, null, CancellationToken.None, args);

    /// <summary>エディタからのコミット・ステージ・push/pull の後に、Git パネル等へ変わったことを知らせる。</summary>
    internal void NotifyRepositoryChanged() => _mutations.NotifyRepositoryChanged();

    // ===== 比較の進捗と中止 =====
    //
    // 比較（基準の解決・一覧）は Git パネルと Diff ペインが同じ照会を<b>共有キャッシュ</b>で分け合うので、
    // 中止を呼び手ごとのトークンにすると、片方の中止がもう片方の待っている Task を巻き添えで落とす。
    // そこで中止は「いま走っている比較の照会ぜんぶ」を止める1つの操作にし、進捗もイベント1本で配る。

    private readonly object _compareCancelGate = new();
    private CancellationTokenSource _compareCancel = new();
    private readonly IProgress<string> _compareProgress;

    private CancellationToken CompareToken
    {
        get { lock (_compareCancelGate) return _compareCancel.Token; }
    }

    /// <summary>比較の照会がいま何をしているか（「ワークツリー X の作業中の状態を固めています…」など）。
    /// 呼ばれるスレッドは決まっていない（UI へは購読側が寄せる）。</summary>
    public event EventHandler<string>? CompareProgress;

    /// <summary>その場で（呼ばれたスレッドのまま）イベントへ流す。<see cref="Progress{T}"/> は作られた
    /// スレッドの同期コンテキストへ寄せるので、どのスレッドで作られたかで振る舞いが変わってしまう。</summary>
    private sealed class CompareProgressRelay(Action<string> report) : IProgress<string>
    {
        public void Report(string value) => report(value);
    }

    /// <summary>
    /// 走っている比較の照会（作業ツリーを固める・分岐点・変更一覧）を全部止める。止めた照会は
    /// 「比較を中止しました。」を理由に返す（例外にしない）。これ以降の照会は新しいトークンで普通に走る。
    /// </summary>
    public void CancelCompareWork()
    {
        CancellationTokenSource previous;
        lock (_compareCancelGate)
        {
            previous = _compareCancel;
            _compareCancel = new CancellationTokenSource();
        }
        previous.Cancel();
        previous.Dispose();
    }

    // ===== 作業ツリー（git worktree） =====

    /// <summary>作業ツリーの一覧。<paramref name="includeChangeCounts"/> なら各作業ツリーの未コミット件数も
    /// 数える（作業ツリーごとに <c>git status</c> を1回ずつ起動するので、一覧を見せるときだけ）。
    /// リポジトリの変更通知でまとめて破棄する。</summary>
    public Task<IReadOnlyList<GitWorktreeInfo>> GetWorktreesAsync(bool includeChangeCounts = false) =>
        includeChangeCounts
            ? Cached(ref _cachedWorktreesWithCounts, () => Worktrees.ListAsync(includeChangeCounts: true))
            : Cached(ref _cachedWorktrees, () => Worktrees.ListAsync(includeChangeCounts: false));

    /// <summary>ワークツリーの片付けの材料（大きさ・最後のコミット・既定ブランチへ取り込み済みか・§24.55）。</summary>
    public async Task<IReadOnlyList<GitWorktreeUsage>> InspectWorktreesAsync(
        IReadOnlyList<GitWorktreeInfo> worktrees, IProgress<GitWorktreeUsage>? progress,
        System.Threading.CancellationToken cancellationToken)
    {
        var defaultBranch = await GetDefaultBranchAsync().ConfigureAwait(false);
        return await Worktrees.InspectAsync(worktrees, defaultBranch, progress, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>ブランチの片付けの材料（§24.69）：既定ブランチと、そこへ取り込み済みのローカルブランチ。既定ブランチが決まらなければ空。</summary>
    public async Task<(string? DefaultBranch, IReadOnlySet<string> Merged)> InspectBranchMergesAsync(
        IReadOnlyList<string> branches, System.Threading.CancellationToken cancellationToken)
    {
        var defaultBranch = await GetDefaultBranchAsync().ConfigureAwait(false);
        if (defaultBranch is not { Length: > 0 })
            return (null, new HashSet<string>(StringComparer.Ordinal));
        return (defaultBranch, await Worktrees.GetMergedBranchesAsync(branches, defaultBranch, cancellationToken).ConfigureAwait(false));
    }

    /// <summary>amend の対象に選べるコミット（いまのブランチの主系列・新しい順に 300 件）。いまの変更（<paramref name="paths"/>）が直している行を
    /// 何行書いたかを添える（§24.123）。行の出どころが読めなければ 0 のまま。</summary>
    public async Task<IReadOnlyList<GitAmendCandidate>> GetAmendCandidatesAsync(IReadOnlyList<string> paths)
    {
        var rows = await GetLogAsync(new GitLogQuery { BranchRef = "HEAD", FirstParent = true, Limit = 300 });
        IReadOnlyDictionary<string, int> origins = new Dictionary<string, int>();
        try { origins = await GetLineOriginsAsync(paths); }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or System.IO.IOException) { }
        return rows.Where(row => row.IsCommit && row.Hash is not null).Select(row => new GitAmendCandidate(
            row.Hash!, row.ShortHash ?? row.Hash![..Math.Min(8, row.Hash!.Length)], row.Subject, row.Date ?? "",
            origins.GetValueOrDefault(row.Hash!))).ToList();
    }

    /// <summary>
    /// 未コミットの変更（<paramref name="paths"/>。ステージ済みも作業ツリーも）が直している HEAD の行を、どのコミットが書いたか（§24.123）。
    /// コミット（完全なハッシュ）→ 行数。読めなければ空。
    /// </summary>
    public async Task<IReadOnlyDictionary<string, int>> GetLineOriginsAsync(
        IReadOnlyList<string> paths, System.Threading.CancellationToken cancellationToken = default)
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        if (paths.Count == 0)
            return counts;
        var args = new List<string>
        {
            "--no-optional-locks", GitCompareArgs.LiteralPathspecs, "-c", "core.quotePath=false",
            "diff", "HEAD", "-U0", "--no-color", "--no-ext-diff", "--no-renames", "--",
        };
        args.AddRange(paths);
        var diff = await _runner.RunAsync(cancellationToken, args.ToArray()).ConfigureAwait(false);
        if (!diff.Success)
            return counts;
        foreach (var file in GitLineOrigins.Limit(GitLineOrigins.ParseZeroContextDiff(diff.Output)).GroupBy(r => r.Path))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var blameArgs = new List<string> { "--no-optional-locks", GitCompareArgs.LiteralPathspecs, "blame", "--porcelain" };
            foreach (var range in file)
                blameArgs.Add($"-L{range.Start},+{range.Count}");
            blameArgs.AddRange(new[] { "HEAD", "--", file.Key });
            var blame = await _runner.RunAsync(cancellationToken, blameArgs.ToArray()).ConfigureAwait(false);
            if (blame.Success)
                GitLineOrigins.CountBlame(blame.Output, counts);
        }
        return counts;
    }

    /// <summary>ローカルブランチの名前 → 先頭のコミット（完全なハッシュ）。読めなければ空。</summary>
    public async Task<IReadOnlyDictionary<string, string>> GetLocalBranchTipsAsync()
    {
        var result = await _runner.RunAsync("for-each-ref", "--format=%(objectname) %(refname)", "refs/heads").ConfigureAwait(false);
        var tips = new Dictionary<string, string>(StringComparer.Ordinal);
        if (!result.Success)
            return tips;
        foreach (var line in result.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var space = line.IndexOf(' ');
            if (space > 0 && line[(space + 1)..].StartsWith("refs/heads/", StringComparison.Ordinal))
                tips[line[(space + 1 + "refs/heads/".Length)..]] = line[..space];
        }
        return tips;
    }

    /// <summary>作業ツリーのいまの状態（未コミット・未追跡込み）を tree に固める。</summary>
    public Task<GitWorktreeSnapshot> SnapshotWorktreeAsync(string path) => Worktrees.SnapshotAsync(path);

    /// <summary>基準に対する変更ファイル一覧（未追跡は含まない・リネームは1件）。失敗は理由付きで返る。</summary>
    public Task<GitCompareChanges> GetCompareChangesAsync(string baseRef)
    {
        var token = CompareToken;
        return CachedByKey(_cachedCompareChanges, baseRef,
            () =>
            {
                _compareProgress.Report("変更ファイルを列挙しています…");
                return Compares.GetChangesAsync(baseRef, token);
            },
            changes => changes.IsCanceled, changes => changes);
    }

    /// <summary>
    /// これからコミットする変更の差分（§24.95・コミットメッセージの補完の材料）。ステージ済みの全部（<c>diff --cached</c>）と、
    /// コミット時にステージする作業ツリーのファイル（<paramref name="workingTreePaths"/>）の <c>diff</c>。文脈の行は要らないので <c>-U0</c>。
    /// 読めなければ空（補完は添え物）。
    /// </summary>
    public async Task<string> GetPendingCommitDiffAsync(IReadOnlyList<string> workingTreePaths)
    {
        var staged = await _runner.RunAsync("--no-optional-locks", "diff", "--cached", "-U0", "--no-color", "--no-ext-diff")
            .ConfigureAwait(false);
        var text = staged.Success ? staged.Output : "";
        if (workingTreePaths.Count > 0)
        {
            var args = new List<string> { "--no-optional-locks", "diff", "-U0", "--no-color", "--no-ext-diff", "--" };
            args.AddRange(workingTreePaths);
            var working = await _runner.RunAsync(args.ToArray()).ConfigureAwait(false);
            if (working.Success)
                text += working.Output;
        }
        return text;
    }

    /// <summary>いまのブランチが既定ブランチから分かれて入れたコミット（§24.76）。既定ブランチが決まらない・
    /// いまのブランチが既定ブランチそのものなら空。<see cref="GetOwnCommitsAsync"/> の基準も返す。</summary>
    public async Task<(string? BaseRef, IReadOnlyList<string> Hashes)> GetBranchOwnCommitsAsync(int limit = 500)
    {
        var baseRef = await GetDefaultBranchAsync().ConfigureAwait(false);
        if (baseRef is not { Length: > 0 })
            return (null, Array.Empty<string>());
        return (baseRef, await History.GetOwnCommitsAsync(baseRef, limit).ConfigureAwait(false));
    }

    /// <summary>1 コミットが触ったファイル（最初の親との差）。比較の進み具合・中止の札は使わない（コミット帯のホバーで引くので、
    /// 表示中の比較を止めたり帯の文言を書き換えたりしない、§15.4）。</summary>
    public Task<GitCompareChanges> GetCommitFilesAsync(string hash) => History.GetRangeChangesAsync(null, hash);

    /// <summary>コミット範囲の変更ファイル一覧（失敗・中止は理由付き）。</summary>
    public Task<GitCompareChanges> GetRangeChangesAsync(string? fromHash, string toHash)
    {
        _compareProgress.Report("変更ファイルを列挙しています…");
        return History.GetRangeChangesAsync(fromHash, toHash, CompareToken);
    }

    public async Task<string> GetRangeFileDiffAsync(
        string? fromHash, string toHash, GitCommitFileChange file, int contextLines = 3,
        DiffOptions? options = null)
        => await History.GetRangeFileDiffAsync(fromHash, toHash, file, contextLines, options)
            .ConfigureAwait(false);

    /// <summary>競合の片側（Ours／Theirs）の行を書いたコミット（§24.125）。<paramref name="nearLine"/> は同じ行が何か所にもあるときの目安（作業ツリーでの行）。
    /// 引けなければ理由を返す。</summary>
    public Task<(GitConflictSideOrigin? Origin, string? Error)> GetConflictSideOriginAsync(
        string relativePath, GitConflictSide side, IReadOnlyList<string> sideLines, int nearLine) =>
        _conflictOrigins.GetAsync(relativePath, side, sideLines, nearLine);

    /// <summary>
    /// 所有者が違うために git が拒否したリポジトリを信頼する（<c>git config --global --add safe.directory</c>・§24.91）。
    /// ユーザー全体の git 設定を書くので、確認は呼び出し側の責務。拒否されたリポジトリの中では git がまともに動かないので、
    /// ホームフォルダーで走らせる（<c>--global</c> はどこから書いても同じ）。
    /// </summary>
    public async Task<GitCommandResult> TrustRepositoryAsync(string path)
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var result = await _runner.RunInAsync(home, null, null, CancellationToken.None, GitSafeDirectory.TrustArguments(path))
            .ConfigureAwait(false);
        InvalidateReadCache();
        return result;
    }

    /// <summary>
    /// <c>FETCH_HEAD</c> の場所（§24.92）。更新時刻が「最後に取得した時刻」——Loomo の外（ターミナル）で fetch した分も入る。
    /// ワークツリーでは git が決めた場所になる。リポジトリでないなら null。呼ぶ側は対象ごとに覚えて、時刻はファイルから読む
    /// （毎回 git を起こさない）。
    /// </summary>
    public async Task<string?> GetFetchHeadPathAsync()
    {
        var root = _rootState.CurrentRoot;
        var result = await _runner.RunAsync("rev-parse", "--git-path", "FETCH_HEAD").ConfigureAwait(false);
        if (!result.Success || string.IsNullOrEmpty(root))
            return null;
        var path = result.Output.Trim();
        if (path.Length == 0)
            return null;
        return System.IO.Path.IsPathRooted(path) ? path : System.IO.Path.GetFullPath(System.IO.Path.Combine(root, path));
    }

    // ===== 上流・リモートの管理 =====

    // ── bisect（§24.100） ──────────────────────────────────────────────────

    /// <summary>bisect を始める：<paramref name="bad"/> は悪い版（たいていは HEAD）、<paramref name="good"/> は良かった版。
    /// 返す <see cref="GitBisectStep"/> は git が次に試すためにチェックアウトした版。</summary>
    public async Task<(GitCommandResult Result, GitBisectStep Step)> BisectStartAsync(string bad, string good)
    {
        var result = await _mutations.ExecuteAsync("bisect", "start", bad, good).ConfigureAwait(false);
        return (result, GitBisectParser.Parse(result.Output));
    }

    /// <summary>いまチェックアウトしている版を判定する。犯人が見つかれば <see cref="GitBisectStep.Found"/>。</summary>
    public async Task<(GitCommandResult Result, GitBisectStep Step)> BisectMarkAsync(GitBisectVerdict verdict)
    {
        var word = verdict switch
        {
            GitBisectVerdict.Good => "good",
            GitBisectVerdict.Bad => "bad",
            _ => "skip",
        };
        var result = await _mutations.ExecuteAsync("bisect", word).ConfigureAwait(false);
        return (result, GitBisectParser.Parse(result.Output));
    }

    /// <summary>bisect を終えて、始める前の場所（ブランチ）へ戻る。</summary>
    public Task<GitCommandResult> BisectResetAsync() => _mutations.ExecuteAsync("bisect", "reset");

    /// <summary>bisect の途中か（作業ツリーごとの <c>BISECT_START</c>）。</summary>
    public async Task<bool> IsBisectingAsync()
    {
        var gitDir = await _runner.GetGitDirectoryAsync().ConfigureAwait(false);
        return gitDir is not null && System.IO.File.Exists(System.IO.Path.Combine(gitDir, "BISECT_START"));
    }

    public Task<GitCommandResult> SubmoduleInitAsync(string? path = null) => string.IsNullOrEmpty(path)
        ? Submodules.InitializeAsync()
        : Submodules.InitializeAsync(path);

    public Task<IReadOnlyList<GitStashEntry>> GetStashesAsync() =>
        Cached(ref _cachedStashes, Stashes.GetStashesAsync);

    public Task<string> GetCommitMessageAsync(
        string hash, System.Threading.CancellationToken cancellationToken = default) =>
        cancellationToken.CanBeCanceled
            ? Rebases.GetCommitMessageAsync(hash, cancellationToken)
            : CachedCommitMessage(hash);

    public async Task<(IReadOnlyList<RebasePlanEntry> Entries, string? Error)> GetRebaseCandidatesAsync(string fromHash)
        => await Rebases.GetCandidatesAsync(fromHash).ConfigureAwait(false);

    public Task<GitCommandResult> RunAsync(params string[] args) => _runner.RunAsync(args);

    /// <summary>リポジトリを変える 1 コマンドを走らせ、変わったことを知らせる。</summary>
    public Task<GitCommandResult> MutateAsync(params string[] args) => _mutations.ExecuteAsync(args);

    /// <summary>外部変更を取り込む前など、次の照会を必ず Git へ通すためのキャッシュ破棄。</summary>
    /// <summary>ワークツリー一覧のキャッシュだけを捨てる。ワークツリーは Loomo の外（エージェント等）で作られ・
    /// 消され、こちらのリポジトリ監視には必ずしも現れない——それを拾い直すためだけに、ブランチや状態の
    /// キャッシュまで巻き添えにしない。</summary>
    public void InvalidateWorktreeCache()
    {
        lock (_readCacheGate)
        {
            _cachedWorktrees = null;
            _cachedWorktreesWithCounts = null;
        }
    }

    public void InvalidateReadCache()
    {
        lock (_readCacheGate)
        {
            _cachedStatus = null;
            _cachedRemotes = null;
            _cachedRemoteUrls = null;
            _cachedBranches = null;
            _cachedTags = null;
            _cachedSubmodules = null;
            _cachedStashes = null;
            _cachedComparableRefs = null;
            _cachedWorktrees = null;
            _cachedWorktreesWithCounts = null;
            _cachedLogs.Clear();
            _cachedCommitMessages.Clear();
            _cachedDefaultBranches.Clear();
            _cachedCompareResolutions.Clear();
            _cachedCompareChanges.Clear();
        }
    }

    private Task<string> CachedCommitMessage(string hash)
        => CachedByKey(_cachedCommitMessages, hash, () => Rebases.GetCommitMessageAsync(hash));

    /// <summary>キー付きの読み取りキャッシュ。<see cref="Cached{T}"/> と同じく<b>失敗した Task を
    /// 握り込まない</b>——握ると、git が1回起動に失敗しただけで同じ問い合わせが永久に同じ例外を
    /// 返し続ける（辞書側だけこの規則から外れていた）。</summary>
    private Task<T> CachedByKey<TKey, T>(
        Dictionary<TKey, Task<T>> cache, TKey key, Func<Task<T>> loader) where TKey : notnull
        => CachedByKey<TKey, T, T>(cache, key, loader, _ => false, value => value);

    /// <summary>キー付きの読み取りキャッシュ（<paramref name="loader"/> が成否も返す版）。
    /// 「git が失敗したので空」を成功した答えとして覚えないための入口——キャッシュに載せるのは
    /// <paramref name="select"/> が取り出した値だけで、失敗と判定された答えは覚えない。</summary>
    private Task<T> CachedByKey<TKey, TResult, T>(
        Dictionary<TKey, Task<T>> cache, TKey key, Func<Task<TResult>> loader,
        Func<TResult, bool> failed, Func<TResult, T> select) where TKey : notnull
    {
        lock (_readCacheGate)
        {
            if (cache.TryGetValue(key, out var cached))
            {
                if (cached is not ({ IsFaulted: true } or { IsCanceled: true }))
                    return cached;
                cache.Remove(key);
            }
            var transient = false;
            Task<T>? task = null;
            task = Load();
            if (!transient)
                cache[key] = task;
            return task;

            async Task<T> Load()
            {
                var result = await loader().ConfigureAwait(false);
                // 答えを返す前に外す。返したあとだと、すぐ引き直した人がまだ残っている失敗を掴む。
                if (failed(result))
                    lock (_readCacheGate)
                    {
                        transient = true;
                        if (cache.TryGetValue(key, out var current) && ReferenceEquals(current, task))
                            cache.Remove(key);
                    }
                return select(result);
            }
        }
    }

    private Task<T> Cached<T>(ref Task<T>? cache, Func<Task<T>> loader)
    {
        lock (_readCacheGate)
        {
            // 失敗した Task を握り込まない。握ると一度の git 失敗がキャッシュを毒し、
            // 以後の呼び出しが全部——git を1回も起動しないまま——同じ例外を返し続ける。
            if (cache is { IsFaulted: true } or { IsCanceled: true }) cache = null;
            return cache ??= loader();
        }
    }

}
