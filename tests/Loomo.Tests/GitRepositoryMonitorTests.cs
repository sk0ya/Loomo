using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using sk0ya.Loomo.Services;
using Xunit;

namespace sk0ya.Loomo.Tests;

/// <summary>リポジトリの変化の見張り（§40.6.2）：画面が出ていない間は自分から見に行かず、知らせと表示の瞬間に気づく。</summary>
public sealed class GitRepositoryMonitorTests : IDisposable
{
    private static readonly TimeSpan Never = TimeSpan.FromHours(1);
    private readonly string _repo = Path.Combine(Path.GetTempPath(), "loomo-gitmonitor-" + Guid.NewGuid().ToString("N"));
    private readonly GitRepositoryMonitor _monitor;
    private int _changes;

    public GitRepositoryMonitorTests()
    {
        Directory.CreateDirectory(_repo);
        Git("init", "-q");
        File.WriteAllText(FilePath, "1\n");
        Git("add", "a.txt");
        Git("-c", "user.name=t", "-c", "user.email=t@t", "commit", "-q", "-m", "init");
        var root = new GitRootState(_repo);
        _monitor = new GitRepositoryMonitor(root, new GitCommandRunner(root), TimeSpan.FromMilliseconds(50), Never);
        _monitor.RepositoryChanged += (_, _) => Interlocked.Increment(ref _changes);
    }

    private string FilePath => Path.Combine(_repo, "a.txt");

    [Fact]
    public async Task InBackground_DoesNotLookByItself_ButNoticesWhenTold()
    {
        using var background = _monitor.TrackInBackground();
        await UntilAsync(() => _monitor.HasBaseline, "比べる元を取る");
        File.WriteAllText(FilePath, "1\n2\n");
        await Task.Delay(500);
        Assert.Equal(0, _changes);

        _monitor.CheckNow();
        await UntilAsync(() => _changes == 1, "知らせで気づく");

        _monitor.CheckNow();   // 変わっていなければ鳴らさない
        await Task.Delay(500);
        Assert.Equal(1, _changes);
    }

    [Fact]
    public async Task ShowingAScreen_NoticesWhatChangedWhileHidden_AndHidingStopsLooking()
    {
        using var background = _monitor.TrackInBackground();
        await UntilAsync(() => _monitor.HasBaseline, "比べる元を取る");
        File.WriteAllText(FilePath, "1\n2\n");

        var live = _monitor.TrackLiveChanges();
        await UntilAsync(() => _changes == 1, "出した瞬間に気づく");
        File.WriteAllText(FilePath, "1\n2\n3\n");
        await UntilAsync(() => _changes == 2, "出ている間は自分で気づく");

        live.Dispose();
        live.Dispose();   // 二度閉じても数を崩さない
        await Task.Delay(500);   // 走りかけの確認が終わるまで
        await UntilAsync(() => !_monitor.IsChecking, "走りかけの確認が終わる");   // 混んでいると git が 0.5 秒で返らない
        File.WriteAllText(FilePath, "1\n2\n3\n4\n");
        await Task.Delay(500);
        Assert.Equal(2, _changes);
    }

    [Fact]
    public async Task WithoutTrackers_CheckNowDoesNothing()
    {
        _monitor.CheckNow();
        await Task.Delay(300);
        Assert.False(_monitor.HasBaseline);
    }

    [Fact]
    public async Task ManyChecksAtOnce_StillSeeTheLastChange()
    {
        using var background = _monitor.TrackInBackground();
        await UntilAsync(() => _monitor.HasBaseline, "比べる元を取る");
        for (var i = 0; i < 20; i++)
            _monitor.CheckNow();
        File.WriteAllText(FilePath, "last\n");
        _monitor.CheckNow();   // 前の確認の最中でも捨てない
        await UntilAsync(() => _changes >= 1, "最後の変化に気づく");
    }

    private static async Task UntilAsync(Func<bool> condition, string what)
    {
        var clock = Stopwatch.StartNew();
        while (!condition())
        {
            if (clock.Elapsed > TimeSpan.FromSeconds(20)) throw new TimeoutException($"時間切れ：{what}");
            await Task.Delay(20);
        }
    }

    private void Git(params string[] args)
    {
        var info = new ProcessStartInfo("git") { WorkingDirectory = _repo, UseShellExecute = false, CreateNoWindow = true };
        foreach (var arg in args) info.ArgumentList.Add(arg);
        using var process = Process.Start(info)!;
        process.WaitForExit();
        Assert.Equal(0, process.ExitCode);
    }

    public void Dispose()
    {
        try
        {
            foreach (var file in Directory.EnumerateFiles(_repo, "*", SearchOption.AllDirectories))
                File.SetAttributes(file, FileAttributes.Normal);
            Directory.Delete(_repo, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
