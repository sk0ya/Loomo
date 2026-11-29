using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using sk0ya.Loomo.App.ViewModels;
using GitService = sk0ya.Loomo.Services.GitService;

namespace sk0ya.Loomo.App.Services;

/// <summary>
/// 「留守中に起きたこと」（§24.22）。袖のバッジ（§24.1）が「いま」の周辺視野なら、これは<b>いなかった間</b>の周辺視野——
/// 離れていた人が戻ったとき、その間に終わったコマンド・HEAD の動き・書き換わったファイルを右下のカードで1度だけ知らせ、
/// 各行からその出来事の次の一手を開く。判定は <see cref="PresenceTracker"/>、まとめは <see cref="AwaySummaryBuilder"/>。
/// 同じカードで「この日のまとめ」（§24.23）も出す。
/// </summary>
/// <param name="activeWorkspace">いまの部屋（読んでいる間に移ったら、前の部屋のまとめは出さない）。</param>
internal sealed class AwaySummaryFeature(
    AwaySummaryViewModel card,
    TrailViewModel trail,
    GitService git,
    Func<WorkspaceSnapshot?> activeWorkspace,
    TerminalOutputsFeature terminalOutputs,
    IRoomWindow window,
    IRoomEditors editors,
    IRoomDiff diff,
    IRoomPanes panes)
{
    /// <summary>reflog と作業ツリーを読む上限（大きなリポジトリで戻った瞬間を重くしない）。</summary>
    private const int AwayReflogTake = 40;
    private const int AwayMaxStatFiles = 2000;

    /// <summary>この日のまとめを読む reflog の上限（ページ単位でその日より前に届くまで読む）。</summary>
    private const int DaySummaryReflogPage = 100;
    private const int DaySummaryReflogMax = 1000;

    /// <summary>留守中のまとめを手を付けずに置いたら消えるまでの時間。数えるのは Loomo が前面で、ポインタが
    /// カードに乗っていない間だけ（乗ったら・離れたら最初から数え直す）。消えても「もう一度表示」で戻せる。</summary>
    private static readonly TimeSpan AwayCardIdleDismiss = TimeSpan.FromSeconds(60);

    /// <summary>入力を受け取る部屋（どの Loomo ウィンドウの入力でもこの部屋へ届ける）。</summary>
    private static AwaySummaryFeature? s_current;
    private static bool s_inputHooked;

    private readonly PresenceTracker _presence = new();
    private readonly DispatcherTimer _presenceTimer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(30) };
    private readonly DispatcherTimer _dismissTimer = new(DispatcherPriority.Background) { Interval = AwayCardIdleDismiss };
    private bool _appActive = true;

    public void Start()
    {
        s_current = this;
        // ウィンドウではなく<b>アプリ</b>の活性で見る。切り離したウィンドウ（§21.4）へ移っただけで
        // 主ウィンドウは非アクティブになるが、人は部屋の中に居る。
        if (Application.Current is { } app)
        {
            app.Deactivated += (_, _) =>
            {
                _appActive = false;
                _presence.OnDeactivated(DateTime.UtcNow);
                UpdateDismissTimer();
            };
            app.Activated += (_, _) =>
            {
                _appActive = true;
                OnReturn();
            };
        }
        // 前面のまま席を立った場合は、戻りを入力で知る（どの Loomo ウィンドウの入力でもよい）。
        if (!s_inputHooked)
        {
            s_inputHooked = true;
            EventManager.RegisterClassHandler(typeof(Window), UIElement.PreviewKeyDownEvent,
                new KeyEventHandler((_, e) => s_current?.OnKey(e)), true);
            EventManager.RegisterClassHandler(typeof(Window), UIElement.PreviewMouseDownEvent,
                new MouseButtonEventHandler((_, _) => s_current?.OnInput()), true);
        }
        _presenceTimer.Tick += (_, _) =>
        {
            if (_appActive && TryGetLastInputUtc() is { } lastInput)
                _presence.OnIdleCheck(DateTime.UtcNow, lastInput);
        };
        _presenceTimer.Start();
        card.ItemOpenRequested += (_, item) => OpenItem(item);
        card.CopyRequested += (_, text) =>
        {
            try
            {
                Clipboard.SetText(text);
                ToastService.Info("まとめを Markdown でコピーしました。");
            }
            catch { /* クリップボード占有中は無視 */ }
        };
        _dismissTimer.Tick += (_, _) =>
        {
            _dismissTimer.Stop();
            if (CanCountDismiss())
                card.CloseCommand.Execute(null);
        };
        // 数え直しの合図は「出した（置き換えを含む）」と「ポインタの出入り」だけ。閉じたときは Tick 側で見て何もしない
        card.Shown += (_, _) => UpdateDismissTimer();
        card.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(AwaySummaryViewModel.IsPointerOver))
                UpdateDismissTimer();
        };
        window.Window.Closed += (_, _) =>
        {
            _presenceTimer.Stop();
            _dismissTimer.Stop();
            if (ReferenceEquals(s_current, this))
                s_current = null;
        };
    }

    /// <summary>直前の留守中のまとめをもう一度出す（× で閉じた後に読み返す口・§24.22）。</summary>
    public void Reshow()
    {
        if (card.LastAway is { } last)
            card.Show(last, onRequest: true);
        else
            ToastService.Info("まだ留守中のまとめはありません（5分以上離れて戻ると出ます）。");
    }

    /// <summary>軌跡で表示中の日のまとめ（§24.23）。</summary>
    public void ShowTrailDay() => _ = ShowDayAsync(trail.DisplayDate);

    /// <summary>自動で消えるまでの時間を数えてよいか：向こうから出したまとめが出ていて、人が前面の Loomo に居て
    /// （また前面のまま席を立っていない）、ポインタがカードに乗っていない。</summary>
    private bool CanCountDismiss() =>
        _appActive && !_presence.IsAway
        && card is { IsVisible: true, AutoDismiss: true, IsPointerOver: false };

    /// <summary>条件がそろっていれば最初から数え直し、そろっていなければ止める。</summary>
    private void UpdateDismissTimer()
    {
        _dismissTimer.Stop();
        if (CanCountDismiss())
            _dismissTimer.Start();
    }

    /// <summary>キー入力：戻りの合図に加えて、Esc で向こうから出したまとめを閉じる。Esc は<b>食べない</b>——Vim の
    /// 挿入モード抜けやダイアログの取り消しはそのまま効き、ついでにカードも片付く（読み損ねても「もう一度表示」で戻せる）。
    /// 自分で開いたまとめ（この日のまとめ・もう一度表示）は Esc では閉じない——Vim では Esc は息をするように押す。</summary>
    private void OnKey(KeyEventArgs e)
    {
        OnInput();
        if (e.Key == Key.Escape && card is { IsVisible: true, AutoDismiss: true })
            card.CloseCommand.Execute(null);
    }

    private void OnInput()
    {
        if (_presence.IsAway && _appActive)
            OnReturn();
    }

    private void OnReturn()
    {
        if (_presence.OnReturn(DateTime.UtcNow) is { } since)
            _ = ShowAwayAsync(since, DateTime.UtcNow);
        // 前面のまま席を立っていた間は数えていないので、戻ったら残っているカードの時間を数え直す
        UpdateDismissTimer();
    }

    private async Task ShowAwayAsync(DateTime sinceUtc, DateTime returnedUtc)
    {
        if (activeWorkspace() is not { } workspace)
            return;
        try
        {
            var commands = workspace.RecentTerminalCommands?.ToList() ?? new List<RecentTerminalCommandSnapshot>();
            // 全リポジトリぶん（§40.8.5）。以前は Git パネルの対象のリポジトリだけで、もう一方のリポジトリで留守中に
            // 進んだこと（ターミナルのコミット・変更）は知らせに出なかった。
            var reflog = new List<GitReflogEntry>();
            var files = new List<AwayFileChange>();
            foreach (var repository in await RepositoryWindowsAsync())
            {
                var page = await repository.GetReflogAsync("HEAD", 0, AwayReflogTake);
                if (page.Error is null)
                    reflog.AddRange(page.Entries);
                var status = await repository.GetStatusAsync();
                if (status.IsRepository && repository.RootPath is { Length: > 0 } root)
                    files.AddRange(await Task.Run(() => StatChangedFiles(root, status)));
            }
            reflog.Sort((a, b) => Nullable.Compare(b.Time, a.Time));
            // 読んでいる間に別のワークスペースへ移ったら、前の部屋のまとめは出さない
            if (!ReferenceEquals(activeWorkspace(), workspace))
                return;
            var summary = AwaySummaryBuilder.Build(sinceUtc, returnedUtc, commands, reflog, files);
            if (!summary.IsEmpty)
                card.Show(summary);
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            // 知らせは補助。読めなければ出さないだけで、戻ってきた人の操作は止めない
        }
    }

    /// <summary>その日に部屋で起きたこと（しおり・コマンド・Git・変更中のファイル）を留守中と同じカードで出す。
    /// まとめは保存せず、開くたびに記録から組み立てる。</summary>
    private async Task ShowDayAsync(DateOnly day)
    {
        if (activeWorkspace() is not { } workspace)
            return;
        try
        {
            var (bookmarks, runs) = await Task.Run(() => (trail.ListBookmarks(), trail.LoadCommandRuns(day)));
            var reflog = new List<GitReflogEntry>();
            var files = new List<AwayFileChange>();
            // 全リポジトリぶん（§40.8.5・留守中の知らせと同じ）。
            foreach (var repository in await RepositoryWindowsAsync())
            {
                // reflog は新しい順。その日の始まりより古い記録に届くまでページを読む
                var dayStart = new DateTimeOffset(day.ToDateTime(TimeOnly.MinValue, DateTimeKind.Local));
                for (int skip = 0; skip < DaySummaryReflogMax; skip += DaySummaryReflogPage)
                {
                    var page = await repository.GetReflogAsync("HEAD", skip, DaySummaryReflogPage);
                    if (page.Error is not null)
                        break;
                    reflog.AddRange(page.Entries);
                    if (!page.HasMore || page.Entries.Count == 0 || page.Entries[^1].Time is { } oldest && oldest < dayStart)
                        break;
                }
                var status = await repository.GetStatusAsync();
                if (status.IsRepository && repository.RootPath is { Length: > 0 } root)
                    files.AddRange(await Task.Run(() => StatChangedFiles(root, status)));
            }
            reflog.Sort((a, b) => Nullable.Compare(b.Time, a.Time));
            if (!ReferenceEquals(activeWorkspace(), workspace))
                return;
            var summary = DaySummaryBuilder.Build(day, bookmarks, runs, reflog, files);
            if (summary.IsEmpty)
                ToastService.Info($"{day:M/d} の記録（しおり・コマンド・Git・変更中のファイル）はありません。");
            else
                card.Show(summary, onRequest: true);
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            ToastService.Info("この日のまとめを読めませんでした。");
        }
    }

    /// <summary>ワークスペースの全リポジトリの、対象を固定した窓口（§40.5）。一覧は背景で作る。リポジトリが無ければ空。</summary>
    private async Task<IReadOnlyList<GitService>> RepositoryWindowsAsync()
    {
        var repositories = await Task.Run(() => git.Repositories.Repositories);
        return repositories.Select(r => git.For(r)).ToList();
    }

    /// <summary>変更中のファイルの更新時刻（書き出しスレッドではなくプールで。ファイル数は上限で切る）。
    /// 消えたファイルは時刻が無いので数えない（いつ消えたかは分からない）。</summary>
    private static IReadOnlyList<AwayFileChange> StatChangedFiles(string root, GitStatusSnapshot status)
    {
        var result = new List<AwayFileChange>();
        foreach (var entry in status.Unstaged.Concat(status.Staged)
                     .GroupBy(e => e.Path, StringComparer.Ordinal).Select(g => g.First())
                     .Take(AwayMaxStatFiles))
        {
            try
            {
                var full = Path.GetFullPath(Path.Combine(root, entry.Path));
                var info = new FileInfo(full);
                if (info.Exists)
                    result.Add(new AwayFileChange(full, entry.Path, entry, info.LastWriteTimeUtc));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
            }
        }
        return result;
    }

    /// <summary>行を押したとき：その出来事の「次の一手」を開く。カードは閉じない（続けて他の行も見る）。</summary>
    private void OpenItem(AwayItem item)
    {
        switch (item.Payload)
        {
            case string command:
                OpenCommand(command);
                break;
            case GitReflogEntry entry when entry.MovedCommit:
                // その操作で HEAD がどこからどこへ動いたか＝何が入った／消えたか
                diff.Show(new DiffOpenTarget.CommitRange(entry.PreviousHash, entry.Hash, item.Title));
                break;
            case GitReflogEntry:
                panes.EnsureVisible(PaneKind.Git);
                panes.Focus(PaneKind.Git);
                break;
            case AwayFileChange file when file.Entry.IsUntracked:
                _ = editors.OpenFileAsync(file.FullPath);
                break;
            case AwayFileChange file:
                diff.Show(new DiffOpenTarget.WorkingTreeFile(file.Entry, IsStaged: file.Entry.WorkStatus is ' ' or '.'));
                break;
            case TrailNoteRecord bookmark:
                if (!trail.JumpToBookmark(bookmark))
                    ToastService.Info("そのしおりの地点が見つかりませんでした。");
                break;
        }
    }

    /// <summary>コマンド：出力が残っていれば前回と比べる（無ければ今回の出力を開く）、何も無ければターミナルへ。</summary>
    private void OpenCommand(string command)
    {
        var outputs = terminalOutputs.Active;
        if (outputs?.Pairs.FirstOrDefault(p => p.Latest.Command == command) is { Latest: not null } pair)
        {
            terminalOutputs.Compare(pair.Previous, pair.Latest);
            return;
        }
        if (outputs?.Latest.FirstOrDefault(o => o.Command == command) is { } output)
        {
            _ = terminalOutputs.OpenInEditorAsync(output);
            return;
        }
        panes.Show(PaneKind.Terminal);
        panes.Focus(PaneKind.Terminal);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LastInputInfo
    {
        public uint cbSize;
        public uint dwTime;
    }

    [DllImport("user32.dll")]
    private static extern bool GetLastInputInfo(ref LastInputInfo info);

    /// <summary>システム全体の最後の入力時刻。<c>dwTime</c> は起動からのミリ秒（49.7日で一周する
    /// 32bit）なので、同じく32bitに切った現在の TickCount との差で経過を求める。</summary>
    private static DateTime? TryGetLastInputUtc()
    {
        var info = new LastInputInfo { cbSize = (uint)Marshal.SizeOf<LastInputInfo>() };
        if (!GetLastInputInfo(ref info))
            return null;
        uint elapsedMs = unchecked((uint)Environment.TickCount - info.dwTime);
        return DateTime.UtcNow - TimeSpan.FromMilliseconds(elapsedMs);
    }
}
