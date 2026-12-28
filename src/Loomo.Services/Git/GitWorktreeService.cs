using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using sk0ya.Loomo.Core.Files;

namespace sk0ya.Loomo.Services;

/// <summary>
/// 作業ツリー（<c>git worktree</c>）の照会・作成・削除・ロック・掃除と、作業ツリーの「いまの状態」の
/// スナップショット。作成・削除は他の変更系と同じく <see cref="GitMutationExecutor"/> を通す
/// （Git パネル・ペインが読み直す通知が出る）。
/// </summary>
public sealed class GitWorktreeService
{
    private readonly GitRootState _rootState;
    private readonly GitCommandRunner _runner;
    private readonly GitMutationExecutor _mutations;

    public GitWorktreeService(GitRootState rootState, GitCommandRunner runner, GitMutationExecutor mutations)
    {
        _rootState = rootState;
        _runner = runner;
        _mutations = mutations;
    }

    /// <summary>
    /// 作業ツリーの一覧。<paramref name="includeChangeCounts"/> なら各作業ツリーで <c>git status</c> を
    /// 並列に引いて未コミットの件数を付ける（比較基準の選択肢のように名前だけ要る場面では引かない）。
    /// 失敗（リポジトリでない・git が古くて worktree を知らない）は空一覧。
    /// </summary>
    public async Task<IReadOnlyList<GitWorktreeInfo>> ListAsync(bool includeChangeCounts)
    {
        var result = await _runner.RunAsync(GitWorktreeArgs.ListArgs()).ConfigureAwait(false);
        if (!result.Success) return Array.Empty<GitWorktreeInfo>();

        var parsed = GitWorktreeParser.Parse(result.Output);
        var current = CurrentWorktree(parsed, _rootState.CurrentRoot);
        var marked = parsed.Select(w => ReferenceEquals(w, current) ? w with { IsCurrent = true } : w).ToList();
        if (!includeChangeCounts) return marked;

        var counted = await Task.WhenAll(marked.Select(async w =>
            w with { ChangeCount = await CountChangesAsync(w).ConfigureAwait(false) })).ConfigureAwait(false);
        return counted;
    }

    /// <summary>
    /// いま Git 操作の対象になっているフォルダーを含む作業ツリー。入れ子（リポジトリの中に置いた作業ツリー）
    /// ではメインも外側で一致するので、<b>いちばん深い</b>一致を選ぶ。
    /// </summary>
    public static GitWorktreeInfo? CurrentWorktree(IReadOnlyList<GitWorktreeInfo> worktrees, string? currentRoot)
    {
        if (string.IsNullOrEmpty(currentRoot)) return null;
        return worktrees
            .Where(w => !w.IsBare && WorkspacePaths.IsWithin(w.Path, currentRoot))
            .OrderByDescending(w => w.Path.Length)
            .FirstOrDefault();
    }

    public async Task<GitCommandResult> AddAsync(GitWorktreeAddRequest request)
    {
        string[] args;
        try
        {
            args = GitWorktreeArgs.AddArgs(request);
        }
        catch (ArgumentException ex)
        {
            return new GitCommandResult(-1, "", ex.Message);
        }
        // 起点は作る前に確かめる（作った後の HEAD は同じでも、名前で覚えたいのは「いまの枝」のほう）。
        var origin = request.Mode == GitWorktreeAddMode.NewBranch
            ? await OriginNameAsync(request.StartPoint).ConfigureAwait(false)
            : null;
        var result = await _mutations.ExecuteAsync(args).ConfigureAwait(false);
        if (result.Success && origin is not null && request.Branch is { } branch)
            await RecordOriginAsync(branch.Trim(), origin).ConfigureAwait(false);
        return result;
    }

    /// <summary>
    /// 新しいブランチの「ブランチ元」を <c>branch.&lt;名前&gt;.loomo-base</c> に覚える（「ブランチ元から入れた変更」の起点）。
    /// git 自身は切った元を記録しない——reflog の「Created from」は期限で消え、起点を省くと「HEAD」としか
    /// 残らない。ブランチの設定節に置くのは、ブランチを消すと git が節ごと消してくれるから（掃除が要らない）。
    /// 覚えられなくても作成は成功しているので、失敗は黙って捨てる（比較のときに既定ブランチへ落ちるだけ）。
    /// </summary>
    private Task<GitCommandResult> RecordOriginAsync(string branch, string origin)
        => _runner.RunAsync("config", GitWorktreeArgs.OriginConfigKey(branch), origin);

