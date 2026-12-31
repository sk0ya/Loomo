using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace sk0ya.Loomo.Services;

/// <summary>
/// 選んでいるリポジトリの状態を git status で見比べ、変化を通知する。間隔は2つ（§40.6.2）：
/// <list type="bullet">
/// <item><b>Git の画面が出ている間</b>（<see cref="TrackLiveChanges"/>）は 1.5 秒ごと。</item>
/// <item><b>それ以外</b>（<see cref="TrackInBackground"/>）は 30 秒ごとの安全網だけ。変化は .git の監視が
/// <see cref="CheckNow"/> で知らせてくる。</item>
/// </list>
/// </summary>
public sealed class GitRepositoryMonitor
{
    private static readonly TimeSpan DefaultLiveInterval = TimeSpan.FromMilliseconds(1500);
    private static readonly TimeSpan DefaultBackgroundInterval = TimeSpan.FromSeconds(30);

    /// <summary>更新時刻を見に行く変更ファイル数の上限。巨大なチェックアウト直後などに
    /// 1.5秒ごとに数千回 stat しないための頭打ち（そこまで変更が多ければ一覧の方が先に動く）。</summary>
    private const int MaxStampedFiles = 1000;
    private readonly GitRootState _rootState;
    private readonly GitCommandRunner _runner;
    private readonly TimeSpan _liveInterval;
    private readonly TimeSpan _backgroundInterval;
    private readonly SemaphoreSlim _pollGate = new(1, 1);
    private readonly object _scheduleGate = new();
    private Timer? _pollTimer;
    private int _liveTrackers;
    private int _backgroundTrackers;
    private int _checkRequested;
    private string? _lastSignature;

    public GitRepositoryMonitor(GitRootState rootState, GitCommandRunner runner)
        : this(rootState, runner, DefaultLiveInterval, DefaultBackgroundInterval)
    {
    }

    internal GitRepositoryMonitor(GitRootState rootState, GitCommandRunner runner, TimeSpan liveInterval, TimeSpan backgroundInterval)
    {
        _rootState = rootState;
        _runner = runner;
        _liveInterval = liveInterval;
        _backgroundInterval = backgroundInterval;
        rootState.Changed += (_, _) =>
        {
            _lastSignature = null;
            // 比べる元を早めに取り直す。安全網の間隔まで待つと、その間の変化は比べる元が無くて知らせられない。
            lock (_scheduleGate)
                Schedule(_liveInterval);
            RepositoryChanged?.Invoke(this, EventArgs.Empty);
        };
    }

    public event EventHandler? RepositoryChanged;

    /// <summary>Git の画面が出ている間の短い間隔の確認。画面が隠れたら破棄する。</summary>
    public IDisposable TrackLiveChanges() => Track(live: true);

    /// <summary>画面が出ていない間も続ける、長い間隔の確認（監視の取りこぼしへの備え）。</summary>
    public IDisposable TrackInBackground() => Track(live: false);

    /// <summary>いますぐ 1 回見比べる（.git の監視が変化を拾ったとき）。確認の最中なら、終わったあとにもう 1 回見る。
    /// だれも見張りを頼んでいなければ何もしない。</summary>
    public void CheckNow()
    {
        lock (_scheduleGate)
        {
            if (_liveTrackers + _backgroundTrackers == 0) return;
        }
        Interlocked.Exchange(ref _checkRequested, 1);
        _ = PollAsync(due: false);
    }

    /// <summary>比べる元の状態を取り終えたか（テスト用）。</summary>
    internal bool HasBaseline => Volatile.Read(ref _lastSignature) is not null;

    /// <summary>見比べている最中か（テスト用）。</summary>
    internal bool IsChecking => _pollGate.CurrentCount == 0;

    private IDisposable Track(bool live)
    {
        lock (_scheduleGate)
        {
            if (_liveTrackers + _backgroundTrackers == 0)
            {
                _lastSignature = null;
                if (live) _liveTrackers++; else _backgroundTrackers++;
                Schedule(_liveInterval);
            }
            else if (live)
            {
                // 画面が出た：隠れていた間の変化にすぐ気づくよう、最後に見た状態と 1 回見比べてから短い間隔に入る。
                if (++_liveTrackers == 1) Schedule(TimeSpan.Zero);
            }
            else
            {
                _backgroundTrackers++;
            }
        }
        return new Tracker(this, live);
    }

