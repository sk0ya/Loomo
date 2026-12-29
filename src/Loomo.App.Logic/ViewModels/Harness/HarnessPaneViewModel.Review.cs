using System.Collections.ObjectModel;
using System.IO;
using System.Windows.Data;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.Core.Harness;
using sk0ya.Loomo.Services;

namespace sk0ya.Loomo.App.ViewModels;

/// <summary>分析タブ（§37.5）：依頼を書いて Claude Code を起こし、結果のファイルを待ち、要改善箇所を直してもらうか見送る。</summary>
public sealed partial class HarnessPaneViewModel
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(3);

    private string? _reviewDirectory;
    private HarnessReview? _review;
    private HarnessPendingReview? _pending;
    private Dictionary<string, HarnessReviewDecision> _decisions = new(StringComparer.Ordinal);
    private Dictionary<string, HarnessFixResult> _fixes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _stoppedFixPolls = new(StringComparer.Ordinal);
    private IReadOnlyList<HarnessReviewRow> _mainRows = [];
    private IReadOnlyList<HarnessReviewRow> _otherRows = [];
    private DispatcherTimer? _pollTimer;
    private int _stoppedPolls;
    private string? _unreadableText;
    private int _rowsVersion;

    /// <summary>Claude Code を起こす口（ShellWindow が渡す）。</summary>
    public IHarnessClaude? Claude { get; set; }

    /// <summary>「気になること」（任意）。</summary>
    [ObservableProperty] private string _note = "";

    /// <summary>前回の分析の日付・期間・会話数。まだ無ければ空。</summary>
    [ObservableProperty] private string _reviewSummary = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AnalyzeCommand))]
    [NotifyPropertyChangedFor(nameof(ShowIntro))]
    private bool _isWaiting;

    /// <summary>分析が結果まで届かなかった理由。無ければ空。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowIntro))]
    private string _problemText = "";

    [ObservableProperty] private string _waitingText = "";
    [ObservableProperty] private bool _canShowTerminal;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AnalyzeCommand))]
    [NotifyCanExecuteChangedFor(nameof(RequestFixCommand))]
    private bool _isStarting;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowIntro))]
    private bool _hasReview;

    /// <summary>結果はあるが、要改善箇所が 1 件も残っていない。</summary>
    [ObservableProperty] private bool _nothingToImprove;
    [ObservableProperty] private bool _showOthers;
    [ObservableProperty] private string _othersLabel = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelectedReviewRow))]
    [NotifyCanExecuteChangedFor(nameof(RequestFixCommand))]
    private HarnessReviewRow? _selectedReviewRow;

    public bool HasSelectedReviewRow => SelectedReviewRow is not null;

    /// <summary>まだ一度も分析していないときの案内を出すか。</summary>
    public bool ShowIntro => !HasReview && !IsWaiting && ProblemText.Length == 0;

    public ObservableCollection<HarnessReviewRow> ReviewRows { get; } = new();

    private ListCollectionView? _reviewView;
    /// <summary>左の一覧（要改善・直すよう頼んだ・そのほかで見出しを分ける）。</summary>
    public System.ComponentModel.ICollectionView ReviewView
    {
        get
        {
            if (_reviewView is null)
            {
                _reviewView = new ListCollectionView(ReviewRows);
                _reviewView.GroupDescriptions.Add(new PropertyGroupDescription(nameof(HarnessReviewRow.Group)));
            }
            return _reviewView;
        }
    }

    // ===== 読み込み =====

    private string? CurrentReviewDirectory()
        => _workspace.PrimaryFolder is { } folder ? _store.DirectoryFor(ClaudeTranscriptLocator.Slug(folder), folder) : null;

    private async Task LoadReviewAsync()
    {
        var directory = CurrentReviewDirectory();
        var loaded = directory is null
            ? (Review: null, Pending: null, Decisions: new Dictionary<string, HarnessReviewDecision>(StringComparer.Ordinal),
                Fixes: new Dictionary<string, HarnessFixResult>(StringComparer.Ordinal))
            : await Task.Run(() =>
            {
                var decisions = HarnessReviewStore.LoadDecisions(directory);
                return (Review: HarnessReviewStore.LoadLatest(directory), Pending: HarnessReviewStore.LoadPending(directory),
                    Decisions: decisions, Fixes: ReadFixes(directory, decisions));
            });
        if (directory != CurrentReviewDirectory())
            return;   // 読んでいる間にワークスペースが替わった
        if (_reviewDirectory != directory)
        {
            _reviewDirectory = directory;
            SelectedReviewRow = null;
        }
        _review = loaded.Review;
        _decisions = loaded.Decisions;
        _fixes = loaded.Fixes;
        SetPending(loaded.Pending);
        UpdatePolling();
        await RebuildReviewRowsAsync();
        await PollAsync();   // Loomo を閉じている間に終わっていれば、すぐ出す
    }

    private void SetPending(HarnessPendingReview? pending)
    {
        if (_pending?.Id != pending?.Id)
        {
            _stoppedPolls = 0;
            _unreadableText = null;
        }
        _pending = pending;
        IsWaiting = pending is { Note: null };
        ProblemText = pending?.Note ?? "";
        WaitingText = pending is null ? "" : $"分析中（{HarnessFormat.Time(pending.StartedAt)} から）。終わると結果がここに出ます。";
        CanShowTerminal = pending?.TabId is not null;
        UpdatePolling();
    }

    /// <summary>頼んだまま結果の出ていない要改善箇所。</summary>
    private List<KeyValuePair<string, HarnessReviewDecision>> WaitingFixes()
        => _decisions.Where(d => d.Value is { Kind: HarnessDecisionKind.Requested, RequestId: not null, Stopped: false }
            && d.Value.ReviewId == _review?.Id && !_fixes.ContainsKey(d.Key)).ToList();

    /// <summary>分析か「直してもらう」の結果を待っている間だけ、ファイルを見に行く。</summary>
    private void UpdatePolling()
    {
        if (_pending is null && WaitingFixes().Count == 0)
        {
            _pollTimer?.Stop();
            return;
        }
        if (_pollTimer is null)
        {
            _pollTimer = new DispatcherTimer { Interval = PollInterval };
            _pollTimer.Tick += async (_, _) =>
            {
                await PollAsync();
                await PollFixesAsync();
            };
        }
        _pollTimer.Start();
    }

    private async Task RebuildReviewRowsAsync()
    {
        var version = ++_rowsVersion;
        var review = _review;
        var decisions = new Dictionary<string, HarnessReviewDecision>(_decisions, StringComparer.Ordinal);
        var fixes = new Dictionary<string, HarnessFixResult>(_fixes, StringComparer.Ordinal);
        var folders = _workspace.Folders.ToList();
        var conversations = (_snapshot?.Runs ?? [])
            .GroupBy(r => r.TranscriptPath, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => $"{HarnessFormat.Time(g.First().StartedAt)}  {g.First().Title}", StringComparer.OrdinalIgnoreCase);
        var (main, others) = review is null
            ? ([], [])
            : await Task.Run(() => HarnessReviewRows.Build(review, decisions, fixes,
                path => conversations.GetValueOrDefault(path) ?? OlderConversation(path), where => ResolveFixPath(where, folders)));
        if (version != _rowsVersion)
            return;
        KeepOpenEvidence(_mainRows.Concat(_otherRows), main.Concat(others));
        (_mainRows, _otherRows) = (main, others);
        HasReview = review is not null;
        NothingToImprove = review is not null && main.All(r => r.Kind == HarnessReviewRowKind.Fixed);
        ReviewSummary = review is null ? "" : $"前回 {HarnessFormat.Date(review.At)}"
            + (review.From.Length > 0 && review.To.Length > 0 && review.Conversations is { } n ? $"（{review.From}〜{review.To} の {n} 会話）" : "");
        OthersLabel = $"そのほか {others.Count}";
        ShowRows();
    }

    /// <summary>組み直しても、開いて読んでいたやり取りは開いたままにする。</summary>
    private static void KeepOpenEvidence(IEnumerable<HarnessReviewRow> before, IEnumerable<HarnessReviewRow> after)
    {
        var open = before.SelectMany(r => r.Evidence.Where(e => e.IsOpen).Select(e => (r.Key, Row: e))).ToList();
        foreach (var row in open.Count == 0 ? [] : after)
        foreach (var evidence in row.Evidence)
        {
            if (open.FirstOrDefault(o => o.Key == row.Key && o.Row.Evidence == evidence.Evidence).Row is { } old)
                (evidence.Excerpt, evidence.ExcerptProblem, evidence.IsOpen) = (old.Excerpt, old.ExcerptProblem, true);
        }
    }

    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> _olderConversations = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>いま見ている期間に入らない会話の開始と題。記録を直に読む（裏のスレッドで呼ぶ）。</summary>
    private string? OlderConversation(string path)
    {
        if (_olderConversations.TryGetValue(path, out var known))
            return known;
        try
        {
            var run = ClaudeTranscriptParser.Parse(Path.GetFileNameWithoutExtension(path), path, ClaudeTranscriptLocator.ReadUtf8Lines(path));
            return _olderConversations[path] = $"{HarnessFormat.Time(run.StartedAt)}  {run.Title}";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;   // 記録がもう無い
        }
    }

    private void ShowRows()
    {
        var key = SelectedReviewRow?.Key;
        ReviewRows.Clear();
        foreach (var row in ShowOthers ? _mainRows.Concat(_otherRows) : _mainRows)
            ReviewRows.Add(row);
        SelectedReviewRow = ReviewRows.FirstOrDefault(r => r.Key == key) ?? ReviewRows.FirstOrDefault();
    }

    partial void OnShowOthersChanged(bool value) => ShowRows();

    /// <summary>「直す場所」が開けるファイルなら絶対パス。文章の中のパスは探さない（丸ごとか、最初の語だけを見る）。</summary>
    internal static string? ResolveFixPath(string where, IReadOnlyList<string> folders)
    {
        var whole = where.Trim().Trim('`');
        foreach (var candidate in new[] { whole, whole.Split([' ', '　', '（', '(', '、', '＋', '`'], 2)[0] })
        {
            if (candidate.Length == 0 || candidate.IndexOfAny(Path.GetInvalidPathChars()) >= 0)
                continue;
            var path = candidate.StartsWith("~/", StringComparison.Ordinal) || candidate.StartsWith("~\\", StringComparison.Ordinal)
                ? Path.Combine(UserProfile, candidate[2..]) : candidate;
            var found = Path.IsPathFullyQualified(path)
                ? (File.Exists(path) ? path : null)
                : folders.Select(f => Path.Combine(f, path)).FirstOrDefault(File.Exists);
            if (found is not null)
                return Path.GetFullPath(found);
        }
        return null;
    }

    // ===== 分析を始める・待つ =====

    private bool CanAnalyze => !IsLoading && !IsStarting && !IsWaiting && _snapshot is { Runs.Count: > 0 } && _workspace.PrimaryFolder is not null;

    [RelayCommand(CanExecute = nameof(CanAnalyze))]
    private async Task AnalyzeAsync()
    {
        if (Claude is not { } claude || _snapshot is not { } snapshot
            || _workspace.PrimaryFolder is not { } folder || CurrentReviewDirectory() is not { } directory)
            return;
        IsStarting = true;
        try
        {
            var now = DateTimeOffset.Now;
            var id = HarnessReviewStore.NewId(now);
            var request = HarnessReviewStore.RequestPath(directory, id);
            var (note, review, decisions) = (Note, _review, new Dictionary<string, HarnessReviewDecision>(_decisions, StringComparer.Ordinal));
            await Task.Run(() =>
            {
                var runs = snapshot.Runs.Where(r => !HarnessReviewStore.IsReviewRun(r)).ToList();
                Directory.CreateDirectory(directory);
                File.WriteAllText(request, HarnessAnalysisPrompt.Build(runs, snapshot.Definition.Components, snapshot.Since, now, DisplayPath,
                    HarnessReviewStore.ResultPath(directory, id), snapshot.Definition.Enforcements, note, review, decisions));
            });
            if (await claude.StartAsync(folder, $"{request} を読んで、書かれているとおりに進めてください。", directory) is not { } tab)
                return;
            var pending = new HarnessPendingReview(id, now, tab, null);
            await Task.Run(() => HarnessReviewStore.SavePending(directory, pending));
            if (directory != CurrentReviewDirectory())
                return;   // 戻ってきたときに保存した側から読む
            Note = "";
            SetPending(pending);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ToastService.Error($"分析を始められませんでした: {ex.Message}");
        }
        finally
        {
            IsStarting = false;
        }
    }

    private bool _polling;

    /// <summary>結果のファイルが書かれたか、書かれないまま Claude Code が終わったかを見る。</summary>
    internal async Task PollAsync()
    {
        if (_polling || _pending is not { } pending || _reviewDirectory is not { } directory)
            return;
        _polling = true;
        try
        {
            var (review, text, error) = await Task.Run(() => ReadResult(directory, pending.Id));
            if (!ReferenceEquals(_pending, pending) || directory != _reviewDirectory)
                return;
            if (review is not null)
            {
                HarnessReviewStore.SavePending(directory, null);
                _review = review;
                SetPending(null);
                await RebuildReviewRowsAsync();
                ToastService.Success($"Claude Code の使い方の分析が終わりました（要改善 {_mainRows.Count(r => r.IsOpen)} 件）。");
                return;
            }
            if (error is not null)
            {
                // 書いている途中を読んだだけかもしれない。中身が変わらないまま 2 度読めなかったら知らせる。
                if (text == _unreadableText)
                    SetProblem(directory, pending, $"結果を読めませんでした：{error}。");
                _unreadableText = text;
                return;
            }
            _stoppedPolls = pending.TabId is { } tab && Claude?.HasStopped(tab) == true ? _stoppedPolls + 1 : 0;
            if (_stoppedPolls >= 2)
                SetProblem(directory, pending, "結果が出る前に Claude Code が終わりました。");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }   // 次の確認でもう一度
        finally
        {
            _polling = false;
        }
    }

    private static Dictionary<string, HarnessFixResult> ReadFixes(string directory, IEnumerable<KeyValuePair<string, HarnessReviewDecision>> decisions)
    {
        var fixes = new Dictionary<string, HarnessFixResult>(StringComparer.Ordinal);
        foreach (var (id, decision) in decisions)
        {
            if (decision is { Kind: HarnessDecisionKind.Requested, RequestId: { } request } && HarnessReviewStore.LoadFix(directory, request) is { } fix)
                fixes[id] = fix;
        }
        return fixes;
    }

    private bool _pollingFixes;

    /// <summary>頼んだものの結果が書かれたか、書かれないまま Claude Code が終わったかを見る。</summary>
    internal async Task PollFixesAsync()
    {
        if (_pollingFixes || _reviewDirectory is not { } directory || WaitingFixes() is not { Count: > 0 } waiting)
            return;
        _pollingFixes = true;
        try
        {
            var found = await Task.Run(() => ReadFixes(directory, waiting));
            if (directory != _reviewDirectory)
                return;
            var changed = false;
            foreach (var (id, decision) in waiting)
            {
                if (!_decisions.TryGetValue(id, out var current) || current != decision)
                    continue;   // 読んでいる間に頼み直した・見送った
                if (found.TryGetValue(id, out var fix))
                {
                    _fixes[id] = fix;
                    changed = true;
                    if (fix.Fixed) ToastService.Success($"直しました：{decision.Title}");
                    else ToastService.Info($"直しませんでした：{decision.Title}");
                    continue;
                }
                var stopped = decision.TabId is { } tab && Claude?.HasStopped(tab) == true ? _stoppedFixPolls.GetValueOrDefault(id) + 1 : 0;
                _stoppedFixPolls[id] = stopped;
                if (stopped < 2)
                    continue;
                var next = new Dictionary<string, HarnessReviewDecision>(_decisions, StringComparer.Ordinal) { [id] = decision with { Stopped = true } };
                HarnessReviewStore.SaveDecisions(directory, next);
                _decisions = next;
                changed = true;
            }
            if (changed)
            {
                UpdatePolling();
                await RebuildReviewRowsAsync();
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }   // 次の確認でもう一度
        finally
        {
            _pollingFixes = false;
        }
    }

    private void SetProblem(string directory, HarnessPendingReview pending, string note)
    {
        if (pending.Note == note)
            return;
        var next = pending with { Note = note };
        HarnessReviewStore.SavePending(directory, next);
        SetPending(next);
    }

    private static (HarnessReview? Review, string? Text, string? Error) ReadResult(string directory, string id)
    {
        var path = HarnessReviewStore.ResultPath(directory, id);
        if (!File.Exists(path))
            return default;
        var text = File.ReadAllText(path);
        try { return (HarnessReviewStore.Parse(id, text), text, null); }
        catch (HarnessReviewFormatException ex) { return (null, text, ex.Message); }
    }

    /// <summary>待つのをやめる（Claude Code は止めない）。前回の結果はそのまま。</summary>
    [RelayCommand]
    private void StopWaiting()
    {
        if (_reviewDirectory is { } directory && _pending is not null && TryStore(() => HarnessReviewStore.SavePending(directory, null)))
            SetPending(null);
    }

    [RelayCommand]
    private void ShowTerminal()
    {
        if (_pending?.TabId is { } tab)
            Claude?.Show(tab);
    }

    // ===== 1 件をどうするか =====

    private bool CanRequestFix => !IsStarting && (SelectedReviewRow is { CanRequest: true } || SelectedReviewRow is { CanRequestAgain: true });

    [RelayCommand(CanExecute = nameof(CanRequestFix))]
    private async Task RequestFixAsync()
    {
        if (Claude is not { } claude || SelectedReviewRow?.Finding is not { } finding || _review is not { } review
            || _reviewDirectory is not { } directory || _workspace.PrimaryFolder is not { } folder)
            return;
        IsStarting = true;
        try
        {
            // 名前は秒まで。続けて頼んでも前の依頼・結果と重ならないようにずらす。
            var at = DateTimeOffset.Now;
            while (File.Exists(HarnessReviewStore.RequestPath(directory, HarnessReviewStore.FixPrefix + HarnessReviewStore.NewId(at))))
                at = at.AddSeconds(1);
            var id = HarnessReviewStore.FixPrefix + HarnessReviewStore.NewId(at);
            var request = HarnessReviewStore.RequestPath(directory, id);
            await Task.Run(() => File.WriteAllText(request, HarnessAnalysisPrompt.BuildFix(finding, HarnessReviewStore.ResultPath(directory, id))));
            if (await claude.StartAsync(folder, $"{request} を読んで、書かれている 1 件を直してください。", directory) is not { } tab
                || directory != _reviewDirectory)
                return;
            await DecideAsync(finding.Id,
                new HarnessReviewDecision(HarnessDecisionKind.Requested, DateTimeOffset.Now, finding.Title, review.Id, id, tab));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ToastService.Error($"頼めませんでした: {ex.Message}");
        }
        finally
        {
            IsStarting = false;
        }
    }

    [RelayCommand]
    private void ShowFixTerminal()
    {
        if (SelectedReviewRow is { TabId: { } tab })
            Claude?.Show(tab);
    }

    /// <summary>直した変更を Diff で見る。</summary>
    [RelayCommand]
    private void ShowFixChanges()
    {
        if (SelectedReviewRow is { Result: { Commits: { Count: > 0 } commits } result } row
            && (Path.IsPathFullyQualified(result.Repository) ? result.Repository : _workspace.PrimaryFolder) is { } repository)
            ChangesRequested?.Invoke(this, new DiffOpenTarget.CommitScope(repository, commits[0] + "^", commits[^1], row.Title, row.Title) { SessionCommits = commits });
    }

    [RelayCommand]
    private async Task DismissAsync()
    {
        if (SelectedReviewRow is not { IsOpen: true, Finding: { } finding } row || _review is not { } review)
            return;
        // 見送った行は「そのほか」へ移る。続けて見ていけるよう、次の行を選んでおく。
        var index = ReviewRows.IndexOf(row);
        var next = ReviewRows.ElementAtOrDefault(index + 1) ?? ReviewRows.ElementAtOrDefault(index - 1);
        if (await DecideAsync(finding.Id, new HarnessReviewDecision(HarnessDecisionKind.Dismissed, DateTimeOffset.Now, finding.Title, review.Id), next))
            ToastService.Info("見送りました。「そのほか」から戻せます。");
    }

    [RelayCommand]
    private async Task RestoreDismissedAsync()
    {
        if (SelectedReviewRow is { IsDismissed: true, DecisionId: { } id })
            await DecideAsync(id, null);
    }

    private async Task<bool> DecideAsync(string id, HarnessReviewDecision? decision, HarnessReviewRow? select = null)
    {
        if (_reviewDirectory is not { } directory)
            return false;
        var next = new Dictionary<string, HarnessReviewDecision>(_decisions, StringComparer.Ordinal);
        if (decision is null) next.Remove(id);
        else next[id] = decision;
        if (!TryStore(() => HarnessReviewStore.SaveDecisions(directory, next)))
            return false;
        _decisions = next;
        _fixes.Remove(id);
        _stoppedFixPolls.Remove(id);
        UpdatePolling();
        if (select is not null)
            SelectedReviewRow = select;
        await RebuildReviewRowsAsync();
        return true;
    }

    private static bool TryStore(Action store)
    {
        try
        {
            store();
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ToastService.Error($"保存できませんでした: {ex.Message}");
            return false;
        }
    }

    /// <summary>根拠の前後のやり取りを、その場で開け閉めする。</summary>
    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task ToggleEvidenceAsync(HarnessEvidenceRow? row)
    {
        if (row is not { Exists: true })
            return;
        row.IsOpen = !row.IsOpen;
        if (!row.IsOpen || row.Excerpt.Count > 0)
            return;
        try
        {
            row.Excerpt = await Task.Run(() => HarnessTranscriptExcerpt
                .Read(ClaudeTranscriptLocator.ReadUtf8Lines(row.Evidence.Path), row.Evidence.Line).Select(l => new HarnessExcerptRow(l)).ToList());
            row.ExcerptProblem = row.Excerpt.Count > 0 ? "" : "この行の前後に発言はありません。";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            row.ExcerptProblem = $"記録を読めませんでした: {ex.Message}";
        }
    }

    /// <summary>会話の記録そのもの（JSONL）をエディタで開く。</summary>
    [RelayCommand]
    private void OpenEvidence(HarnessEvidenceRow? row)
    {
        if (row is { Exists: true })
            OpenRequested?.Invoke(this, new HarnessOpenRequest(row.Evidence.Path, row.Evidence.Line));
    }

    [RelayCommand]
    private void OpenFixPlace()
    {
        if (SelectedReviewRow?.FixPath is { } path)
            OpenRequested?.Invoke(this, new HarnessOpenRequest(path, 0));
    }
}
