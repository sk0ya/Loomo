using System.Diagnostics;
using System.IO;
using System.Text;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.Core.Safety;
using sk0ya.Loomo.Services;

namespace sk0ya.Loomo.Tests;

/// <summary>エクスプローラーのリポジトリの見せ方（§40.8.1）：見出し行と入れ子のリポジトリの印・境目・「変更のみ」の畳み。</summary>
public sealed class FolderTreeRepositoryTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "loomo-tree-repo", Guid.NewGuid().ToString("N"));

    public FolderTreeRepositoryTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch { }
    }

    [Fact]
    public void 入れ子のリポジトリがあるだけでは外側のリポジトリの変更にならない()
    {
        var outer = Repo("outer", "a.txt");
        Repo(Path.Combine("outer", "vendor", "lib"), "b.txt");

        var tree = GitTreeState.Load(outer, CancellationToken.None);

        Assert.Empty(tree.ChangedFiles);
        Assert.Equal(GitChangeKind.None, tree.GetStatus(Path.Combine(outer, "vendor"), true));
        Assert.Equal(0, tree.Repositories.Single(r => r.Root == outer).ChangedCount);
    }

    [Fact]
    public void 見出し行はフォルダーのリポジトリの印を持ち_入れ子のリポジトリの行にも印が付く() => TestDispatcher.Run(async () =>
    {
        var app = Repo("app", "a.txt");
        var work = Dir("work");
        var api = Repo(Path.Combine("work", "api"), "i.ts");
        Dir(Path.Combine("work", "notes"));
        var (tree, _) = NewTree(app, work);

        await tree.WhenTreeLoadedAsync();

        var appHeader = tree.Nodes.Single(n => n.FullPath == app);
        var workHeader = tree.Nodes.Single(n => n.FullPath == work);
        Assert.Equal(app, appHeader.Repository?.Root);
        Assert.Null(workHeader.Repository);

        workHeader.IsExpanded = true;
        Assert.Equal(api, workHeader.Children.Single(c => c.FullPath == api).Repository?.Root);
        Assert.Null(workHeader.Children.Single(c => c.Name == "notes").Repository);
        Assert.Null(appHeader.Children.Single(c => c.Name == "a.txt").Repository);
    });

    /// <summary>読み込みの途中でフォルダーの監視が鳴ると、前の読み込みは取り消されて次が始まる。待ち口は次の方まで待つ
    /// （取り消された方だけを待つと、まだ印の無い見出しを見る。2026-12-27 に全体の実行で一度落ちた）。</summary>
    [Fact]
    public void 読み込みの途中で読み直しが入っても_新しい読み込みの反映まで待てる() => TestDispatcher.Run(async () =>
    {
        var app = Repo("app", "a.txt");
        var (tree, _) = NewTree(app, Dir("work"));

        var loaded = tree.WhenTreeLoadedAsync();
        tree.RefreshFolderForTest(app);
        await loaded;

        Assert.Equal(app, tree.Nodes.Single(n => n.FullPath == app).Repository?.Root);
    });

    /// <summary>読み直しの間も前の印を持ち続ける（空にすると、監視が鳴るたびに印が一瞬消える。2026-12-28 に全体の実行で落ちた原因）。</summary>
    [Fact]
    public void 読み直しの間も見出しの印は消えない() => TestDispatcher.Run(async () =>
    {
        var app = Repo("app", "a.txt");
        var (tree, _) = NewTree(app, Dir("work"));
        await tree.WhenTreeLoadedAsync();

        tree.RefreshFolderForTest(app);

        Assert.Equal(app, tree.RepositoryChipFor(app, app, isHeader: true)?.Root);
        await tree.WhenTreeLoadedAsync();
    });

    /// <summary>前の読み込みの取り消しに時間がかかっても（git のプロセスを木ごと止める）、待ち口は新しい読み込みまで待つ
    /// （2026-12-28 に全体の実行で 2 度落ちた原因：取り消しが済むまで新しい読み込みが置かれていなかった）。</summary>
    [Fact]
    public void 取り消しに時間がかかっても_新しい読み込みの反映まで待てる() => TestDispatcher.Run(async () =>
    {
        var app = Repo("app", "a.txt");
        var block = true;
        CancellationToken entered = default;
        var (tree, _) = NewTree(app, (root, token) =>
        {
            if (Volatile.Read(ref block))
            {
                // 登録は解かない——解くと取り消しが済むまで待ってしまい、隙が開かない。
                token.Register(() => Thread.Sleep(400));
                entered = token;
                token.WaitHandle.WaitOne();
                token.ThrowIfCancellationRequested();
            }
            return GitRepositoryFileState.Load(root, token);
        }, Dir("work"));
        // フォルダーを足す前の読み込みは取り消し済み。足した後の読み込みが git を待つところまで進める。
        for (var i = 0; i < 1000 && (!entered.CanBeCanceled || entered.IsCancellationRequested); i++)
            await Task.Delay(10);   // UI スレッドを塞がずに待つ（塞ぐと読み込みが始まらない）
        Assert.True(entered.CanBeCanceled && !entered.IsCancellationRequested);

        var loaded = tree.WhenTreeLoadedAsync();
        Volatile.Write(ref block, false);
        tree.RefreshFolderForTest(app);
        await loaded;

        Assert.Equal(app, tree.Nodes.Single(n => n.FullPath == app).Repository?.Root);
    });

    [Fact]
    public void 変更のみでは変更の無いリポジトリの見出しを畳む() => TestDispatcher.Run(async () =>
    {
        var dirty = Repo("dirty", "a.txt");
        File.WriteAllText(Path.Combine(dirty, "a.txt"), "changed");
        var clean = Repo("clean", "b.txt");
        var (tree, _) = NewTree(dirty, clean);
        tree.ShowChangedOnly = true;

        await tree.WhenTreeLoadedAsync();

        Assert.True(tree.Nodes.Single(n => n.FullPath == dirty).IsExpanded);
        Assert.False(tree.Nodes.Single(n => n.FullPath == clean).IsExpanded);
    });

    /// <summary>開いているフォルダーの無視対象は、裏の読み込みで調べ終えておく。反映のたびに UI スレッドで git を待つと、
    /// 開いているフォルダーの数だけ画面が止まる（2026-12-30 の記録で 1 回 0.2〜0.4 秒）。</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void 読み直しの反映でUIスレッドはgitを待たない(bool multiRoot) => TestDispatcher.Run(async () =>
    {
        var app = Repo("app", "a.txt");
        File.WriteAllText(Path.Combine(app, ".gitignore"), "*.log\n");
        foreach (var folder in new[] { "one", "two" })
        {
            Directory.CreateDirectory(Path.Combine(app, folder));
            File.WriteAllText(Path.Combine(app, folder, "keep.txt"), "");
            File.WriteAllText(Path.Combine(app, folder, "skip.log"), "");
        }
        var (tree, _) = multiRoot ? NewTree(app, Dir("work")) : NewTree(app);
        await tree.WhenTreeLoadedAsync();
        IEnumerable<FileNodeViewModel> Top() => multiRoot ? tree.Nodes.Single(n => n.FullPath == app).Children : tree.Nodes;
        FileNodeViewModel Folder(string name) => Top().Single(n => n.Name == name);
        Folder("one").IsExpanded = true;
        Folder("two").IsExpanded = true;
        File.WriteAllText(Path.Combine(app, "one", "new.txt"), "");
        File.WriteAllText(Path.Combine(app, "one", "new.log"), "");

        var before = GitProcess.RunsOnThisThread;
        Assert.True(before > 0);   // 開いた操作そのものは UI スレッドで調べる＝数え方が効いている
        tree.RefreshCommand.Execute(null);
        await tree.WhenTreeLoadedAsync();

        Assert.Equal(before, GitProcess.RunsOnThisThread);
        Assert.Equal(["keep.txt", "new.txt"], Folder("one").Children.Select(n => n.Name));
        Assert.Equal(["keep.txt"], Folder("two").Children.Select(n => n.Name));
    });

    private (FolderTreeViewModel Tree, WorkspaceService Workspace) NewTree(string primary, params string[] more)
        => NewTree(primary, GitRepositoryFileState.Load, more);

    private (FolderTreeViewModel Tree, WorkspaceService Workspace) NewTree(
        string primary, Func<string, CancellationToken, GitRepositoryFileState> loader, params string[] more)
    {
        var workspace = new WorkspaceService();
        var catalog = new GitRepositoryCatalog(workspace);
        var git = new GitService(workspace, null, catalog);
        var status = new GitWorkspaceStatus(catalog, workspace, loader);
        var chips = new GitRepositoryChips(status, null, action => action());
        var tree = new FolderTreeViewModel(workspace,
            new FolderTreeCommandHandler(workspace, new FileOperationHistory()),
            new FolderTreeQuery(gitStatus: status), gitService: git, repositoryChips: chips);
        workspace.OpenFolder(primary);
        tree.LoadRoot(primary);
        foreach (var folder in more)
            workspace.AddFolder(folder);
        return (tree, workspace);
    }

    private string Dir(string relative)
    {
        var full = Path.Combine(_root, relative);
        Directory.CreateDirectory(full);
        return full;
    }

    private string Repo(string relative, string file)
    {
        var full = Dir(relative);
        Git(full, "init");
        Git(full, "config", "user.email", "loomo@example.test");
        Git(full, "config", "user.name", "Loomo Tests");
        File.WriteAllText(Path.Combine(full, file), "original");
        Git(full, "add", file);
        Git(full, "commit", "-m", "initial");
        return full;
    }

    private static void Git(string directory, params string[] args)
    {
        var info = new ProcessStartInfo("git") { WorkingDirectory = directory, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true, StandardErrorEncoding = Encoding.UTF8 };
        foreach (var arg in args) info.ArgumentList.Add(arg);
        using var process = Process.Start(info)!;
        var error = process.StandardError.ReadToEndAsync();
        process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        Assert.True(process.ExitCode == 0, error.Result);
    }
}
