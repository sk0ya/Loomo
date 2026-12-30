using System.Diagnostics;
using System.IO;
using System.Windows;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.Services;

namespace sk0ya.Loomo.Tests;

/// <summary>git の変化で始まるツリーの読み直しが、ツリーを作った UI スレッドの上で走ること。
/// <see cref="Application.Current"/> のスレッドへ送ると、テストではそれが並行して走る別のテストのもので、先に畳まれると
/// 読み込みの続きが消え、待っている側が永久に終わらない（2026-12-30 に全体の実行が 10 分以上止まった）。</summary>
[Collection(WpfViewTests.Name)]
public sealed class FolderTreeOwnerThreadTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "loomo-tree-owner", Guid.NewGuid().ToString("N"));

    public FolderTreeOwnerThreadTests(WpfViewHost host)
    {
        // 別のスレッドの Application が居る状況を作る（host はコレクション共有）。
        host.Run(() => Assert.NotNull(Application.Current));
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch { }
    }

    [Fact]
    public void gitの変化による読み直しは_ツリーを作ったスレッドで走る() => TestDispatcher.Run(async () =>
    {
        Git("init");
        Git("-c", "user.name=t", "-c", "user.email=t@example.test", "commit", "--allow-empty", "-m", "initial");
        var workspace = new WorkspaceService();
        var catalog = new GitRepositoryCatalog(workspace);
        using var status = new GitWorkspaceStatus(catalog, workspace);
        var tree = new FolderTreeViewModel(workspace,
            new FolderTreeCommandHandler(workspace, new FileOperationHistory()), new FolderTreeQuery(gitStatus: status));
        tree.LoadRoot(_root);
        await tree.WhenTreeLoadedAsync();

        var owner = Environment.CurrentManagedThreadId;
        var refreshed = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        tree.GitStatusChanged += (_, _) => refreshed.TrySetResult(Environment.CurrentManagedThreadId);
        Git("-c", "user.name=t", "-c", "user.email=t@example.test", "commit", "--allow-empty", "-m", "second");

        Assert.Equal(owner, await refreshed.Task.WaitAsync(TimeSpan.FromSeconds(20)));
        await tree.WhenTreeLoadedAsync();
    });

    private void Git(params string[] args)
    {
        var info = new ProcessStartInfo("git") { WorkingDirectory = _root, UseShellExecute = false, CreateNoWindow = true };
        foreach (var arg in args) info.ArgumentList.Add(arg);
        using var process = Process.Start(info)!;
        process.WaitForExit();
        Assert.Equal(0, process.ExitCode);
    }
}
