using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using sk0ya.Loomo.App.Services;

namespace sk0ya.Loomo.App.ViewModels;
/// <summary>操作地点を日別に表示し、過去の地点への移動を要求する軌跡バー。</summary>
public sealed partial class TrailViewModel : ObservableObject
{
    private readonly Func<DateTime> _now;
    private readonly LoomoSettings? _settings;
    private readonly SettingsStore? _settingsStore;
    private readonly TrailRecordHandler _recorder;
    private readonly TrailStore _store;
    private bool _loaded;
    private int _workspaceLoadVersion;

    private bool _followingToday = true;

    /// <summary>いま記録が積まれている論理的な「今日」。<see cref="_todayLatest"/> はこの日に属する。
    /// 実行したまま日付を跨いだら、次の記録でこの日を新しい今日へ繰り上げてデデュープを仕切り直す。</summary>

    private string _workspaceKey = "";

    /// <summary>今日の最新エントリ（デデュープと離脱位置上書きの対象）。過去日を表示中でも
    /// 記録は常に今日へ積むため、表示リストとは別に保持する。</summary>

    public TrailViewModel(TrailStore store, Func<DateTime>? clock = null,
        LoomoSettings? settings = null, SettingsStore? settingsStore = null)
    {
        _settings = settings;
        _settingsStore = settingsStore;
        _now = clock ?? (() => DateTime.Now);
        _store = store;
        _recorder = new TrailRecordHandler(store, _now);
        _displayDate = Today;
        // 設定に保存された表示状態を初期反映する（field 直接代入なので OnVisibleChanged＝永続化は走らない）。
        _visible = settings?.TrailVisible ?? true;
        _expanded = settings?.TrailExpanded ?? false;
    }

    public ObservableCollection<TrailEntryViewModel> Entries { get; } = new();

    public event EventHandler<TrailEntryViewModel>? JumpRequested;

    /// <summary>表示中または保存済みの記録があるか。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BarVisible))]
    private bool _hasEntries;

    /// <summary>ユーザー設定による軌跡バーの表示ON/OFF。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BarVisible))]
    private bool _visible = true;

    public bool BarVisible => Visible && HasEntries;

    partial void OnVisibleChanged(bool value)
    {
        if (_settings is null || _settings.TrailVisible == value)
            return;   // 同じ値なら、設定が外で変わったのを写しただけ
        _settings.TrailVisible = value;
        try { _settingsStore?.Save(_settings); }
        catch { /* 永続化失敗でも表示切替自体は効かせる */ }
    }

    [RelayCommand]
    private void Hide() => Visible = false;

    /// <summary>展開ビュー（§27.14）を開いているか。バーと同じく設定へ永続化する。</summary>
    [ObservableProperty]
    private bool _expanded;

    partial void OnExpandedChanged(bool value)
    {
        if (_settings is null)
            return;
        _settings.TrailExpanded = value;
        try { _settingsStore?.Save(_settings); }
        catch { /* 永続化失敗でも開閉自体は効かせる */ }
    }

    [RelayCommand]
    private void ToggleExpanded() => Expanded = !Expanded;

    /// <summary>このワークスペースのコマンド実行が1回分記録された（展開ビューが読み直す合図）。</summary>
    public event EventHandler? CommandRunRecorded;

