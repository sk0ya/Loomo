using System.Collections.Generic;
using System.IO;
using System.Linq;
using sk0ya.Loomo.Services;

namespace sk0ya.Loomo.Tests;

/// <summary>
/// ファイル名に <c>[</c> <c>]</c> <c>*</c> があっても、選んだファイルだけを書き換えることを実リポジトリで確かめる。
/// git はパスを glob としても読むので、<c>--literal-pathspecs</c> を付けないと <c>a[1].txt</c> の破棄が
/// <c>a1.txt</c> の変更まで捨て、未追跡の <c>u[1].txt</c> の削除が <c>u1.txt</c> まで消す。
/// </summary>
public sealed class GitLiteralPathspecTests : IAsyncLifetime
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "loomo-git-literal-pathspec-tests", Guid.NewGuid().ToString("N"));
    private GitService _git = null!;

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(_root);
        var workspace = new FakeWorkspaceService();
        workspace.OpenFolder(_root);
        _git = new GitService(workspace);
        await MustRunAsync("init");
        await MustRunAsync("config", "user.name", "Loomo Test");
        await MustRunAsync("config", "user.email", "loomo@example.invalid");
        await MustRunAsync("config", "core.autocrlf", "false");
        Write("a[1].txt", "base\n");
        Write("a1.txt", "base\n");
        await MustRunAsync("add", "-A");
        await MustRunAsync("commit", "-m", "base");
    }

    public Task DisposeAsync()
    {
        try { Directory.Delete(_root, recursive: true); } catch { /* Git がファイルを解放するまでの競合は無視 */ }
        return Task.CompletedTask;
    }

    [Fact]
    public async Task 角括弧の名前を破棄しても似た名前の変更は残る()
    {
        Write("a[1].txt", "changed\n");
        Write("a1.txt", "changed\n");

        var result = await _git.Commits.DiscardAsync(Tracked("a[1].txt"));

        Assert.True(result.Success, result.Error);
        Assert.Equal("base\n", Read("a[1].txt"));
        Assert.Equal("changed\n", Read("a1.txt"));
    }

    [Fact]
    public async Task 未追跡の角括弧の名前を消しても似た名前のファイルは残る()
    {
        Write("u[1].txt", "new\n");
        Write("u1.txt", "new\n");

        var result = await _git.Commits.DiscardAsync(new[] { Untracked("u[1].txt") });

        Assert.True(result.Success, result.Error);
        Assert.False(File.Exists(Full("u[1].txt")));
        Assert.True(File.Exists(Full("u1.txt")));
    }

    [Fact]
    public async Task 角括弧の名前だけをステージしアンステージできる()
    {
        Write("a[1].txt", "changed\n");
        Write("a1.txt", "changed\n");

        Assert.True((await _git.Commits.StageAsync("a[1].txt")).Success);
        Assert.Equal(["a[1].txt"], await StagedAsync());

        Assert.True((await _git.Commits.StageAsync(new[] { "a1.txt" })).Success);
        Assert.True((await _git.Commits.UnstageAsync("a[1].txt")).Success);
        Assert.Equal(["a1.txt"], await StagedAsync());
    }

    [Fact]
    public async Task 文字の範囲に読める名前をステージしても範囲に当たるファイルはステージされない()
    {
        // * と ? は Windows のファイル名に使えないので、使える [ab] で glob の読み方を試す（glob なら ba.txt・bb.txt にも当たる）。
        Write("b[ab].txt", "new\n");
        Write("ba.txt", "new\n");
        Write("bb.txt", "new\n");

        Assert.True((await _git.Commits.StageAsync(new[] { "b[ab].txt" })).Success);

        Assert.Equal(["b[ab].txt"], await StagedAsync());
    }

    [Fact]
    public async Task コミットから角括弧の名前だけを外せる()
    {
        Write("a[1].txt", "second\n");
        Write("a1.txt", "second\n");
        Write("other.txt", "second\n");
        await MustRunAsync("add", "-A");
        await MustRunAsync("commit", "-m", "second");

        var result = await _git.Rebases.UncommitPathsAsync("HEAD", new[] { "a[1].txt" });

        Assert.True(result.Success, result.Error);
        var stillCommitted = (await MustRunAsync("show", "--name-only", "--format=", "HEAD")).Output
            .Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => line.Trim()).ToArray();
        Assert.DoesNotContain("a[1].txt", stillCommitted);
        Assert.Contains("a1.txt", stillCommitted);
    }

    private static GitChangeEntry Tracked(string path) => new(path, null, ' ', 'M', false, false);
    private static GitChangeEntry Untracked(string path) => new(path, null, '?', '?', true, false);

    private async Task<string[]> StagedAsync()
        => (await MustRunAsync("-c", "core.quotepath=false", "diff", "--cached", "--name-only")).Output
            .Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => line.Trim()).Order(StringComparer.Ordinal).ToArray();

    private string Full(string name) => Path.Combine(_root, name);
    private void Write(string name, string text) => File.WriteAllText(Full(name), text);
    private string Read(string name) => File.ReadAllText(Full(name)).Replace("\r\n", "\n");

    private async Task<GitCommandResult> MustRunAsync(params string[] args)
    {
        var result = await _git.RunAsync(args);
        Assert.True(result.Success, result.Error);
        return result;
    }
}
