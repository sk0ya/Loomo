using System.IO;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.Services;

namespace sk0ya.Loomo.Tests;

/// <summary>
/// コミット一覧の右クリックの項目を選んで、実際の git に対する効き目を確かめる。
/// </summary>
[Collection(GitProcessTests.Name)]
public sealed class GitCommitMenuActionsTests : IAsyncLifetime
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "loomo-git-commit-menu-tests", Guid.NewGuid().ToString("N"));
    private readonly FakeWorkspaceService _workspace = new();
    private GitService _git = null!;

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(_root);
        _workspace.OpenFolder(_root);
        _git = new GitService(_workspace);
        await MustRunAsync("init", "-b", "main");
        await MustRunAsync("config", "user.name", "Loomo Test");
        await MustRunAsync("config", "user.email", "loomo@example.invalid");
    }

    public Task DisposeAsync()
    {
        try { Directory.Delete(_root, recursive: true); }
        catch { /* git がファイルを解放するまでの競合は無視 */ }
        return Task.CompletedTask;
    }

    // ===== コミットを作らない取り込み・打ち消し =====

    [Fact]
    public async Task チェリーピックはコミットせずに変更だけ取り込める()
    {
        await CommitAsync("a.txt", "a", "first");
        await MustRunAsync("switch", "-c", "feature");
        var pick = await CommitAsync("b.txt", "b", "feature の変更");
        await MustRunAsync("switch", "main");
        var headBefore = await HeadAsync();

        await ChooseAsync(pick, "現在のブランチへ取り込む", "チェリーピック（コミットせず作業ツリーへ）");

        Assert.Equal(headBefore, await HeadAsync());                        // コミットは増えていない
        Assert.Equal("b", await File.ReadAllTextAsync(Path.Combine(_root, "b.txt")));
        var status = await _git.GetStatusAsync();
        Assert.Contains(status.Staged, entry => entry.Path == "b.txt");     // ステージ済みで残る
    }

    [Fact]
    public async Task リバートはコミットせずに打ち消しだけ作業ツリーへ入れられる()
    {
        await CommitAsync("a.txt", "a", "first");
        var second = await CommitAsync("a.txt", "a2", "second");
        var headBefore = await HeadAsync();

        await ChooseAsync(second, "現在のブランチへ取り込む", "リバート（コミットせず作業ツリーへ）");

        Assert.Equal(headBefore, await HeadAsync());                        // 打ち消しコミットは作られない
        Assert.Equal("a", await File.ReadAllTextAsync(Path.Combine(_root, "a.txt")));
        var status = await _git.GetStatusAsync();
        Assert.Contains(status.Staged, entry => entry.Path == "a.txt");
    }

    [Fact]
    public async Task チェックアウトは切り離しリセットは指した所まで戻す()
    {
        var first = await CommitAsync("a.txt", "a", "first");
        await CommitAsync("a.txt", "a2", "second");

        await ChooseAsync(first, "履歴を書き換える", "ここまでリセット", "soft（コミットだけ取り消す）");
        Assert.Equal(first, await HeadAsync());
        Assert.Equal("main", await _git.GetHeadBranchAsync());

        await MustRunAsync("reset", "--hard");
        await ChooseAsync(first, "チェックアウト（detached HEAD）");
        Assert.Null(await _git.GetHeadBranchAsync());
    }

    /// <summary>そのコミットの右クリックから、見出しをたどって項目を選ぶ。</summary>
    private async Task ChooseAsync(string hash, params string[] path)
    {
        var query = new GitSessionQuery(_git);
        var vm = new GitSessionViewModel(_git, new FakeEditorService(), query, new GitSessionCommandHandler(_git),
            new GitHistoryViewModel(query), new GitRepositoryStripViewModel(_git, _workspace));
        GitOperationStatus? last = null;
        vm.Commands.StatusChanged += (_, status) => last = status;
        IEnumerable<MenuRow?> rows = new GitCommitMenu(() => vm, new GitDialogs(() => null))
            .Rows([new GitLogRow("* ", hash, hash[..7], "作者", "2026-12-31 10:00", "", "件名")]);
        foreach (var header in path[..^1])
            rows = rows.Single(row => row?.Header == header)!.Items;
        await rows.Single(row => row?.Header == path[^1])!.Run!();
        Assert.False(last!.IsError, last.Message);
    }

    private async Task<string> HeadAsync() =>
        (await MustRunAsync("rev-parse", "HEAD")).Output.Trim();

    private async Task<string> CommitAsync(string name, string content, string message)
    {
        await File.WriteAllTextAsync(Path.Combine(_root, name), content);
        await MustRunAsync("add", "-A");
        await MustRunAsync("commit", "-m", message);
        return await HeadAsync();
    }

    private async Task<GitCommandResult> MustRunAsync(params string[] args)
    {
        var result = await _git.RunAsync(args);
        Assert.True(result.Success, $"git {string.Join(' ', args)}: {result.Message}");
        return result;
    }
}