    /// <summary>表示中の日。記録は常に今日へ追加される。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DateLabel))]
    [NotifyPropertyChangedFor(nameof(DateTimeLabel))]
    private DateOnly _displayDate;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HourLabel))]
    [NotifyPropertyChangedFor(nameof(DateTimeLabel))]
    private int _currentIndex = -1;

    public ObservableCollection<TrailHourViewModel> Hours { get; } = new();

    private DateOnly Today => DateOnly.FromDateTime(_now());

    public bool IsViewingPast => !_followingToday;

    public string DateLabel => DisplayDate.ToString("M/d (ddd)");

    public string DateTimeLabel => $"{DateLabel}  {HourLabel}";

    public bool HasHours => Hours.Count > 0;

    /// <summary>ライブでは現在時刻、過去地点ではその時間帯を示す。</summary>
    public string HourLabel
    {
        get
        {
            // ライブ（今日を追従していて、かつ軌跡の最新地点＝「今」にいる）なら現在時刻を出す。
            if (_followingToday && CurrentIndex >= Entries.Count - 1)
                return _now().ToString("HH:mm");
            // 過去の地点へスクラブ中、または過去日表示中：その地点の時間帯を HH:00 で表す。
            var band = CurrentEntry?.Timestamp ?? _now();
            return $"{band.Hour:D2}:00";
        }
    }

    public TrailEntryViewModel? CurrentEntry =>
        CurrentIndex >= 0 && CurrentIndex < Entries.Count ? Entries[CurrentIndex] : null;

    public void EnsureLoaded()
    {
        if (_loaded)
            return;
        _loaded = true;
        ReloadForWorkspace();
    }

    /// <summary>表示・記録対象のワークスペースを切り替える。</summary>
    public void SetWorkspace(string workspaceKey)
    {
        if (string.Equals(_workspaceKey, workspaceKey, StringComparison.Ordinal))
            return;
        _workspaceKey = workspaceKey;
        _recorder.SetWorkspace(workspaceKey);
        Interlocked.Increment(ref _workspaceLoadVersion);
        if (_loaded)
            ReloadForWorkspace();
    }

    /// <summary>ワークスペース切替用。SQLiteの読込をUIスレッドから外し、結果だけをUIへ反映する。</summary>
    public async Task SetWorkspaceAsync(string workspaceKey, CancellationToken ct = default)
    {
        if (string.Equals(_workspaceKey, workspaceKey, StringComparison.Ordinal))
            return;

        _workspaceKey = workspaceKey;
        _recorder.SetWorkspace(workspaceKey);
        var version = Interlocked.Increment(ref _workspaceLoadVersion);
        if (!_loaded)
            return;

        try
        {
            var day = Today;
            var result = await Task.Run(() =>
            {
                ct.ThrowIfCancellationRequested();
                var records = LoadDay(workspaceKey, day);
                var hasAny = records.Count > 0 || _store.HasAny(workspaceKey);
                return (Records: records, HasAny: hasAny);
            }, ct).ConfigureAwait(true);

            if (version != _workspaceLoadVersion
                || !string.Equals(_workspaceKey, workspaceKey, StringComparison.Ordinal))
                return;

            ApplyRecords(day, result.Records);
            if (_followingToday)
                _recorder.SetLatest(day, Entries.Count > 0 ? Entries[^1] : null);
            HasEntries = result.HasAny;
        }
        catch (OperationCanceledException)
        {
            // 新しい切替が来た場合は、古い軌跡の読込結果を表示しない。
        }
        catch
        {
            // DB が読めなくてもメモリ内動作で続行する。
        }
    }

    private void ReloadForWorkspace()
    {
        try
        {
            LoadInto(Today);
            _recorder.SetLatest(Today, Entries.Count > 0 ? Entries[^1] : null);
            HasEntries = Entries.Count > 0 || _store.HasAny(_workspaceKey);
        }
        catch
        {
            // DB が読めなくてもメモリ内動作で続行する（以後の記録も best-effort）。
        }
    }

    // 記録 API は入力を正規化し、デデュープと永続化を TrailRecordHandler へ委譲する。
    public void RecordFile(string path, int line = -1, int column = -1,
        DisplayMode displayMode = DisplayMode.Layout, PaneKind? stagePane = null, string? paneLayout = null)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        Record(TrailEntryKind.File, path, Path.GetFileName(path), line, column, displayMode, stagePane, paneLayout);
    }

    public void RecordEdit(string path, int line = -1, int column = -1,
        DisplayMode displayMode = DisplayMode.Layout, PaneKind? stagePane = null, string? paneLayout = null)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        Record(TrailEntryKind.Edit, path, Path.GetFileName(path), line, column, displayMode, stagePane, paneLayout);
    }

    public void RecordGit(string operationKey, string label,
        DisplayMode displayMode = DisplayMode.Layout, PaneKind? stagePane = null)
    {
        if (string.IsNullOrWhiteSpace(operationKey)) return;
        Record(TrailEntryKind.Git, operationKey, string.IsNullOrWhiteSpace(label) ? "Git" : label,
            displayMode: displayMode, stagePane: stagePane, paneLayout: null);
    }

    /// <summary>Git ペインで読んだコミット（§24.103）。同じコミットを選び直しても 1 点（target が同じならデデュープで畳む）。</summary>
    public void RecordCommit(string repository, string hash, string? subject,
        DisplayMode displayMode = DisplayMode.Layout, PaneKind? stagePane = null, string? paneLayout = null)
    {
        if (string.IsNullOrWhiteSpace(repository) || !sk0ya.Loomo.Core.Files.LoomoLink.IsCommitHash(hash)) return;
        Record(TrailEntryKind.Commit, TrailLogic.CommitTarget(repository, hash), TrailLogic.CommitLabel(hash, subject),
            displayMode: displayMode, stagePane: stagePane, paneLayout: paneLayout);
    }

    /// <param name="redirectFrom">中継ページから来た遷移なら、その中継ページの URL。
    /// 直前の地点がそのページなら点を足さずに置き換える（中継ページを軌跡に残さない）。</param>
    public void RecordBrowser(string url, string? title,
        DisplayMode displayMode = DisplayMode.Layout, PaneKind? stagePane = null, string? paneLayout = null,
        string? redirectFrom = null)
    {
        if (string.IsNullOrWhiteSpace(url)) return;
        var label = string.IsNullOrWhiteSpace(title) ? HostOf(url) : title.Trim();
        Record(TrailEntryKind.Browser, url, label, displayMode: displayMode, stagePane: stagePane,
            paneLayout: paneLayout, replacesTarget: redirectFrom);
    }

    public void RecordPane(string paneKindName, string label,
        DisplayMode displayMode = DisplayMode.Layout, PaneKind? stagePane = null, string? paneLayout = null)
        => Record(TrailEntryKind.Pane, paneKindName, label, displayMode: displayMode, stagePane: stagePane,
            paneLayout: paneLayout);

    public void RecordPanel(string panelName, string label,
        DisplayMode displayMode = DisplayMode.Layout, PaneKind? stagePane = null, string? paneLayout = null)
        => Record(TrailEntryKind.Panel, panelName, label, displayMode: displayMode, stagePane: stagePane,
            paneLayout: paneLayout);

    public void RecordTerminal(Guid tabId, string label,
        DisplayMode displayMode = DisplayMode.Layout, PaneKind? stagePane = null, string? paneLayout = null)
        => Record(TrailEntryKind.Terminal, tabId.ToString("D"), label,
            displayMode: displayMode, stagePane: stagePane, paneLayout: paneLayout);

    public void RecordPreview(string path,
        DisplayMode displayMode = DisplayMode.Layout, PaneKind? stagePane = null, string? paneLayout = null)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        Record(TrailEntryKind.Preview, path, Path.GetFileName(path),
            displayMode: displayMode, stagePane: stagePane, paneLayout: paneLayout);
    }

    public void RecordSession(string id, string title,
        DisplayMode displayMode = DisplayMode.Layout, PaneKind? stagePane = null, string? paneLayout = null)
    {
        if (string.IsNullOrWhiteSpace(id)) return;
        Record(TrailEntryKind.Session, id, string.IsNullOrWhiteSpace(title) ? "セッション" : title,
            displayMode: displayMode, stagePane: stagePane, paneLayout: paneLayout);
    }

    public void RecordLayout(string layoutKey, string label,
        DisplayMode displayMode, PaneKind? stagePane, string? paneLayout)
        => Record(TrailEntryKind.Layout, layoutKey, label,
            displayMode: displayMode, stagePane: stagePane, paneLayout: paneLayout);

    /// <summary>全軌跡ソース共通の記録入口。</summary>
    public void Record(TrailEntryKind kind, string target, string label, int line = -1, int column = -1,
        DisplayMode displayMode = DisplayMode.Layout, PaneKind? stagePane = null, string? paneLayout = null,
        string? replacesTarget = null)
    {
        if (string.IsNullOrWhiteSpace(target))
            return;

        var result = _recorder.Record(new TrailRecordRequest(
            kind, target, label, line, column, displayMode, stagePane, paneLayout, replacesTarget));
        if (result is null) return;
        if (result.LiveDayChanged && _followingToday)
        {
            SetCurrent(-1); Entries.Clear(); DisplayDate = Today; OnEntriesChanged();
        }
        HasEntries = true;
        if (IsShowingToday())
        {
            if (result.Added) Entries.Add(result.Entry);
            SetCurrent(Entries.IndexOf(result.Entry));
            OnEntriesChanged();
        }
    }

    /// <summary>時間帯と時刻表示を現在のエントリから再構築する。</summary>
    private void OnEntriesChanged()
    {
        RecomputeHourBands();
        RebuildHours();
        OnPropertyChanged(nameof(HourLabel));
        OnPropertyChanged(nameof(DateTimeLabel));
        OnPropertyChanged(nameof(HasHours));
    }

    private void RecomputeHourBands()
    {
        for (var i = 0; i < Entries.Count; i++)
            Entries[i].StartsNewHour = i > 0 && Entries[i].Timestamp.Hour != Entries[i - 1].Timestamp.Hour;
    }

    private void RebuildHours()
    {
        var hours = Entries.Select(e => e.Timestamp.Hour).Distinct().OrderBy(h => h).ToList();
        Hours.Clear();
        foreach (var hour in hours)
            Hours.Add(new TrailHourViewModel(hour));
        UpdateHourSelection();   // 作り直した項目へ現在地の選択を貼り直す
    }

    public void RefreshHourLabel()
    {
        OnPropertyChanged(nameof(HourLabel));
        OnPropertyChanged(nameof(DateTimeLabel));
    }

    /// <summary>選択時間帯の先頭を現在地にする。</summary>
    public void SelectHour(TrailHourViewModel? hour)
    {
        if (hour is null)
            return;
        for (var i = 0; i < Entries.Count; i++)
        {
            if (Entries[i].Timestamp.Hour == hour.Hour)
            {
                SetCurrent(i);
                return;
            }
        }
    }

    /// <summary>最新ファイル地点の離脱位置を更新する。</summary>
    public void UpdateLatestFilePosition(string path, int line, int column)
    {
        _recorder.UpdateLatestFilePosition(path, line, column);
    }

    /// <summary>最新地点のペイン配置を同期する。</summary>
    public void UpdateLatestPaneLayout(string? paneLayout)
    {
        _recorder.UpdateLatestPaneLayout(paneLayout);
    }

    public string? LatestFileTarget =>
        _recorder.LatestFileTarget;

    /// <summary>最新地点がファイルか編集なら、その位置。</summary>
    internal TrailFilePosition? LatestFilePosition =>
        _recorder.LatestFilePosition;

    /// <summary>現在地を前後に動かし、移動後のエントリを返す。</summary>
    public TrailEntryViewModel? MoveCurrent(int delta)
    {
        if (Entries.Count == 0)
            return null;
        var next = Math.Clamp((CurrentIndex < 0 ? Entries.Count - 1 : CurrentIndex) + delta, 0, Entries.Count - 1);
        if (next == CurrentIndex)
            return null;   // 端で止まった＝移動なし（余計な再ジャンプをしない）
        SetCurrent(next);
        return Entries[next];
    }

    /// <summary>現在地を最新地点へ動かす。</summary>
    public TrailEntryViewModel? MoveToLatest()
    {
        if (Entries.Count == 0)
            return null;
        SetCurrent(Entries.Count - 1);
        return CurrentEntry;
    }

    private void SetCurrent(int index)
    {
        if (CurrentIndex == index)
            return;
        if (CurrentEntry is { } old)
            old.IsCurrent = false;
        CurrentIndex = index;
        if (CurrentEntry is { } entry)
            entry.IsCurrent = true;
        UpdateHourSelection();
    }

    /// <summary>時刻ポップアップのリストで、現在地が属する時間帯の項目だけを選択状態にする
    /// （どの時間帯を見ているのかをリスト上で示す、§27.7.2）。現在地の変化・時間帯一覧の再構築で呼ぶ。</summary>
    private void UpdateHourSelection()
    {
        var hour = CurrentEntry?.Timestamp.Hour;
        foreach (var h in Hours)
            h.IsSelected = hour.HasValue && h.Hour == hour.Value;
    }

    // ===== 日付の切替（過去の軌跡を追う） =====

    public void ShowDate(DateOnly day)
    {
        if (day == DisplayDate)
            return;
        try
        {
            LoadInto(day);
        }
        catch
        {
            // 読めなければ表示を変えない
        }
    }

    [RelayCommand]
    private void BackToToday() => ShowDate(Today);

    private void LoadInto(DateOnly day)
    {
        var records = LoadDay(_workspaceKey, day);
        ApplyRecords(day, records);
        // 今日に戻ったら、以後の記録が表示へも反映されるようデデュープ対象を差し替える。
        if (_followingToday)
        {
            _recorder.SetLatest(Today, Entries.Count > 0 ? Entries[^1] : null);
        }
    }

    private void ApplyRecords(DateOnly day, IReadOnlyList<TrailEntryViewModel> records)
    {
        SetCurrent(-1);
        Entries.Clear();
        foreach (var entry in records) Entries.Add(entry);
        DisplayDate = day;
        var today = Today;
        SetFollowingToday(day == today);
        OnEntriesChanged();
        if (Entries.Count > 0)
            SetCurrent(Entries.Count - 1);
    }

    private bool IsShowingToday() => _followingToday;

    private void SetFollowingToday(bool value)
    {
        if (_followingToday == value)
            return;
        _followingToday = value;
        OnPropertyChanged(nameof(IsViewingPast));
    }

    private static string HostOf(string url)
        => Uri.TryCreate(url, UriKind.Absolute, out var uri) && !string.IsNullOrEmpty(uri.Host)
            ? uri.Host
            : url;

    // ===== コマンドの実行記録（§24.23 この日のまとめ） =====

    /// <summary>可視ターミナルで終わった実行を1回分残す。<paramref name="workspaceKey"/> はそのタブの持ち主
    /// （裏のワークスペースのタブで終わった実行もその部屋の記録にする）。書けなくても何も止めない。</summary>
    public void RecordCommandRun(string workspaceKey, RecentTerminalCommandRun run)
    {
        if (string.IsNullOrWhiteSpace(run.Command))
            return;
        try { _store.AppendCommandRunDeferred(workspaceKey, run.FinishedUtc.ToLocalTime(), run.Command.Trim(), run.ExitCode); }
        catch { /* 記録は補助。失敗しても実行そのものには関係しない */ return; }
        if (string.Equals(workspaceKey, _workspaceKey, StringComparison.Ordinal))
            CommandRunRecorded?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>このワークスペースのその日のコマンド実行（古い順）。読めなければ空。</summary>
    public IReadOnlyList<CommandRunRecord> LoadCommandRuns(DateOnly day)
    {
        try { return _store.LoadCommandRuns(_workspaceKey, day); }
        catch { return Array.Empty<CommandRunRecord>(); }
    }

    // ===== しおり（§27.13） =====

    /// <summary>地点にしおりを付ける（メモを付け替える）。空白なら外す。</summary>
    public void SetNote(TrailEntryViewModel entry, string? note)
    {
        var normalized = NormalizeNote(note);
        entry.Note = normalized;
        try { _store.SetNoteDeferred(entry.Row, normalized); }
        catch { /* 永続化に失敗してもメモ自体は表示に残す（メモリ内動作へ縮退） */ }
    }

    /// <summary>しおりのメモの正規化：前後の空白を落とし、改行は1行に畳む（ツールチップと一覧で1行に読める）。</summary>
    public static string? NormalizeNote(string? note)
    {
        var text = string.Join(" ", (note ?? "").Split('\r', '\n')
            .Select(part => part.Trim()).Where(part => part.Length > 0));
        return text.Length == 0 ? null : text;
    }

    /// <summary>このワークスペースのしおり（新しい順・日をまたぐ）。読めなければ空。</summary>
    public IReadOnlyList<TrailNoteRecord> ListBookmarks()
    {
        try { return _store.ListNotes(_workspaceKey); }
        catch { return Array.Empty<TrailNoteRecord>(); }
    }

    /// <summary>しおりの地点へ戻る：その日の軌跡を読み込み、その点を現在地にしてジャンプを要求する。
    /// その日の読み込みに失敗したか、点が見つからなければ false（画面は変えない）。</summary>
    public bool JumpToBookmark(TrailNoteRecord bookmark)
    {
        if (bookmark.Day != DisplayDate)
            ShowDate(bookmark.Day);
        if (DisplayDate != bookmark.Day)
            return false;
        var entry = Entries.FirstOrDefault(e => e.Id == bookmark.Id);
        if (entry is null)
            return false;
        Jump(entry);
        return true;
    }

    /// <summary>その時刻にいた地点（その時刻以前で最も新しい点。無ければその日の最初の点）へ戻る。
    /// 展開ビューでコマンドや軸の空きを押したとき用。表示中の日に点が無ければ何もしない。</summary>
    public bool JumpToTime(DateTime time)
    {
        var entry = TrailTimelineLayout.EntryAt(Entries, time);
        if (entry is null)
            return false;
        Jump(entry);
        return true;
    }

    [RelayCommand]
    private void Jump(TrailEntryViewModel? entry)
    {
        if (entry is null)
            return;
        SetCurrent(Entries.IndexOf(entry));
        JumpRequested?.Invoke(this, entry);
    }

    private List<TrailEntryViewModel> LoadDay(string workspaceKey, DateOnly day) =>
        _store.LoadDay(workspaceKey, day).Select(record => new TrailEntryViewModel(
            record.Id, (TrailEntryKind)record.Kind, record.Target, record.Label, record.Timestamp,
            record.DisplayMode, record.StagePane, record.PaneLayout)
        {
            Line = record.Line,
            Column = record.Column,
            Note = record.Note,
        }).ToList();
}