    /// <summary>起点を名前で：明示されていればそれ、省略（＝HEAD）ならいまの枝の名前、デタッチならそのコミット。</summary>
    private async Task<string?> OriginNameAsync(string? startPoint)
    {
        var value = startPoint?.Trim();
        if (!string.IsNullOrEmpty(value) && !string.Equals(value, "HEAD", StringComparison.Ordinal))
            return value;
        var branch = await _runner.RunAsync("symbolic-ref", "--quiet", "--short", "HEAD").ConfigureAwait(false);
        if (branch.Success && branch.Output.Trim() is { Length: > 0 } name)
            return name;
        return await ResolveCommitAsync("HEAD").ConfigureAwait(false);
    }

    public async Task<GitCommandResult> RemoveAsync(string path, bool force)
    {
        var worktrees = await ListAsync(includeChangeCounts: false).ConfigureAwait(false);
        if (GitWorktreeArgs.NestedProblem(GitWorktreeArgs.NestedIn(worktrees, path)) is { } nested)
            return new GitCommandResult(-1, "", nested);
        // 引き継いだジャンクション（§24.48）は先に外す——残したまま消すと、リンクの先（元のワークツリーの
        // node_modules など）の中身まで消しかねない。外せなくても git の判断はそのまま仰ぐ。
        if (Directory.Exists(path))
            GitWorktreeCarryOver.Unlink(path, await CarryRecordFileAsync(path).ConfigureAwait(false));

        // 戻せるように退避してから消す（§24.134）。退避できなければ消さない。変更が無く枝もあるものは、枝が残るので要らない。
        string? backup = null;
        var target = worktrees.FirstOrDefault(w => w.IsSamePath(path));
        if (Directory.Exists(path) && (force || target is { Branch: null }))
        {
            var (name, error) = await BackupAsync(path, target?.Branch).ConfigureAwait(false);
            if (name is null)
                return new GitCommandResult(-1, "", $"未コミットの変更を退避できなかったので、削除しませんでした: {error}");
            backup = name;
        }
        var result = await _mutations.ExecuteAsync(GitWorktreeArgs.RemoveArgs(path, force)).ConfigureAwait(false);
        // 途中まで消えて失敗することがある（使用中のファイル）ので、フォルダーが無傷と言えない強制削除の退避は残す。
        if (!result.Success && !force && backup is not null)
            await _runner.RunAsync("update-ref", "-d", backup).ConfigureAwait(false);
        return result;
    }

    /// <summary><paramref name="path"/> の中に置かれた別のワークツリー（§24.134）。</summary>
    public async Task<IReadOnlyList<GitWorktreeInfo>> FindNestedAsync(string path)
        => GitWorktreeArgs.NestedIn(await ListAsync(includeChangeCounts: false).ConfigureAwait(false), path);

    /// <summary>いまの状態（未追跡を含み、無視されたものは除く）を退避の参照に留める。期限の切れた退避はここで捨てる。</summary>
    private async Task<(string? RefName, string? Error)> BackupAsync(string path, string? branch)
    {
        var snapshot = await SnapshotAsync(path).ConfigureAwait(false);
        if (snapshot.Tree is not { } tree)
            return (null, snapshot.Error);
        if (await ResolveCommitAsync("HEAD", path).ConfigureAwait(false) is not { } head)
            return (null, "コミットがまだありません。");
        var commit = await _runner.RunInAsync(path, GitWorktreeBackups.Identity, null, CancellationToken.None,
            "commit-tree", tree, "-p", head, "-m", GitWorktreeBackups.Subject(Path.GetFullPath(path), branch)).ConfigureAwait(false);
        if (!commit.Success)
            return (null, commit.Message);
        var now = DateTimeOffset.UtcNow;
        foreach (var old in await ListBackupsAsync().ConfigureAwait(false))
            if (now - old.RemovedAt > GitWorktreeBackups.KeepFor)
                await _runner.RunAsync("update-ref", "-d", old.RefName).ConfigureAwait(false);
        var name = GitWorktreeBackups.NewRefName(now);
        var update = await _runner.RunAsync("update-ref", name, commit.Output.Trim()).ConfigureAwait(false);
        return update.Success ? (name, null) : (null, update.Message);
    }

    /// <summary>退避してあるワークツリー。新しい順。</summary>
    public async Task<IReadOnlyList<GitWorktreeBackup>> ListBackupsAsync()
    {
        var result = await _runner.RunAsync(GitWorktreeBackups.ListArgs()).ConfigureAwait(false);
        return result.Success ? GitWorktreeBackups.Parse(result.Output) : [];
    }

