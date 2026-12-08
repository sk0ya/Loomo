using System.Diagnostics;
using System.IO;
using System.Windows.Threading;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.Services;

namespace sk0ya.Loomo.Tests;

/// <summary>差分の一覧の読み直し：並ぶファイルが同じで増減の行数だけ変わったら、ツリーを作り直さずに行の中身だけ替える
/// （Claude が書き足している最中に一覧が丸ごと出直してチカチカしない）。</summary>
public sealed class DiffRefreshInPlaceTests : IDisposable
{
    private readonly string _repo = Path.Combine(Path.GetTempPath(), "loomo-diffinplace-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try
        {
            foreach (var f in Directory.EnumerateFiles(_repo, "*", SearchOption.AllDirectories))
                File.SetAttributes(f, FileAttributes.Normal);
            Directory.Delete(_repo, recursive: true);
        }
        catch { /* 後始末の失敗は無視 */ }
    }

    [Fact]
    public void 行数だけ変わった読み直しはツリーと行をそのままに項目だけ替え_ファイルが増えたら組み直す() => RunSta(() =>
    {
        Directory.CreateDirectory(Path.Combine(_repo, "src"));
        Git("init", "-q");
        Git("config", "core.autocrlf", "false");
        File.WriteAllText(Path.Combine(_repo, "src", "a.txt"), "1\n2\n3\n");
        File.WriteAllText(Path.Combine(_repo, "b.txt"), "x\n");
        Git("add", "-A");
        Git("-c", "user.name=t", "-c", "user.email=t@t", "commit", "-q", "-m", "init");
        File.WriteAllText(Path.Combine(_repo, "src", "a.txt"), "1\ntwo\n3\n");
        File.WriteAllText(Path.Combine(_repo, "b.txt"), "y\n");

        var workspace = new FakeWorkspaceService(_repo);
        var git = new GitService(workspace);
        var vm = new DiffSessionViewModel(git, new FakeEditorService(), workspace, new DiffFileGateway(),
            new DiffSessionQuery(git), new DiffSessionCommandHandler(git), new LoomoSettings(),
            new GitCompareBaseViewModel(git), new DiffViewedStore(Path.Combine(_repo, "viewed.json")));
        var entry = new GitChangeEntry("src/a.txt", null, ' ', 'M', IsUntracked: false, IsConflicted: false);
        Run(vm.ShowWorkingTreeFileAsync(entry));
        Assert.Equal(2, vm.Files.Count);
        var tree = vm.FileTree;
        var node = DiffFileTreeNode.Leaves(tree).Single(n => n.File!.DisplayPath == "src/a.txt");
        var before = node.File!;
        Assert.Same(before, vm.SelectedFile);

        // 書き足した：並ぶファイルは同じ・行数だけ変わる。
        File.WriteAllText(Path.Combine(_repo, "src", "a.txt"), "1\ntwo\n3\nfour\nfive\n");
        git.InvalidateReadCache();
        Run(vm.ShowWorkingTreeFileAsync(entry));

        Assert.Same(tree, vm.FileTree);   // ツリーは作り直さない
        Assert.Same(node, DiffFileTreeNode.Leaves(vm.FileTree).Single(n => n.File!.DisplayPath == "src/a.txt"));
        Assert.NotSame(before, node.File);
        Assert.NotEqual(before.Stats, node.File!.Stats);
        Assert.Same(node.File, vm.SelectedFile);   // 選んでいたファイルは新しい項目へ
        Assert.Contains(node.File, vm.Files);

        // ファイルが増えた：組み直す。
        File.WriteAllText(Path.Combine(_repo, "c.txt"), "new\n");
        Git("add", "c.txt");
        git.InvalidateReadCache();
        Run(vm.ShowWorkingTreeFileAsync(entry));
        Assert.Equal(3, vm.Files.Count);
        Assert.NotSame(tree, vm.FileTree);
    });

    private static void Run(Task task)
    {
        var deadline = DateTime.UtcNow.AddSeconds(20);
        while (!task.IsCompleted)
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException("読み直しが終わらない");
            var frame = new DispatcherFrame();
            _ = Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() => frame.Continue = false));
            Dispatcher.PushFrame(frame);
            Thread.Sleep(10);
        }
        task.GetAwaiter().GetResult();
    }

    private void Git(params string[] args)
    {
        var psi = new ProcessStartInfo("git") { WorkingDirectory = _repo, RedirectStandardOutput = true, UseShellExecute = false };
        foreach (var arg in args) psi.ArgumentList.Add(arg);
        using var process = Process.Start(psi)!;
        process.StandardOutput.ReadToEnd();
        process.WaitForExit();
    }

    private static void RunSta(Action action)
    {
        Exception? exception = null;
        var thread = new Thread(() =>
        {
            try { action(); }
            catch (Exception ex) { exception = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (exception is not null)
            throw exception;
    }
}
