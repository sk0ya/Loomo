using System.IO;
using System.Text.Json.Nodes;
using sk0ya.Loomo.Services.ClaudeCode;

namespace sk0ya.Loomo.App.Views;

/// <summary>
/// ShellWindow: Claude がしたことを Diff で見る入口（§15.4）。
/// <list type="bullet">
/// <item>ターミナルの札：Claude がファイルを変えたターンを終えたら（Stop フック）、そのタブの右上に札を出す。押すと
///   この会話で Claude が最初に作ったコミットの前から作業中までを Diff に出す（コミットの一覧で 1 つ・一部に絞れる）。</item>
/// <item>範囲は記録から決める（<see cref="ClaudeWorkScopeResolver"/>）——会話を再開しても同じ起点になる。</item>
/// </list>
/// </summary>
public partial class ShellWindow {
    /// <summary>Stop フックから：記録を読み、ターンで何か変えていれば札を出す。重い読み（記録・git）は裏で。</summary>
    private async Task PostClaudeChangesNoticeAsync(Guid tabId, JsonObject hookEvent) {
        if ((string?)hookEvent["transcript_path"] is not { Length: > 0 } transcript)
            return;
        var hookCwd = (string?)hookEvent["cwd"];
        try {
            var posted = await Task.Run(async () => {
                var work = ClaudeSessionWorkReader.Read(transcript);
                if (!work.LastTurnChanged)
                    return null;
                if (work.Cwd is null && hookCwd is { Length: > 0 })
                    work = work with { Cwd = hookCwd };
                if (await ClaudeWorkScopeResolver.ResolveAsync(_git, work) is not { } scope)
                    return null;
                var repository = _git.For(scope.RepositoryRoot);
                repository.InvalidateReadCache();   // 基準ごとの答えを覚えているので、ターンをまたいだ古い数を使わない
                var changes = await repository.GetCompareChangesAsync(scope.StartCommit);
                return ((ClaudeWorkScope Scope, int Files)?)(scope, changes.Files.Count);
            });
            if (posted is not { } notice || _terminalTabs.All(tab => tab.Id != tabId))
                return;
            if (notice.Files == 0 && notice.Scope.CommitCount == 0)
                return;   // 書いて元に戻した・何も残っていない：見せる差分が無い
            _vm.ClaudeChanges.Post(tabId, notice.Scope, notice.Files);
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException) {
            System.Diagnostics.Trace.WriteLine($"Claude の変更の札を作れませんでした: {ex.Message}");
        }
    }