    /// <summary>
    /// 消したワークツリーを元の場所に作り直し、退避した状態を未コミットの変更として戻す（§24.134）。
    /// ブランチが無くなった・先へ進んだ・ほかで使われているときは、消したときのコミットへデタッチで作る
    /// ——進んだブランチの上に古い中身を置くと、進んだ分を取り消す変更に見えるため。戻せたら退避を捨てる。
    /// </summary>
    public async Task<GitCommandResult> RestoreBackupAsync(GitWorktreeBackup backup)
    {
        if (Directory.Exists(backup.Path) && Directory.EnumerateFileSystemEntries(backup.Path).Any())
            return new GitCommandResult(-1, "", $"同じ場所にフォルダーがあります: {backup.Path}");
        if (await ResolveCommitAsync(backup.RefName + "^").ConfigureAwait(false) is not { } head)
            return new GitCommandResult(-1, "", "退避したときのコミットが見つかりません。");

        await _runner.RunAsync(GitWorktreeArgs.PruneArgs()).ConfigureAwait(false);
        var inUse = (await ListAsync(includeChangeCounts: false).ConfigureAwait(false)).Any(w => w.Branch == backup.Branch);
        var onBranch = backup.Branch is { } branch && !inUse
            && await ResolveCommitAsync("refs/heads/" + branch).ConfigureAwait(false) == head;
        var add = await _mutations.ExecuteAsync(onBranch
            ? ["worktree", "add", backup.Path, backup.Branch!]
            : ["worktree", "add", "--detach", backup.Path, head]).ConfigureAwait(false);
        if (!add.Success)
            return add;

        var read = await _runner.RunInAsync(backup.Path, null, null, CancellationToken.None,
            "read-tree", "-m", "-u", "HEAD", backup.RefName).ConfigureAwait(false);
        if (!read.Success)
            return read;
        // 中身は作業ツリーに置いたまま、ステージだけ HEAD へ戻す（ステージの別までは退避していない）。
        var reset = await _runner.RunInAsync(backup.Path, null, null, CancellationToken.None,
            "reset", "--quiet").ConfigureAwait(false);
        if (!reset.Success)
            return reset;
        await _runner.RunAsync("update-ref", "-d", backup.RefName).ConfigureAwait(false);
        _mutations.NotifyRepositoryChanged();
        return add;
    }

    /// <summary>ワークツリーへ引き継ぐもの（§24.48）。リポジトリ共通の設定に覚えたもの。</summary>
    public async Task<IReadOnlyList<string>> GetCarryEntriesAsync()
    {
        var result = await _runner.RunAsync("config", "--get", GitWorktreeCarryOver.ConfigKey).ConfigureAwait(false);
        return result.Success ? GitWorktreeCarryOver.Parse(result.Output) : [];
    }

    /// <summary>作ったワークツリーへ、いまのワークツリーから引き継ぐ（§24.48）。引き継ぐものはリポジトリの設定に覚える
    /// （空にしたら忘れる）。</summary>
    public async Task<GitWorktreeCarryResult> CarryOverAsync(string targetPath, IReadOnlyList<string> entries)
    {
        if (entries.Count == 0)
        {
            await _runner.RunAsync("config", "--unset", GitWorktreeCarryOver.ConfigKey).ConfigureAwait(false);
            return GitWorktreeCarryResult.Empty;
        }
        await _runner.RunAsync("config", GitWorktreeCarryOver.ConfigKey, GitWorktreeCarryOver.Format(entries)).ConfigureAwait(false);
        var top = await _runner.RunAsync("rev-parse", "--show-toplevel").ConfigureAwait(false);
        if (!top.Success || top.Output.Trim() is not { Length: > 0 } source)
            return new GitWorktreeCarryResult([], [], [], entries);
        source = Path.GetFullPath(source);
        var record = await CarryRecordFileAsync(targetPath).ConfigureAwait(false);
        return await Task.Run(() => GitWorktreeCarryOver.Apply(source, targetPath, entries, record)).ConfigureAwait(false);
    }

    /// <summary>そのワークツリーの git ディレクトリにある、作ったジャンクションの控え。</summary>
    private async Task<string?> CarryRecordFileAsync(string worktreePath)
    {
        var gitDir = await _runner.RunInAsync(
            worktreePath, null, null, CancellationToken.None, "rev-parse", "--absolute-git-dir").ConfigureAwait(false);
        return gitDir.Success && gitDir.Output.Trim() is { Length: > 0 } dir
            ? Path.Combine(dir, GitWorktreeCarryOver.RecordFileName)
            : null;
    }

