using System.IO;
using System.Text.Json.Nodes;
using sk0ya.Loomo.Services.ClaudeCode;

namespace sk0ya.Loomo.App.Services;

/// <summary>
/// Claude がしたことを Diff で見る入口（§15.4・§15.4.1）。
/// <list type="bullet">
/// <item>ターミナルの札：Claude がファイルを書いた時点（PostToolUse フック）と、ターンを終えたとき（Stop フック）に、そのタブの右上に札を出す・数を更新する。触った場所
///   （作業フォルダーとは別のリポジトリ・ワークツリー・git の外を含む）ごとに差分を見られる。Diff は 1 つの場所ずつ。</item>
/// <item>パレット「Claude の変更を Diff で見る…」：札を閉じたあとでも・キーボードだけでも、前のタブの会話の場所を選べる。</item>
/// <item>MCP の <c>show_diff</c>：範囲を指定して置く。会話で触った場所なら、ワークスペースの外のリポジトリも開ける。</item>
/// <item>範囲は記録から決める（<see cref="ClaudeWorkScopeResolver"/>）——会話を再開しても同じ起点になる。</item>
/// </list>
/// 部屋には窓口（ターミナルのタブ・Diff・パレット・ペイン）からだけ触れる。
/// </summary>
internal sealed class ClaudeChangesFeature(
    ShellViewModel vm, GitService git, IWorkspaceService workspace, PaneActivityTracker paneActivity,
    IRoomTerminals terminals, IRoomDiff diff, IRoomPalette palette, IRoomPanes panes)
{
    /// <summary>そのタブを閉じた（札の会話の記録を忘れる）。</summary>
    public void Forget(Guid tabId) {
        _transcripts.Remove(tabId);
        _generations.Remove(tabId);
        _turnWrites.Remove(tabId);
    }

    /// <summary>会話で触った場所を読む（記録と git）。重いので裏から呼ぶ。<paramref name="fallbackCwd"/> は記録に cwd が無いとき。</summary>
    private async Task<(ClaudeWorkPlaces Places, Dictionary<string, int> FileCounts, ClaudeSessionWork Work)> ReadClaudeWorkAsync(
        string transcript, string? fallbackCwd) {
        var work = ClaudeSessionWorkReader.Read(transcript);
        return await ReadClaudeWorkAsync(work, fallbackCwd);
    }

    private async Task<(ClaudeWorkPlaces Places, Dictionary<string, int> FileCounts, ClaudeSessionWork Work)> ReadClaudeWorkAsync(
        ClaudeSessionWork work, string? fallbackCwd) {
        if (work.Cwd is null && fallbackCwd is { Length: > 0 })
            work = work with { Cwd = fallbackCwd };
        var places = await ClaudeWorkScopeResolver.ResolveAllAsync(git, work);
        var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var scope in places.Repositories.Where(s => !s.Missing)) {
            var repository = git.For(scope.RepositoryRoot);
            repository.InvalidateReadCache();   // 基準ごとの答えを覚えているので、ターンをまたいだ古い数を使わない
            counts[scope.RepositoryRoot] = (await repository.GetCompareChangesAsync(scope.StartCommit)).Files.Count;
        }
        return (places, counts, work);
    }

    /// <summary>タブごとの札の読み出しの世代。新しい読み出し・次の頼みごとで進み、古い読み出しの答えは札にしない
    /// （ターンの途中の読み出しが Stop の札や次の頼みごとのあとを上書きしないように）。</summary>
    private readonly Dictionary<Guid, int> _generations = new();
    /// <summary>このターンで PostToolUse が知らせた書き込み（絶対パス）。フックの時点では記録にまだ道具の結果が
    /// 書かれていないことがあるので、記録から読んだものに足す。</summary>
    private readonly Dictionary<Guid, List<string>> _turnWrites = new();

    private int NextGeneration(Guid tabId) => _generations[tabId] = _generations.GetValueOrDefault(tabId) + 1;
    private bool IsCurrent(Guid tabId, int generation) => _generations.GetValueOrDefault(tabId) == generation;

    /// <summary>ターンの途中で続けて書いたぶんをまとめて 1 回読む待ち時間。</summary>
    internal static readonly TimeSpan WhileWorkingDelay = TimeSpan.FromMilliseconds(700);

    /// <summary>次の頼みごと：前のターンの読み出し・書き込みの覚えを捨てる（札は ViewModel 側で消える）。</summary>
    public void OnPromptSubmitted(Guid tabId) {
        NextGeneration(tabId);
        _turnWrites.Remove(tabId);
    }

    /// <summary>PostToolUse（書く道具）から：ターンの終わりを待たず、書いた時点で札を出す・数を更新する（§15.4）。
    /// 続けて書いたら最後の 1 回だけ読む。</summary>
    public async void OnFileWritten(Guid tabId, JsonObject hookEvent) {
        if ((string?)hookEvent["transcript_path"] is not { Length: > 0 } transcript)
            return;
        var hookCwd = (string?)hookEvent["cwd"];
        if (WrittenPath(hookEvent, hookCwd) is { } path) {
            if (!_turnWrites.TryGetValue(tabId, out var writes))
                _turnWrites[tabId] = writes = [];
            if (!writes.Contains(path, StringComparer.OrdinalIgnoreCase))
                writes.Add(path);
        }
        var generation = NextGeneration(tabId);
        await Task.Delay(WhileWorkingDelay);
        if (!IsCurrent(tabId, generation))
            return;
        await PostAsync(tabId, generation, transcript, hookCwd);
    }

    /// <summary>フックの <c>tool_input</c> から書いたファイル（Edit・Write・MultiEdit は file_path、NotebookEdit は notebook_path）。</summary>
    internal static string? WrittenPath(JsonObject hookEvent, string? cwd) {
        if (hookEvent["tool_input"] is not JsonObject input)
            return null;
        var file = (string?)input["file_path"] ?? (string?)input["notebook_path"];
        if (file is not { Length: > 0 })
            return null;
        try {
            return Path.IsPathRooted(file) ? Path.GetFullPath(file)
                : cwd is { Length: > 0 } ? Path.GetFullPath(Path.Combine(cwd, file)) : null;
        } catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) {
            return null;
        }
    }

    /// <summary>Stop フックから：記録を読み、ターンで何か変えていれば札を出す。</summary>
    public Task PostNoticeAsync(Guid tabId, JsonObject hookEvent) {
        if ((string?)hookEvent["transcript_path"] is not { Length: > 0 } transcript)
            return Task.CompletedTask;
        return PostAsync(tabId, NextGeneration(tabId), transcript, (string?)hookEvent["cwd"]);
    }

    private async Task PostAsync(Guid tabId, int generation, string transcript, string? hookCwd) {
        var writes = _turnWrites.TryGetValue(tabId, out var known) ? known.ToList() : [];
        try {
            var read = await Task.Run(async () => {
                var work = ClaudeSessionWorkReader.Read(transcript);
                var missing = writes.Where(path => !work.WrittenFiles.Contains(path, StringComparer.OrdinalIgnoreCase)).ToList();
                if (missing.Count > 0)
                    work = work with { LastTurnChanged = true, WrittenFiles = [.. work.WrittenFiles, .. missing] };
                if (!work.LastTurnChanged)
                    return null;
                var (places, counts, _) = await ReadClaudeWorkAsync(work, hookCwd);
                return new { Places = places, Counts = counts };
            });
            if (read is null || !IsCurrent(tabId, generation) || terminals.Tabs.All(tab => tab.Id != tabId))
                return;
            _transcripts[tabId] = transcript;
            vm.ClaudeChanges.Post(tabId, read.Places, read.Counts);
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException) {
            System.Diagnostics.Trace.WriteLine($"Claude の変更の札を作れませんでした: {ex.Message}");
        }
    }

    /// <summary>札を出したタブ → その会話の記録（git の外の書き込みを前と後で見せるときに読む）。</summary>
    private readonly Dictionary<Guid, string> _transcripts = new();

    /// <summary>札の「差分を見る」（人が押したので、Diff を前に出してよい）。</summary>
    public void ShowPlace(ClaudeChangesPlace place, IReadOnlyList<ClaudeChangesPlace> all) {
        if (place.Scope is { Missing: false } scope) {
            diff.Show(ClaudeWorkTarget(scope, all.Select(p => p.Scope).OfType<ClaudeWorkScope>()));
            return;
        }
        if (place.OutsideGitFiles.Count > 0 && terminals.ActiveTab is { } tab && _transcripts.TryGetValue(tab.Id, out var transcript))
            _ = ShowOutsideGitWritesAsync(transcript, place.OutsideGitFiles, takeFocus: true);
    }

    /// <summary>git の外に書いたファイルを、会話の前と後で見せる（頼みごとの差分と同じ組み方・§43.6 A3）。
    /// 前はファイルごとに<b>そのファイルを最初に触った頼みごと</b>の前（ファイル履歴はその頼みごとに結ばれている）、
    /// 後は会話の書き込みを全部当て直したもの。</summary>
    private async Task<int> ShowOutsideGitWritesAsync(string transcript, IReadOnlyList<string> files, bool takeFocus) {
        var wanted = files.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var comparisons = await Task.Run(() => {
            var sessionId = Path.GetFileNameWithoutExtension(transcript);
            var writes = ClaudeProvenanceIndex.ReadSessionWrites(sessionId, transcript)
                .Where(write => wanted.Contains(Path.GetFullPath(write.FilePath))).ToList();
            if (writes.Count == 0)
                return [];
            // 最初に触った頼みごとごとにまとめて組む（ファイル履歴を読むのは頼みごとごとに 1 回）。
            var diffs = writes.GroupBy(write => write.FilePath, StringComparer.OrdinalIgnoreCase)
                .GroupBy(file => file.First().PromptLine)
                .SelectMany(request => ClaudeRequestDiffBuilder.Build(request.SelectMany(file => file).ToList()))
                .ToList();
            return ClaudeRequestComparisons.Build(diffs, writes[0], path => path, $"session:{sessionId}:outside-git");
        });
        if (comparisons.Count == 0) {
            ToastService.Info("git の外に書いたファイルの前と後を、記録から組めませんでした");
            return 0;
        }
        diff.Show(new DiffOpenTarget.Request(comparisons, "git 管理外の書き込み"), takeFocus);
        return comparisons.Count;
    }

    /// <summary>パレット「Claude の変更を Diff で見る…」：前に出ているタブの会話で触った場所を並べる。</summary>
    public async void OpenPalette() {
        if (terminals.ActiveTab is not { } tab || paneActivity.AgentSessionOf(tab.Id)?.TranscriptPath is not { Length: > 0 } transcript) {
            palette.ShowList([
                new PaletteCommand("Claude の変更", "前に出ているターミナルのタブに Claude Code の会話がありません", () => { }),
            ]);
            return;
        }
        ClaudeWorkPlaces places;
        Dictionary<string, int> counts;
        try {
            (places, counts, _) = await Task.Run(() => ReadClaudeWorkAsync(transcript, null));
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException) {
            palette.ShowList([
                new PaletteCommand("Claude の変更", "会話の記録か git を読めませんでした", () => { }) { Detail = ex.Message },
            ]);
            return;
        }
        _transcripts[tab.Id] = transcript;
        var rows = ClaudeChangesNoticeViewModel.BuildPlaces(places, counts);
        var items = rows.Select(row => new PaletteCommand("Claude の変更", row.Name,
                row.CanShow ? () => ShowPlace(row, rows) : () => { }) {
                Badge = row.Detail,
                Detail = row.ToolTip,
            }).ToList();
        if (items.Count == 0)
            items.Add(new PaletteCommand("Claude の変更", "この会話で Claude が変えたものはありません", () => { }));
        palette.ShowList(items);
    }

    /// <summary>
    /// MCP の <c>show_diff</c>（§15.4・§15.4.1）。場所は渡されたフォルダー：ワークスペースの中、ワークスペースのリポジトリのワークツリー、
    /// または<b>この会話で Claude が書いた・コミットしたリポジトリ</b>（ワークスペースの外でも）。省いたら、会話で触った場所が 1 つなら
    /// そこ、複数なら作業フォルダーのもので、ほかの場所を返事に並べる。範囲の指定が無ければ札と同じ「この会話でしたこと」。
    /// フォーカスは奪わない。
    /// </summary>
    public async Task<LoomoRoomResult> ShowDiffFromClaudeAsync(LoomoCaller? caller, LoomoDiffRequest request) {
        var transcript = caller?.Tab is { } tab ? paneActivity.AgentSessionOf(tab)?.TranscriptPath : null;
        var resolved = await Task.Run<(DiffOpenTarget? Target, string Message, IReadOnlyList<string>? Outside)>(async () => {
            var (places, counts, work) = transcript is { Length: > 0 }
                ? await ReadClaudeWorkAsync(transcript, null)
                : (ClaudeWorkPlaces.None, new Dictionary<string, int>(), ClaudeSessionWork.Empty);
            var touched = places.Repositories.Where(s => !s.Missing).ToList();

            (string Root, bool IsWorktree)? found;
            var others = "";
            if (request.Folder is { } asked) {
                // 会話の作業フォルダー（cwd）のリポジトリも開いてよい——書いていなくても、Claude が居る場所なので。
                var allowed = work.Cwd is { } cwdHere && ClaudeWorkScopeResolver.FindWorkingRoot(cwdHere) is { } cwdRoot
                    ? [.. touched, new ClaudeWorkScope(cwdRoot.Root, "", "", cwdRoot.IsWorktree, 0)]
                    : touched;
                found = ResolveDiffFolder(asked, allowed);
                if (found is null)
                    return (null, "That folder is not in the user's workspace, not a worktree of one of its repositories, "
                        + "and not your working folder or a repository you changed in this conversation.", null);
            } else if (touched.Count == 1) {
                found = (touched[0].RepositoryRoot, touched[0].IsWorktree);
            } else {
                var home = (work.Cwd ?? workspace.PrimaryFolder) is { } cwd ? ClaudeWorkScopeResolver.FindWorkingRoot(cwd) : null;
                var first = touched.FirstOrDefault(s => home is { } h && string.Equals(s.RepositoryRoot, h.Root, StringComparison.OrdinalIgnoreCase))
                            ?? touched.FirstOrDefault();
                found = first is not null ? (first.RepositoryRoot, first.IsWorktree) : home;
                var rest = touched.Where(s => first is null || !string.Equals(s.RepositoryRoot, first.RepositoryRoot, StringComparison.OrdinalIgnoreCase))
                    .Select(s => s.RepositoryRoot).ToList();
                if (rest.Count > 0)
                    others = $" You also changed: {string.Join(", ", rest)} — call show_diff with folder to show each.";
            }
            if (places.OutsideGitFiles.Count > 0 && request.Folder is null && request.Commit is null && request.From is null)
                others += $" {places.OutsideGitFiles.Count} file(s) you wrote are outside any git repository; the user can open them from the terminal notice.";
            if (found is not { } where)
                return (null, "That folder is not inside a git repository.", null);

            var repository = git.For(where.Root);
            var sessionScope = touched.FirstOrDefault(s => string.Equals(s.RepositoryRoot, where.Root, StringComparison.OrdinalIgnoreCase));
            // 会話で触っていない場所（作業フォルダーなど）でも「この場所の作業中の変更」を持つ：範囲の指定なしで見せる・切り替えの列に入れる。
            var scope = sessionScope ?? await ClaudeWorkScopeResolver.ResolveAsync(git, ClaudeSessionWork.Empty with { Cwd = where.Root });
            var marks = sessionScope?.SessionCommits ?? [];
            var place = where.IsWorktree ? Path.GetFileName(where.Root.TrimEnd('\\', '/')) : await repository.GetHeadBranchAsync() ?? "HEAD";
            var choices = scope is { Missing: false } ? PlacesWith(scope, touched) : touched;
            DiffOpenTarget.CommitScope Decorate(DiffOpenTarget.CommitScope target) => target with {
                SessionCommits = marks,
                Places = choices.Count > 1 ? PlaceTargets(choices) : [],
                PlaceName = scope is { Missing: false } ? ClaudeChangesNoticeViewModel.PlaceName(scope) : "",
            };

            if (request.Commit is { } commitRef) {
                if (await repository.ResolveCommitAsync(commitRef) is not { } commit)
                    return (null, $"No commit \"{commitRef}\" in {where.Root}.", null);
                if (await repository.ResolveCommitAsync(commit + "^") is not { } parent)
                    return (null, $"{commitRef} is the root commit; open it from the Git pane instead.", null);
                return (Decorate(new DiffOpenTarget.CommitScope(where.Root, parent, commit, $"{DiffOpenTarget.Short(commit)}（{place}）")),
                    $"Shown in the diff pane: commit {DiffOpenTarget.Short(commit)} in {where.Root}.", null);
            }
            if (request.From is { } fromRef) {
                var start = fromRef;
                if (request.MergeBase) {
                    if (await repository.GetMergeBaseAsync(fromRef, request.To ?? "HEAD") is not { } mergeBase)
                        return (null, $"\"{fromRef}\" and \"{request.To ?? "HEAD"}\" have no merge base.", null);
                    start = mergeBase;
                }
                if (await repository.ResolveCommitAsync(start) is null)
                    return (null, $"No commit \"{fromRef}\" in {where.Root}.", null);
                if (request.To is { } toRef && await repository.ResolveCommitAsync(toRef) is null)
                    return (null, $"No commit \"{toRef}\" in {where.Root}.", null);
                var end = request.To ?? "作業中";
                return (Decorate(new DiffOpenTarget.CommitScope(where.Root, start, request.To, $"{Shorten(fromRef)} → {Shorten(end)}（{place}）")),
                    $"Shown in the diff pane: {fromRef}{(request.MergeBase ? " (merge base)" : "")} → {request.To ?? "uncommitted state"} in {where.Root}.", null);
            }
            // 範囲の指定なし：この会話で Claude がしたこと（札と同じ）。会話で触っていない場所なら作業中の変更だけ。
            if (scope is null || scope.Missing)
                return (null, "Could not find the repository's HEAD (empty repository?).", null);
            var files = counts.TryGetValue(scope.RepositoryRoot, out var n) ? $"{n} file(s), " : "";
            return (ClaudeWorkTarget(scope, touched),
                (scope.SessionCommits.Count > 0
                    ? $"Shown in the diff pane: {files}your {scope.SessionCommits.Count} commit(s) in this conversation plus uncommitted changes, in {scope.RepositoryRoot}."
                    : $"Shown in the diff pane: {files}uncommitted changes in {scope.RepositoryRoot} (no commits from this conversation there).") + others, null);
        });
        if (resolved.Target is not { } target)
            return new LoomoRoomResult(false, resolved.Message);
        await panes.KeepFocusAsync(() => {
            diff.Show(target, takeFocus: false);
            return Task.FromResult(true);
        });
        return new LoomoRoomResult(true, resolved.Message + " The user can narrow it to single commits from the commit list.");
    }

    private static string Shorten(string reference) => reference.Length >= 40 && reference.All(Uri.IsHexDigit) ? reference[..7] : reference;

    /// <summary><c>show_diff</c> の場所：ワークスペースの中のフォルダー、ワークスペースにあるリポジトリのワークツリー
    /// （ワークツリーはリポジトリの外に置かれることが多い）、またはこの会話で触ったリポジトリ（§15.4.1）。どれでもなければ null。</summary>
    private (string Root, bool IsWorktree)? ResolveDiffFolder(string path, IReadOnlyList<ClaudeWorkScope> touched) {
        string? folder = WorkspaceLookup.Folder(workspace, path);
        if (folder is null && Path.IsPathRooted(path) && Directory.Exists(path)) {
            var full = Path.GetFullPath(path);
            if (ClaudeWorkScopeResolver.FindWorkingRoot(full) is { } outside
                && (touched.Any(s => string.Equals(s.RepositoryRoot, outside.Root, StringComparison.OrdinalIgnoreCase))
                    || (outside.IsWorktree && IsWorktreeOfWorkspace(outside.Root))))
                folder = full;
        }
        return folder is null ? null : ClaudeWorkScopeResolver.FindWorkingRoot(folder);
    }

    /// <summary>.git ファイルの「gitdir: &lt;本体&gt;/.git/worktrees/&lt;名前&gt;」から本体のリポジトリを引き、それがワークスペースにあるか。</summary>
    private bool IsWorktreeOfWorkspace(string worktreeRoot) {
        try {
            var line = File.ReadLines(Path.Combine(worktreeRoot, ".git")).FirstOrDefault() ?? "";
            if (!line.StartsWith("gitdir:", StringComparison.OrdinalIgnoreCase))
                return false;
            var gitDir = Path.GetFullPath(Path.Combine(worktreeRoot, line["gitdir:".Length..].Trim()));
            var commonGit = Directory.GetParent(gitDir)?.Parent;   // <本体>/.git
            var mainRoot = commonGit?.Name.Equals(".git", StringComparison.OrdinalIgnoreCase) == true ? commonGit.Parent?.FullName : null;
            return mainRoot is not null && workspace.Contains(mainRoot);
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) {
            return false;
        }
    }

    /// <summary>会話で触った場所それぞれの「この会話でしたこと」（Diff のコミット一覧の見出しで切り替える・§15.4.1）。
    /// 切り替えた先でもどの場所かが札・タブ名で分かるよう、名前を付けて名乗る。</summary>
    private static IReadOnlyList<DiffOpenTarget.CommitScope> PlaceTargets(IEnumerable<ClaudeWorkScope> scopes)
        => scopes.Where(s => !s.Missing).Select(s => BaseTarget(s, named: true)).ToList();

    private static DiffOpenTarget.CommitScope ClaudeWorkTarget(ClaudeWorkScope scope, IEnumerable<ClaudeWorkScope> places) {
        var all = PlacesWith(scope, places);
        return BaseTarget(scope, named: all.Count > 1 || scope.IsWorktree) with {
            Places = all.Count > 1 ? PlaceTargets(all) : [],
        };
    }

    /// <summary>切り替えの列：見せられる場所に、いま見ている場所を必ず入れる（会話で書いていない作業フォルダーを開いたときなど）。
    /// 入っていないと列のどれも「いま」にならず、ほかへ移ったら戻れない。</summary>
    private static List<ClaudeWorkScope> PlacesWith(ClaudeWorkScope current, IEnumerable<ClaudeWorkScope> places) {
        var all = places.Where(s => !s.Missing).ToList();
        if (all.Count > 0 && !all.Any(s => string.Equals(s.RepositoryRoot, current.RepositoryRoot, StringComparison.OrdinalIgnoreCase)))
            all.Insert(0, current);
        return all;
    }

    private static DiffOpenTarget.CommitScope BaseTarget(ClaudeWorkScope scope, bool named)
        => new(scope.RepositoryRoot, scope.StartCommit, null,
            named ? $"{scope.Label} の Claude の変更" : "Claude の変更",
            scope.SessionCommits.Count > 0
                ? $"この会話で Claude が作ったコミット（{DiffOpenTarget.Short(scope.StartCommit)} のあと）と作業中の変更"
                : "作業中の変更（この会話で Claude はまだコミットしていません）") {
            SessionCommits = scope.SessionCommits,
            PlaceName = ClaudeChangesNoticeViewModel.PlaceName(scope),
        };
}
