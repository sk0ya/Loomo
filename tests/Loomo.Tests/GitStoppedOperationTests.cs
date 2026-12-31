using System.IO;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.Services;

namespace sk0ya.Loomo.Tests;

/// <summary>git が止めた操作を見分けて、その操作の続行・飛ばし・中止を走らせる（実 git）。
/// am はリベースと同じ <c>rebase-apply/</c> を使い、スカッシュマージは <c>MERGE_HEAD</c> を作らない——どちらも前は見分けられなかった。</summary>
public sealed class GitStoppedOperationTests : IAsyncLifetime
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "loomo-git-stopped-tests", Guid.NewGuid().ToString("N"));
    private GitService _git = null!;
    private GitSessionCommandHandler _handler = null!;

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(_root);
        var workspace = new FakeWorkspaceService();
        workspace.OpenFolder(_root);
        _git = new GitService(workspace);
        _handler = new GitSessionCommandHandler(_git);
        await MustRunAsync("init", "-b", "main");
        await MustRunAsync("config", "user.name", "Loomo Test");
        await MustRunAsync("config", "user.email", "loomo@example.invalid");
        await CommitAsync("x.txt", "base\n", "base");
    }

    public Task DisposeAsync()
    {
        try { Directory.Delete(_root, recursive: true); } catch { /* Git がファイルを解放するまでの競合は無視 */ }
        return Task.CompletedTask;
    }

    [Fact]
    public async Task 止まったgit_amはリベースではなくamとして見え_amで中止できる()
    {
        await MustRunAsync("switch", "-c", "topic");
        await CommitAsync("x.txt", "topic\n", "topic");
        var patch = (await MustRunAsync("format-patch", "-1", "--stdout")).Output;
        var patchPath = Path.Combine(_root, "..", Guid.NewGuid().ToString("N") + ".patch");
        await File.WriteAllTextAsync(patchPath, patch);
        await MustRunAsync("switch", "main");
        await CommitAsync("x.txt", "main\n", "main");

        Assert.False((await _git.RunAsync("am", "-3", patchPath)).Success);

        var status = await _git.GetStatusAsync();
        Assert.Equal(GitStoppedOperation.ApplyMailbox, status.Operation);
        Assert.False(status.RebaseInProgress);
        Assert.True(GitStoppedOperations.CanSkip(status.Operation));
        Assert.Contains("git am", GitStoppedOperationText.Label(status.Operation));

        var result = await _handler.AbortAsync(status);
        Assert.True(result?.Success, result?.Error);
        Assert.Equal(GitStoppedOperation.None, (await _git.GetStatusAsync()).Operation);
        File.Delete(patchPath);
    }

    [Fact]
    public async Task 止まったリバートは帯に出て_飛ばすと終わる()
    {
        var middle = await CommitAsync("x.txt", "middle\n", "middle");
        await CommitAsync("x.txt", "last\n", "last");

        Assert.False((await _git.MutateAsync("revert", "--no-edit", middle)).Success);

        var status = await _git.GetStatusAsync();
        Assert.Equal(GitStoppedOperation.Revert, status.Operation);
        Assert.True(status.OperationInProgress);

        var result = await _handler.SkipAsync(status);
        Assert.True(result?.Success, result?.Error);
        Assert.Equal(GitStoppedOperation.None, (await _git.GetStatusAsync()).Operation);
        Assert.Equal("last\n", (await File.ReadAllTextAsync(Path.Combine(_root, "x.txt"))).Replace("\r\n", "\n"));
    }

    [Fact]
    public async Task 衝突したスカッシュマージは帯に出て_中止すると取り込む前に戻る()
    {
        await MustRunAsync("switch", "-c", "topic");
        await CommitAsync("x.txt", "topic\n", "topic");
        await MustRunAsync("switch", "main");
        await CommitAsync("x.txt", "main\n", "main");

        Assert.False((await _git.Merges.MergeAsync("topic", GitMergeStrategy.Squash)).Success);

        var status = await _git.GetStatusAsync();
        Assert.Equal(GitStoppedOperation.SquashMerge, status.Operation);
        Assert.False(GitStoppedOperations.CanSkip(status.Operation));

        var result = await _handler.AbortAsync(status);
        Assert.True(result?.Success, result?.Error);
        Assert.Equal(GitStoppedOperation.None, (await _git.GetStatusAsync()).Operation);
        Assert.Equal("main\n", (await File.ReadAllTextAsync(Path.Combine(_root, "x.txt"))).Replace("\r\n", "\n"));
    }

    [Fact]
    public async Task スカッシュマージの続行はgitが用意したメッセージで1つのコミットにする()
    {
        await MustRunAsync("switch", "-c", "topic");
        await CommitAsync("y.txt", "y\n", "add y");
        await CommitAsync("z.txt", "z\n", "add z");
        await MustRunAsync("switch", "main");

        Assert.True((await _git.Merges.MergeAsync("topic", GitMergeStrategy.Squash)).Success);
        var status = await _git.GetStatusAsync();
        Assert.Equal(GitStoppedOperation.SquashMerge, status.Operation);

        var result = await _handler.ContinueAsync(status);
        Assert.True(result?.Success, result?.Error);
        Assert.Equal(GitStoppedOperation.None, (await _git.GetStatusAsync()).Operation);
        var parents = (await MustRunAsync("rev-list", "--parents", "-n", "1", "HEAD")).Output.Trim().Split(' ');
        Assert.Equal(2, parents.Length);   // マージコミットではない（親は 1 つ）
        Assert.Contains("add y", (await MustRunAsync("log", "-1", "--format=%B")).Output);
    }

    [Fact]
    public async Task 印のファイルだけからも見分ける()
    {
        var gitDir = Path.Combine(_root, ".git");
        Assert.Equal(GitStoppedOperation.None, GitStoppedOperations.Detect(gitDir));

        var apply = Directory.CreateDirectory(Path.Combine(gitDir, "rebase-apply")).FullName;
        File.WriteAllText(Path.Combine(apply, "rebasing"), "");
        Assert.Equal(GitStoppedOperation.Rebase, GitStoppedOperations.Detect(gitDir));   // rebase --apply
        File.Delete(Path.Combine(apply, "rebasing"));
        File.WriteAllText(Path.Combine(apply, "applying"), "");
        Assert.Equal(GitStoppedOperation.ApplyMailbox, GitStoppedOperations.Detect(gitDir));
        Directory.Delete(apply, recursive: true);

        File.WriteAllText(Path.Combine(gitDir, "SQUASH_MSG"), "Squashed commit\n");
        Assert.Equal(GitStoppedOperation.SquashMerge, GitStoppedOperations.Detect(gitDir));
        Assert.Equal(GitRepositoryOperation.SquashMerge, GitRepositoryFileState.Load(_root, CancellationToken.None).Operation);
        File.WriteAllText(Path.Combine(gitDir, "REVERT_HEAD"), "0000000000000000000000000000000000000000\n");
        Assert.Equal(GitStoppedOperation.Revert, GitStoppedOperations.Detect(gitDir));
        Assert.Equal(GitRepositoryOperation.Revert, GitRepositoryFileState.Load(_root, CancellationToken.None).Operation);
    }

    private async Task<string> CommitAsync(string path, string content, string message)
    {
        await File.WriteAllTextAsync(Path.Combine(_root, path), content);
        await MustRunAsync("add", path);
        await MustRunAsync("commit", "-m", message);
        return (await MustRunAsync("rev-parse", "HEAD")).Output.Trim();
    }

    private async Task<GitCommandResult> MustRunAsync(params string[] args)
    {
        var result = await _git.RunAsync(args);
        Assert.True(result.Success, result.Error);
        return result;
    }
}