    public Task<GitCommandResult> PruneAsync() => _mutations.ExecuteAsync(GitWorktreeArgs.PruneArgs());

    public Task<GitCommandResult> LockAsync(string path, string? reason)
        => _mutations.ExecuteAsync(GitWorktreeArgs.LockArgs(path, reason));

    public Task<GitCommandResult> UnlockAsync(string path)
        => _mutations.ExecuteAsync(GitWorktreeArgs.UnlockArgs(path));

    public Task<GitCommandResult> RepairAsync(string movedPath)
        => _mutations.ExecuteAsync(GitWorktreeArgs.RepairArgs(movedPath));

    /// <summary>
    /// 作業ツリーの「いまの状態」（未コミットの編集・ステージ・<b>未追跡</b>を含む。ignore されたものは除く）を
    /// tree オブジェクトに固めて返す。<b>相手の作業ツリーにもインデックスにも一切書かない</b>——
    /// インデックスを一時ファイルへ複製し、<c>GIT_INDEX_FILE</c> をそこへ向けて <c>add -A</c> → <c>write-tree</c>
    /// する（複製元の stat 情報が効くので、変わっていないファイルは読み直さない）。
    ///
    /// <para><c>git stash create</c> を使わないのは、未追跡ファイルを含められないため——別の作業ツリーで
    /// 新しく作ったファイルが比較に出ないのでは「向こうの作業中の状態と比べる」にならない。
    /// commit ではなく tree を返すのは、日時が入らず<b>同じ内容なら同じハッシュ</b>になるため
    /// （読み直しのたびに基準が変わったことにならない）。オブジェクトは作業ツリー間で共有されるので、
    /// 得たハッシュはどの作業ツリーの <c>git diff</c> にもそのまま渡せる。</para>
    /// </summary>
    public async Task<GitWorktreeSnapshot> SnapshotAsync(string worktreePath, CancellationToken cancellationToken = default)
    {
        if (!Directory.Exists(worktreePath))
            return new GitWorktreeSnapshot(null, $"ワークツリーのフォルダーがありません: {worktreePath}");

        var indexQuery = await _runner.RunInAsync(
            worktreePath, null, GitCommandRunner.TimeoutFor(cancellationToken), cancellationToken, "rev-parse", "--git-path", "index").ConfigureAwait(false);
        if (!indexQuery.Success)
            return new GitWorktreeSnapshot(null, $"ワークツリーを読めませんでした: {indexQuery.Message}");
        var indexPath = indexQuery.Output.Trim();
        if (!Path.IsPathRooted(indexPath))
            indexPath = Path.Combine(worktreePath, indexPath);

        var temp = Path.Combine(Path.GetTempPath(), $"loomo-worktree-{Guid.NewGuid():N}.index");
        try
        {
            if (File.Exists(indexPath))
                File.Copy(indexPath, temp);
            var environment = new Dictionary<string, string> { ["GIT_INDEX_FILE"] = temp };

            var add = await _runner.RunInAsync(
                worktreePath, environment, GitCommandRunner.TimeoutFor(cancellationToken), cancellationToken, "add", "--all").ConfigureAwait(false);
            if (!add.Success)
                return new GitWorktreeSnapshot(null, $"ワークツリーの状態を固められませんでした: {add.Message}");

            var tree = await _runner.RunInAsync(
                worktreePath, environment, GitCommandRunner.TimeoutFor(cancellationToken), cancellationToken, "write-tree").ConfigureAwait(false);
            var hash = tree.Output.Trim();
            return tree.Success && hash.Length > 0
                ? new GitWorktreeSnapshot(hash, null)
                : new GitWorktreeSnapshot(null, $"ワークツリーの状態を固められませんでした: {tree.Message}");
        }
        catch (IOException ex)
        {
            return new GitWorktreeSnapshot(null, $"インデックスを複製できませんでした: {ex.Message}");
        }
        catch (UnauthorizedAccessException ex)
        {
            return new GitWorktreeSnapshot(null, $"インデックスを複製できませんでした: {ex.Message}");
        }
        finally
        {
            TryDelete(temp);
            TryDelete(temp + ".lock");
        }
    }