    /// <summary>
    /// MCP の <c>show_diff</c>（§15.4）。場所は渡されたフォルダー（ワークスペースの中か、ワークスペースのリポジトリのワークツリー）、
    /// 無ければ呼んだ Claude の作業フォルダー。範囲の指定が無ければ札と同じ「この会話でしたこと」。フォーカスは奪わない。
    /// </summary>
    private async Task<LoomoRoomResult> ShowDiffFromClaudeAsync(LoomoCaller? caller, LoomoDiffRequest request) {
        var transcript = caller?.Tab is { } tab ? _paneActivity.AgentSessionOf(tab)?.TranscriptPath : null;
        var resolved = await Task.Run<(DiffOpenTarget? Target, string Message)>(async () => {
            var work = transcript is { Length: > 0 } ? ClaudeSessionWorkReader.Read(transcript) : ClaudeSessionWork.Empty;
            string? folder;
            if (request.Folder is { } asked) {
                folder = ResolveDiffFolder(asked);
                if (folder is null)
                    return (null, "That folder is not a repository or worktree of the user's workspace (or does not exist).");
            } else {
                folder = work.Cwd ?? _workspace.PrimaryFolder;
            }
            if (folder is null || ClaudeWorkScopeResolver.FindWorkingRoot(folder) is not { } found)
                return (null, "That folder is not inside a git repository.");
            var repository = _git.For(found.Root);
            var place = found.IsWorktree ? Path.GetFileName(found.Root.TrimEnd('\\', '/')) : await repository.GetHeadBranchAsync() ?? "HEAD";

            if (request.Commit is { } commitRef) {
                if (await repository.ResolveCommitAsync(commitRef) is not { } commit)
                    return (null, $"No commit \"{commitRef}\" in {found.Root}.");
                if (await repository.ResolveCommitAsync(commit + "^") is not { } parent)
                    return (null, $"{commitRef} is the root commit; open it from the Git pane instead.");
                return (new DiffOpenTarget.CommitScope(found.Root, parent, commit, $"{DiffOpenTarget.Short(commit)}（{place}）"),
                    $"Shown in the diff pane: commit {DiffOpenTarget.Short(commit)} in {found.Root}.");
            }
            if (request.From is { } fromRef) {
                var start = fromRef;
                if (request.MergeBase) {
                    if (await repository.GetMergeBaseAsync(fromRef, request.To ?? "HEAD") is not { } mergeBase)
                        return (null, $"\"{fromRef}\" and \"{request.To ?? "HEAD"}\" have no merge base.");
                    start = mergeBase;
                }
                if (await repository.ResolveCommitAsync(start) is null)
                    return (null, $"No commit \"{fromRef}\" in {found.Root}.");
                if (request.To is { } toRef && await repository.ResolveCommitAsync(toRef) is null)
                    return (null, $"No commit \"{toRef}\" in {found.Root}.");
                var end = request.To ?? "作業中";
                return (new DiffOpenTarget.CommitScope(found.Root, start, request.To, $"{Shorten(fromRef)} → {Shorten(end)}（{place}）"),
                    $"Shown in the diff pane: {fromRef}{(request.MergeBase ? " (merge base)" : "")} → {request.To ?? "uncommitted state"} in {found.Root}.");
            }
            // 範囲の指定なし：この会話で Claude がしたこと（札と同じ）。
            if (await ClaudeWorkScopeResolver.ResolveAsync(_git, work with { Cwd = folder }) is not { } scope)
                return (null, "Could not find the repository's HEAD (empty repository?).");
            return (ClaudeWorkTarget(scope),
                scope.CommitCount > 0
                    ? $"Shown in the diff pane: your {scope.CommitCount} commit(s) in this conversation plus uncommitted changes, in {scope.RepositoryRoot}."
                    : $"Shown in the diff pane: uncommitted changes in {scope.RepositoryRoot} (no commits from this conversation found).");
        });
        if (resolved.Target is not { } target)
            return new LoomoRoomResult(false, resolved.Message);
        await WithoutStealingFocusAsync(() => {
            ShowDiff(target, takeFocus: false);
            return Task.FromResult(true);
        });
        return new LoomoRoomResult(true, resolved.Message + " The user can narrow it to single commits from the commit list.");
    }

    private static string Shorten(string reference) => reference.Length >= 40 && reference.All(Uri.IsHexDigit) ? reference[..7] : reference;

    /// <summary><c>show_diff</c> の場所：ワークスペースの中のフォルダー、またはワークスペースにあるリポジトリのワークツリー
    /// （ワークツリーはリポジトリの外に置かれることが多い）。どちらでもなければ null。</summary>
    private string? ResolveDiffFolder(string path) {
        if (ResolveWorkspaceFolder(path) is { } inside)
            return inside;
        if (!Path.IsPathRooted(path) || !Directory.Exists(path) || ClaudeWorkScopeResolver.FindWorkingRoot(path) is not { IsWorktree: true } found)
            return null;
        try {
            // .git ファイルの「gitdir: <本体>/.git/worktrees/<名前>」から本体のリポジトリを引き、それがワークスペースにあるか。
            var line = File.ReadLines(Path.Combine(found.Root, ".git")).FirstOrDefault() ?? "";
            if (!line.StartsWith("gitdir:", StringComparison.OrdinalIgnoreCase))
                return null;
            var gitDir = Path.GetFullPath(Path.Combine(found.Root, line["gitdir:".Length..].Trim()));
            var commonGit = Directory.GetParent(gitDir)?.Parent;   // <本体>/.git
            var mainRoot = commonGit?.Name.Equals(".git", StringComparison.OrdinalIgnoreCase) == true ? commonGit.Parent?.FullName : null;
            return mainRoot is not null && _workspace.Contains(mainRoot) ? Path.GetFullPath(path) : null;
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) {
            return null;
        }
    }

    /// <summary>札の「差分を見る」：範囲を Diff へ（人が押したので、Diff を前に出してよい）。</summary>
    private void ShowClaudeWorkScope(ClaudeWorkScope scope)
        => ShowDiff(ClaudeWorkTarget(scope));

    private static DiffOpenTarget.CommitScope ClaudeWorkTarget(ClaudeWorkScope scope)
        => new(scope.RepositoryRoot, scope.StartCommit, null,
            scope.IsWorktree ? $"{scope.Label} の Claude の変更" : "Claude の変更",
            scope.CommitCount > 0
                ? $"この会話で Claude が作ったコミット（{DiffOpenTarget.Short(scope.StartCommit)} のあと）と作業中の変更"
                : "作業中の変更（この会話で Claude はまだコミットしていません）");
}
