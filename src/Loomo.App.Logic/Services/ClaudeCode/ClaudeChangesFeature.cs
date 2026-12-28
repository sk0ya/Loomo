using System.IO;
using System.Text.Json.Nodes;
using sk0ya.Loomo.Core.Diff;
using sk0ya.Loomo.Services.ClaudeCode;

namespace sk0ya.Loomo.App.Services;

/// <summary>
/// Claude がしたことを Diff で見る入口（§15.4・§15.4.1）。
/// <list type="bullet">
/// <item>ターミナルの札：Claude がファイルを書いた・コミットした時点（ターンのあいだ会話の記録を見張る）と、ターンを終えたとき（Stop フック）に、そのタブの右上に札を出す・数を更新する。触った場所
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
    /// <summary>そのタブを閉じた（札の会話の記録を忘れる・記録の見張りをやめる）。</summary>
    public void Forget(Guid tabId) {
        _transcripts.Remove(tabId);
        _generations.Remove(tabId);
        StopWatching(tabId);
    }

    /// <summary>会話で触った場所を読む（記録と git）。重いので裏から呼ぶ。<paramref name="fallbackCwd"/> は記録に cwd が無いとき。</summary>
    private async Task<(ClaudeWorkPlaces Places, Dictionary<string, ClaudeFileCounts> FileCounts, ClaudeSessionWork Work)> ReadClaudeWorkAsync(
        string transcript, string? fallbackCwd) {
        var work = ClaudeSessionWorkReader.Read(transcript);
        return await ReadClaudeWorkAsync(work, fallbackCwd);
    }

    private async Task<(ClaudeWorkPlaces Places, Dictionary<string, ClaudeFileCounts> FileCounts, ClaudeSessionWork Work)> ReadClaudeWorkAsync(
        ClaudeSessionWork work, string? fallbackCwd) {
        if (work.Cwd is null && fallbackCwd is { Length: > 0 })
            work = work with { Cwd = fallbackCwd };
        var places = await ClaudeWorkScopeResolver.ResolveAllAsync(git, work);
        var counts = new Dictionary<string, ClaudeFileCounts>(StringComparer.OrdinalIgnoreCase);
        foreach (var scope in places.Repositories.Where(s => !s.Missing)) {
            // 範囲の変わったファイル（未追跡を含む）は場所を決めるときに読んである。
            var files = scope.ChangedFiles;
            // この会話のファイルと、同じリポジトリのほかの変更（ほかのタブの Claude・人の手）を分けて数える。
            counts[scope.RepositoryRoot] = new ClaudeFileCounts(scope.CountSessionFiles(files.Select(f => (f.Path, f.OrigPath))), files.Count);
        }
        return (places, counts, work);
    }

    /// <summary>タブごとの札の読み出しの世代。新しい読み出し・次の頼みごとで進み、古い読み出しの答えは札にしない
    /// （ターンの途中の読み出しが Stop の札や次の頼みごとのあとを上書きしないように）。</summary>
    private readonly Dictionary<Guid, int> _generations = new();
    /// <summary>ターンのあいだ見張っている会話の記録（タブ → 見張り）。</summary>
    private readonly Dictionary<Guid, ClaudeTranscriptTail> _tails = new();

    private int NextGeneration(Guid tabId) => _generations[tabId] = _generations.GetValueOrDefault(tabId) + 1;
    private bool IsCurrent(Guid tabId, int generation) => _generations.GetValueOrDefault(tabId) == generation;

    /// <summary>ターンの途中で続けて変えたぶんをまとめて 1 回読む待ち時間。</summary>
    internal static readonly TimeSpan WhileWorkingDelay = TimeSpan.FromMilliseconds(700);

    /// <summary>次の頼みごと（UserPromptSubmit・UI スレッド）：前のターンの読み出しを捨て、このターンのあいだ会話の記録を見張る。
    /// Claude がファイルを書く・コミットするたびに、ターンの終わりを待たずに札を出す・数を更新する（§15.4）。
    /// フックを足さずに済むよう、知らせは記録から取る（書く道具ごとのフックは要らない）。</summary>
    public void OnPromptSubmitted(Guid tabId, JsonObject hookEvent) {
        NextGeneration(tabId);
        StopWatching(tabId);
        if ((string?)hookEvent["transcript_path"] is not { Length: > 0 } transcript
            || SynchronizationContext.Current is not { } ui)
            return;
        StartWatching(tabId, transcript, (string?)hookEvent["cwd"], ui);
    }

    private void StartWatching(Guid tabId, string transcript, string? hookCwd, SynchronizationContext ui) {
        var tail = new ClaudeTranscriptTail(transcript);
        tail.Changed += () => ui.Post(_ => OnTranscriptChanged(tabId, tail, hookCwd), null);
        _tails[tabId] = tail;
    }

    /// <summary>
    /// 繋ぎ直したタブで動いている Claude Code を見つけた（UI スレッド）：札は Loomo のメモリにしか無いので、Loomo を入れ替える
    /// （乗り換え・§34.6）と消える。会話の記録から最後のターンの札を出し直し、ターンの途中なら記録の見張りも続ける——
    /// そのターンの UserPromptSubmit は前の Loomo が受け取っていて、こちらには来ない。
    /// </summary>
    public void OnRestored(Guid tabId, string transcript, bool working) {
        var generation = NextGeneration(tabId);
        StopWatching(tabId);
        if (working && SynchronizationContext.Current is { } ui)
            StartWatching(tabId, transcript, null, ui);
        _ = PostAsync(tabId, generation, transcript, null);
    }

    /// <summary>見張っている記録に、Claude がファイルを変えた行が来た（UI スレッド）。続けて変えたら最後の 1 回だけ読む。</summary>
    private async void OnTranscriptChanged(Guid tabId, ClaudeTranscriptTail tail, string? hookCwd) {
        if (!_tails.TryGetValue(tabId, out var current) || current != tail)
            return;   // ターンが終わった・次の頼みごとに替わった
        var generation = NextGeneration(tabId);
        await Task.Delay(WhileWorkingDelay);
        if (!IsCurrent(tabId, generation))
            return;
        await PostAsync(tabId, generation, tail.Path, hookCwd);
    }

    private void StopWatching(Guid tabId) {
        if (_tails.Remove(tabId, out var tail))
            tail.Dispose();
    }

    /// <summary>Stop フックから：見張りをやめ、記録を読み、この会話で変えたものが残っていれば札を出す（最終の数）。
    /// 最後のターンが質問だけでも、会話の変更があれば出す——札は会話全体の変更の入口（2026-12-05 の指示）。</summary>
    public Task PostNoticeAsync(Guid tabId, JsonObject hookEvent) {
        StopWatching(tabId);
        if ((string?)hookEvent["transcript_path"] is not { Length: > 0 } transcript)
            return Task.CompletedTask;
        return PostAsync(tabId, NextGeneration(tabId), transcript, (string?)hookEvent["cwd"]);
    }

    private async Task PostAsync(Guid tabId, int generation, string transcript, string? hookCwd) {
        try {
            var read = await Task.Run(async () => {
                // 会話全体で触った場所を読む。何も残っていなければ（書いて戻した・触っていない）札は出ない（Post が消す）。
                var (places, counts, _) = await ReadClaudeWorkAsync(ClaudeSessionWorkReader.Read(transcript), hookCwd);
                return new { Places = places, Counts = counts };
            });
            if (read is null || !IsCurrent(tabId, generation) || terminals.AllTabs.All(tab => tab.Id != tabId))
                return;
            _transcripts[tabId] = transcript;
            vm.ClaudeChanges.Post(tabId, read.Places, read.Counts);
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException) {
            System.Diagnostics.Trace.WriteLine($"Claude の変更の札を作れませんでした: {ex.Message}");
        }
    }

    /// <summary>札を出したタブ → その会話の記録（git の外の書き込みを前と後で見せるときに読む）。</summary>
    private readonly Dictionary<Guid, string> _transcripts = new();

    /// <summary>札の「差分」（人が押したので、Diff を前に出してよい）。</summary>
    public void ShowPlace(ClaudeChangesPlace place, IReadOnlyList<ClaudeChangesPlace> all) {
        // 札もパレットも前に出ているタブの会話のもの：そのタブが「Claude Code に頼む」の宛先になる。
        var claudeTab = terminals.ActiveTab?.Id;
        if (place.Scope is { Missing: false } scope) {
            // 札・パレットから：最初はこの会話のファイルだけ（「すべて」でほかの変更も・§15.4）。
            diff.Show(ClaudeWorkTarget(scope, all.Select(p => p.Scope).OfType<ClaudeWorkScope>(), sessionFilter: true) with { ClaudeTabId = claudeTab });
            return;
        }
        if (place.OutsideGitFiles.Count > 0 && terminals.ActiveTab is { } tab && _transcripts.TryGetValue(tab.Id, out var transcript))
            _ = ShowOutsideGitWritesAsync(transcript, place.OutsideGitFiles, takeFocus: true, tab.Id);
    }

    /// <summary>札の「Git」（人が押したので、Git ペインを前に出して焦点も移す）：その場所のリポジトリへ Git ペインを切り替え、
    /// この会話で Claude が作ったコミットを履歴で選ぶ。コミットがまだ無ければ切り替えるだけ（作業中の変更の一覧に出る）。</summary>
    public async void ShowPlaceInGit(ClaudeChangesPlace place) {
        if (place.Scope is not { Missing: false } scope) return;
        panes.EnsureVisible(PaneKind.Git);
        int? selected;
        try {
            selected = await vm.GitSession.SelectCommitsInRepositoryAsync(scope.RepositoryRoot, scope.SessionCommits);
        } catch (Exception ex) when (ex is InvalidOperationException or IOException) {
            ToastService.Info($"Git ペインに出せませんでした：{ex.Message}");
            return;
        }
        panes.Focus(PaneKind.Git);
        if (selected is null)
            ToastService.Info($"{ClaudeChangesNoticeViewModel.PlaceName(scope)} は Git ペインで開けません（ワークスペースのリポジトリではありません）。「差分」で見られます");
        else if (scope.SessionCommits.Count > 0 && selected == 0)
            ToastService.Info("この会話のコミットが履歴に見つかりませんでした（リベース・リセットで消えた可能性があります）");
        else if (selected < scope.SessionCommits.Count)
            ToastService.Info($"この会話のコミット {scope.SessionCommits.Count} 件のうち {selected} 件を選びました（残りは履歴に見つかりませんでした）");
    }

    /// <summary>git の外に書いたファイルを、会話の前と後で見せる（頼みごとの差分と同じ組み方・§43.6 A3）。
    /// 前はファイルごとに<b>そのファイルを最初に触った頼みごと</b>の前（ファイル履歴はその頼みごとに結ばれている）、
    /// 後は会話の書き込みを全部当て直したもの。</summary>
    private async Task<int> ShowOutsideGitWritesAsync(string transcript, IReadOnlyList<string> files, bool takeFocus, Guid claudeTab) {
        var wanted = files.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var comparisons = await Task.Run(() => {
            var sessionId = Path.GetFileNameWithoutExtension(transcript);
            var writes = ClaudeProvenanceIndex.ReadSessionWrites(sessionId, transcript)
                .Where(write => wanted.Contains(Path.GetFullPath(write.FilePath))).ToList();
            var built = new List<DiffComparison>();
            if (writes.Count > 0) {
                // 最初に触った頼みごとごとにまとめて組む（ファイル履歴を読むのは頼みごとごとに 1 回）。
                var diffs = writes.GroupBy(write => write.FilePath, StringComparer.OrdinalIgnoreCase)
                    .GroupBy(file => file.First().PromptLine)
                    .SelectMany(request => ClaudeRequestDiffBuilder.Build(request.SelectMany(file => file).ToList()))
                    .ToList();
                built.AddRange(ClaudeRequestComparisons.Build(diffs, writes[0], path => path, $"session:{sessionId}:outside-git"));
            }
            // コマンド（sed -i・cat > 等）で書いたファイルは前の版が記録に無い：いまの中身だけを出す。
            var covered = writes.Select(write => Path.GetFullPath(write.FilePath)).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var file in files.Where(file => !covered.Contains(file)).Order(StringComparer.OrdinalIgnoreCase)) {
                if (ReadTextOrNull(file) is not { } text)
                    continue;
                built.Add(new DiffComparison("コマンドで書く前（記録に無い）", "", "いま", text, file) {
                    Label = file + "  ※コマンドで書いた",
                });
            }
            return built;
        });
        if (comparisons.Count == 0) {
            ToastService.Info("git の外に書いたファイルを読めませんでした（消えたか、テキストではありません）");
            return 0;
        }
        diff.Show(new DiffOpenTarget.Request(comparisons, "git 管理外の書き込み") { ClaudeTabId = claudeTab }, takeFocus);
        return comparisons.Count;
    }

    /// <summary>テキストとして読めるファイルの中身。読めない・大きすぎる（2MB 超）・バイナリ（NUL を含む）なら null。</summary>
    private static string? ReadTextOrNull(string path) {
        try {
            var info = new FileInfo(path);
            if (!info.Exists || info.Length > 2 * 1024 * 1024)
                return null;
            var text = File.ReadAllText(path);
            return text.Contains(' ') ? null : text;
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            return null;
        }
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
        Dictionary<string, ClaudeFileCounts> counts;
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
                : (ClaudeWorkPlaces.None, new Dictionary<string, ClaudeFileCounts>(), ClaudeSessionWork.Empty);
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
                Places = choices.Count > 1 ? PlaceTargets(choices, sessionFilter: false) : [],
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
            var files = counts.TryGetValue(scope.RepositoryRoot, out var n) ? $"{n.Total} file(s), " : "";
            // show_diff は Claude が範囲を決めて見せる口なので、会話のファイルに絞らず全体を出す。
            return (ClaudeWorkTarget(scope, touched, sessionFilter: false),
                (scope.SessionCommits.Count > 0
                    ? $"Shown in the diff pane: {files}your {scope.SessionCommits.Count} commit(s) in this conversation plus uncommitted changes, in {scope.RepositoryRoot}."
                    : $"Shown in the diff pane: {files}uncommitted changes in {scope.RepositoryRoot} (no commits from this conversation there).") + others, null);
        });
        if (resolved.Target is not { } resolvedTarget)
            return new LoomoRoomResult(false, resolved.Message);
        // 呼んだ Claude のタブを宛先に持たせる（人がこの差分から「Claude Code に頼む」と、この会話へ届く）。
        var target = resolvedTarget with { ClaudeTabId = caller?.Tab };
        var gaps = new TaskCompletionSource<DiffChapterGaps>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (request.Chapters.Count > 0 && target is DiffOpenTarget.CommitScope ordered)
            target = ordered with { Chapters = request.Chapters, ChaptersApplied = found => gaps.TrySetResult(found) };
        await panes.KeepFocusAsync(() => {
            diff.Show(target, takeFocus: false);
            return Task.FromResult(true);
        });
        var chapterNote = "";
        if (request.Chapters.Count > 0) {
            // 章の漏れは Claude に返して入れ直させる。ペインが隠れていて組めないこともあるので、待ち切らない。
            await Task.WhenAny(gaps.Task, Task.Delay(TimeSpan.FromSeconds(10)));
            chapterNote = LoomoMcpTools.DescribeChapters(request.Chapters.Count, gaps.Task.IsCompletedSuccessfully ? gaps.Task.Result : null);
        }
        return new LoomoRoomResult(true, resolved.Message + chapterNote
            + " The user can narrow it to single commits from the commit list.");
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
    private static IReadOnlyList<DiffOpenTarget.CommitScope> PlaceTargets(IEnumerable<ClaudeWorkScope> scopes, bool sessionFilter)
        => scopes.Where(s => !s.Missing).Select(s => BaseTarget(s, named: true, sessionFilter)).ToList();

    /// <param name="sessionFilter">Diff に「この会話のファイル／すべて」の切り替えを持たせ、この会話のファイルから見せる（札・パレット）。</param>
    private static DiffOpenTarget.CommitScope ClaudeWorkTarget(ClaudeWorkScope scope, IEnumerable<ClaudeWorkScope> places, bool sessionFilter) {
        var all = PlacesWith(scope, places);
        return BaseTarget(scope, named: all.Count > 1 || scope.IsWorktree, sessionFilter) with {
            Places = all.Count > 1 ? PlaceTargets(all, sessionFilter) : [],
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

    private static DiffOpenTarget.CommitScope BaseTarget(ClaudeWorkScope scope, bool named, bool sessionFilter)
        => new(scope.RepositoryRoot, scope.StartCommit, null,
            named ? $"{scope.Label} の Claude の変更" : "Claude の変更",
            scope.SessionCommits.Count > 0
                ? $"この会話で Claude が作ったコミット（{DiffOpenTarget.Short(scope.StartCommit)} のあと）と作業中の変更"
                : "作業中の変更（この会話で Claude はまだコミットしていません）") {
            SessionCommits = scope.SessionCommits,
            PlaceName = ClaudeChangesNoticeViewModel.PlaceName(scope),
            SessionFiles = sessionFilter ? scope.SessionFiles : null,
        };
}