    private void Release(bool live)
    {
        lock (_scheduleGate)
        {
            if (live)
            {
                if (--_liveTrackers == 0) Schedule(_backgroundInterval);
            }
            else if (--_backgroundTrackers == 0 && _liveTrackers == 0)
            {
                Schedule(Timeout.InfiniteTimeSpan);
            }
        }
    }

    /// <summary>次の確認までを <paramref name="due"/> にし、以後はいまの見張りに応じた間隔で回す（_scheduleGate の中で呼ぶ）。</summary>
    private void Schedule(TimeSpan due)
    {
        if (_liveTrackers + _backgroundTrackers == 0)
        {
            _pollTimer?.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            return;
        }
        _pollTimer ??= new Timer(_ => _ = PollAsync(due: true));
        _pollTimer.Change(due, _liveTrackers > 0 ? _liveInterval : _backgroundInterval);
    }

    /// <param name="due">時間が来たので見る。前の確認がまだ終わっていなければ、この回は飛ばす（遅いリポジトリで積み上げない）。</param>
    private async Task PollAsync(bool due)
    {
        do
        {
            if (!_pollGate.Wait(0)) return;
            try
            {
                if (Interlocked.Exchange(ref _checkRequested, 0) == 1) due = true;
                if (due) await PollOnceAsync().ConfigureAwait(false);
                due = false;
            }
            finally
            {
                _pollGate.Release();
            }
        }
        while (Volatile.Read(ref _checkRequested) == 1);
    }

    private async Task PollOnceAsync()
    {
        var root = _rootState.CurrentRoot;
        if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) return;
        var result = await _runner.RunAsync(
            "--no-optional-locks", "status", "--porcelain=v2", "--branch", "--untracked-files=all").ConfigureAwait(false);
        if (!result.Success) return;
        var signature = result.Output + BuildWorkingTreeStamp(root, result.Output);
        var previous = _lastSignature;
        _lastSignature = signature;
        if (previous is not null
            && !string.Equals(previous, signature, StringComparison.Ordinal))
            RepositoryChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// 作業ツリーの<b>内容だけ</b>の変化を署名に混ぜる。<c>git status --porcelain=v2</c> の行が持つのは
    /// HEAD と index の object id だけで、作業ツリーの内容は入らない——すでに <c>1 .M</c> と出ている
    /// ファイルがもう一度書き換わっても出力は1バイトも変わらず、ポーリングは「無変化」と判断してしまう。
    /// 見ている差分がその編集の前のまま固まるので（Diff ペインは <see cref="RepositoryChanged"/> でしか
    /// 読み直さない）、変更ファイルのサイズと更新時刻を足して見分ける。
    /// 読めないもの（消えた・権限が無い・引用符付きのパス）は印を付けない＝無変化として扱う。
    /// </summary>
    internal static string BuildWorkingTreeStamp(string root, string statusOutput)
    {
        var snapshot = GitStatusParser.Parse(statusOutput);
        var builder = new StringBuilder();
        var stamped = 0;
        foreach (var path in Paths(snapshot))
        {
            if (stamped++ >= MaxStampedFiles) break;
            builder.Append('\n').Append(path).Append('|');
            try
            {
                var info = new FileInfo(Path.Combine(root, path));
                if (info.Exists)
                    builder.Append(info.Length).Append('|').Append(info.LastWriteTimeUtc.Ticks);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                           or ArgumentException or NotSupportedException)
            {
            }
        }
        return builder.ToString();
    }

    /// <summary>変更ファイルのパス（重複を除く）。ステージ済みも見るのは、同じファイルが
    /// ステージと作業ツリーの両方に出ていても印は1つでよいから。</summary>
    private static IEnumerable<string> Paths(GitStatusSnapshot snapshot)
        => snapshot.Unstaged.Concat(snapshot.Staged)
            .Select(entry => entry.Path)
            .Distinct(StringComparer.Ordinal);

    private sealed class Tracker(GitRepositoryMonitor owner, bool live) : IDisposable
    {
        private GitRepositoryMonitor? _owner = owner;
        public void Dispose() => Interlocked.Exchange(ref _owner, null)?.Release(live);
    }
}