    /// <summary>ref（ブランチ・タグ・ハッシュ・<c>HEAD~2</c> 等）をコミットのハッシュへ。無ければ null。</summary>
    public async Task<string?> ResolveCommitAsync(string reference, string? workingDirectory = null)
    {
        var args = GitCompareArgs.VerifyCommitArgs(reference);
        var result = workingDirectory is null
            ? await _runner.RunAsync(args).ConfigureAwait(false)
            : await _runner.RunInAsync(workingDirectory, null, null, CancellationToken.None, args).ConfigureAwait(false);
        var hash = result.Output.Trim();
        return result.Success && hash.Length > 0 ? hash : null;
    }

    /// <summary>
    /// 片付けの材料を集める（§24.55）：大きさ・最後のコミットの時刻・既定ブランチへ取り込み済みか。
    /// 大きさは数十万ファイルを歩くことがあるので 1 つずつ裏で数え、終わったものから <paramref name="progress"/> へ出す。
    /// メイン・bare・消えたものは数えない（片付けの対象にならない／数えようがない）。
    /// </summary>
    public async Task<IReadOnlyList<GitWorktreeUsage>> InspectAsync(
        IReadOnlyList<GitWorktreeInfo> worktrees, string? defaultBranch,
        IProgress<GitWorktreeUsage>? progress, CancellationToken cancellationToken)
    {
        var merged = new HashSet<string>(StringComparer.Ordinal);
        if (defaultBranch is { Length: > 0 })
        {
            var result = await _runner.RunAsync(cancellationToken,
                "branch", "--merged", defaultBranch, "--format=%(refname:short)").ConfigureAwait(false);
            if (result.Success)
                merged = GitWorktreeCleanup.ParseMergedBranches(result.Output);
        }
        var defaultLocal = defaultBranch is { } d && d.IndexOf('/') is var slash and > 0 ? d[(slash + 1)..] : defaultBranch;

        var usages = new List<GitWorktreeUsage>();
        foreach (var worktree in worktrees)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (worktree.IsMain || worktree.IsBare || !worktree.Exists)
                continue;
            var size = await Task.Run(() => GitWorktreeCleanup.MeasureDirectory(worktree.Path, cancellationToken),
                cancellationToken).ConfigureAwait(false);
            var log = await _runner.RunInAsync(worktree.Path, null, null, cancellationToken,
                "log", "-1", "--format=%ct", "HEAD").ConfigureAwait(false);
            DateTime? lastCommit = log.Success && long.TryParse(log.Output.Trim(), out var seconds)
                ? DateTimeOffset.FromUnixTimeSeconds(seconds).UtcDateTime
                : null;
            bool? isMerged = worktree.Branch is not { } branch || defaultBranch is null
                    || string.Equals(branch, defaultLocal, StringComparison.Ordinal)
                ? null
                : merged.Contains(branch)
                    ? await HasOwnWorkAsync(branch, defaultBranch, cancellationToken).ConfigureAwait(false)
                    : await IsContentMergedAsync(branch, defaultBranch, cancellationToken).ConfigureAwait(false);
            var usage = new GitWorktreeUsage(worktree.Path, size, lastCommit, isMerged, defaultBranch);
            usages.Add(usage);
            progress?.Report(usage);
        }
        return usages;
    }

    /// <summary>
    /// ローカルブランチのうち、既定ブランチへ本当に取り込み済みのもの（§24.69 のブランチの片付け）。判定はワークツリーの片付けと同じ
    /// ——<c>--merged</c> に載り、作業の跡がある（作っただけのブランチは数えない）。既定ブランチ自身は含めない。
    /// </summary>
    public async Task<IReadOnlySet<string>> GetMergedBranchesAsync(
        IReadOnlyList<string> branches, string defaultBranch, CancellationToken cancellationToken)
    {
        var result = await _runner.RunAsync(cancellationToken,
            "branch", "--merged", defaultBranch, "--format=%(refname:short)").ConfigureAwait(false);
        if (!result.Success)
            return new HashSet<string>(StringComparer.Ordinal);
        var listed = GitWorktreeCleanup.ParseMergedBranches(result.Output);
        var defaultLocal = GitBranchCleanup.LocalName(defaultBranch);
        var merged = new HashSet<string>(StringComparer.Ordinal);
        foreach (var branch in branches)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (listed.Contains(branch) && !string.Equals(branch, defaultLocal, StringComparison.Ordinal)
                && await HasOwnWorkAsync(branch, defaultBranch, cancellationToken).ConfigureAwait(false))
                merged.Add(branch);
        }
        return merged;
    }

    /// <summary>
    /// <c>--merged</c> に載らないブランチのうち、変更の中身が既定ブランチに入っているもの（スカッシュマージ・§24.136）。
    /// ホスティングには聞かないので、Azure DevOps や gh の無い環境でも効く。
    /// </summary>
    public async Task<IReadOnlySet<string>> GetContentMergedBranchesAsync(
        IEnumerable<string> branches, string defaultBranch, CancellationToken cancellationToken)
    {
        var merged = new HashSet<string>(StringComparer.Ordinal);
        foreach (var branch in branches)
            if (!string.Equals(branch, GitBranchCleanup.LocalName(defaultBranch), StringComparison.Ordinal)
                && await IsContentMergedAsync(branch, defaultBranch, cancellationToken).ConfigureAwait(false))
                merged.Add(branch);
        return merged;
    }

    /// <summary>ブランチの変更全体を分岐点からの 1 コミットに畳み、同じ変更が既定ブランチにあるかを <c>git cherry</c> で見る。
    /// 取り込むときに中身を直していると当たらない（そのときは取り込み済みと言わない）。</summary>
    private async Task<bool> IsContentMergedAsync(string branch, string defaultBranch, CancellationToken cancellationToken)
    {
        var reference = "refs/heads/" + branch;
        var fork = await _runner.RunAsync(cancellationToken, "merge-base", defaultBranch, reference).ConfigureAwait(false);
        if (!fork.Success || fork.Output.Trim() is not { Length: > 0 } forkHash) return false;
        var trees = await _runner.RunAsync(cancellationToken,
            "rev-parse", forkHash + "^{tree}", reference + "^{tree}").ConfigureAwait(false);
        var hashes = trees.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        // 差し引きの変更が無いブランチは比べるものが無い。
        if (!trees.Success || hashes.Length != 2 || hashes[0] == hashes[1]) return false;
        // 日時を固定する——調べるたびに別のオブジェクトを増やさない。
        var environment = new Dictionary<string, string>(GitWorktreeBackups.Identity)
        {
            ["GIT_AUTHOR_DATE"] = "2000-01-01T00:00:00Z", ["GIT_COMMITTER_DATE"] = "2000-01-01T00:00:00Z",
        };
        var root = _rootState.CurrentRoot;
        if (string.IsNullOrEmpty(root)) return false;
        var squashed = await _runner.RunInAsync(root, environment, null, cancellationToken,
            "commit-tree", hashes[1], "-p", forkHash, "-m", "squash").ConfigureAwait(false);
        if (!squashed.Success) return false;
        var cherry = await _runner.RunAsync(cancellationToken, "cherry", defaultBranch, squashed.Output.Trim()).ConfigureAwait(false);
        return cherry.Success && cherry.Output.TrimStart().StartsWith('-');
    }

    /// <summary>
    /// <c>--merged</c> に載ったブランチが、本当に作業を終えて取り込まれたものか。作ったばかりで自前のコミットが無い
    /// ブランチ（§24.56 で課題から起こした直後など）も <c>--merged</c> には載るので、それを「取り込み済み」として
    /// 片付けの候補に出さない。reflog で作業の跡を見て、reflog が無ければ先端が既定ブランチと同じかで判断する。
    /// </summary>
    private async Task<bool> HasOwnWorkAsync(string branch, string defaultBranch, CancellationToken cancellationToken)
    {
        var reflog = await _runner.RunAsync(cancellationToken,
            "reflog", "show", "--format=%gs", "refs/heads/" + branch, "--").ConfigureAwait(false);
        if (reflog.Success && GitWorktreeCleanup.ReflogShowsOwnWork(reflog.Output) is { } fromReflog)
            return fromReflog;

        var tips = await _runner.RunAsync(cancellationToken,
            "rev-parse", "refs/heads/" + branch, defaultBranch).ConfigureAwait(false);
        if (!tips.Success) return false;
        var hashes = tips.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return hashes.Length == 2 && !string.Equals(hashes[0], hashes[1], StringComparison.Ordinal);
    }

    private async Task<int?> CountChangesAsync(GitWorktreeInfo worktree)
    {
        if (!worktree.Exists || worktree.IsBare) return null;
        var result = await _runner.RunInAsync(
            worktree.Path, null, null, CancellationToken.None, GitWorktreeArgs.StatusArgs()).ConfigureAwait(false);
        if (!result.Success) return null;
        return result.Output.Split('\n').Count(line => line.TrimEnd('\r').Length > 0);
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch (IOException) { /* 一時ファイルの取り残しは害が無い */ }
        catch (UnauthorizedAccessException) { }
    }
}
