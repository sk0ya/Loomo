using System.Diagnostics;
using System.IO;
using System.Text;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.Core.Safety;
using sk0ya.Loomo.Services;

namespace sk0ya.Loomo.Tests;

/// <summary>ファイル一覧のリポジトリの見せ方（§40.8.2）と、.gitignore の書き先（§40.8.1）。</summary>
public sealed class FilesRepositoryTests : IDisposable
{
    /// <summary>作った ViewModel（フォルダーを見張っている）。一時フォルダーを消す前に捨てる——残すと消した後に監視が発火し、
    /// 共有の UI スレッドで別スレッドの一覧を書き換えてテストホストごと落とす。</summary>
    private readonly List<IDisposable> _created = new();

    private readonly string _root = Path.Combine(Path.GetTempPath(), "loomo-files-repo", Guid.NewGuid().ToString("N"));
    private readonly string _work;
    private readonly string _api;
    private readonly string _web;
    private readonly WorkspaceService _workspace = new();
    private readonly GitRepositoryCatalog _catalog;
    private readonly GitWorkspaceStatus _status;
    private readonly GitRepositoryChips _chips;
    private readonly FolderTreeViewModel _tree;

    public FilesRepositoryTests()
    {
        _work = Path.Combine(_root, "work");
        Directory.CreateDirectory(Path.Combine(_work, "notes"));
        _api = Repo(Path.Combine("work", "api"), "a.txt");
        _web = Repo(Path.Combine("work", "web"), "w.txt");
        File.WriteAllText(Path.Combine(_api, "a.txt"), "changed");
        _workspace.OpenFolder(_work);
        _catalog = new GitRepositoryCatalog(_workspace);
        _status = new GitWorkspaceStatus(_catalog, _workspace);
        _chips = new GitRepositoryChips(_status, null, action => action());
        _tree = new FolderTreeViewModel(_workspace,
            new FolderTreeCommandHandler(_workspace, new FileOperationHistory()),
            new FolderTreeQuery(gitStatus: _status), repositoryChips: _chips);
        _tree.LoadRoot(_work);
    }

    public void Dispose()
    {
        foreach (var created in _created) created.Dispose();
        _status.Dispose();
        try { Directory.Delete(_root, recursive: true); } catch { }
    }

    [Fact]
    public void ツリーを経由せずに_変更の印とリポジトリの根の行の印を出す() => TestDispatcher.Run(async () =>
    {
        var column = NewColumn();
        await column.NavigateAsync(_work);

        await Until(() => Entry(column, "api").Repository is not null);
        Assert.Equal(_api, Entry(column, "api").Repository!.Root);
        Assert.Equal(_web, Entry(column, "web").Repository!.Root);
        Assert.Null(Entry(column, "notes").Repository);
        Assert.Equal(GitChangeKind.DirectoryChanged, Entry(column, "api").GitStatus);

        await column.NavigateAsync(_api);
        await Until(() => Entry(column, "a.txt").GitStatus == GitChangeKind.Modified);
        Assert.Equal(_api, column.Breadcrumbs.Last().Repository?.Root);
    });

    [Fact]
    public async Task gitignore_は属するリポジトリの根に書き_入れ子のリポジトリ自身は外側に書く()
    {
        Directory.CreateDirectory(Path.Combine(_api, "out"));
        await _tree.WhenTreeLoadedAsync();
        await Until(() => _tree.CanAddToGitignore(Path.Combine(_api, "out")));   // メニューと同じく、Git の状態がそろってから

        _tree.AddToGitignore(new FileItem(Path.Combine(_api, "out"), IsDirectory: true));

        Assert.True(File.Exists(Path.Combine(_api, ".gitignore")));
        Assert.Contains("out/", File.ReadAllText(Path.Combine(_api, ".gitignore")));
        Assert.False(File.Exists(Path.Combine(_work, ".gitignore"))); // 以前はどのリポジトリでもない work に書いていた
        Assert.False(_tree.CanAddToGitignore(_api)); // 外側にリポジトリが無ければ入れ子の根は対象外
    }

    private FilesColumnViewModel NewColumn()
        => new(_workspace, FolderTreeCommandHandler.Unconfined(_workspace, new FileOperationHistory()), _tree, gitStatus: _status, repositoryChips: _chips);

    private static FileEntryViewModel Entry(FilesColumnViewModel column, string name)
        => column.Entries.Single(e => e.Name == name);

    private static async Task Until(Func<bool> condition)
    {
        var watch = Stopwatch.StartNew();
        while (!condition())
        {
            if (watch.Elapsed > TimeSpan.FromSeconds(10))
                Assert.Fail("時間内に条件が満たされなかった");
            await Task.Delay(50);
        }
    }

    private string Repo(string relative, string file)
    {
        var full = Path.Combine(_root, relative);
        Directory.CreateDirectory(full);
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
