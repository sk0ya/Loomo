using System.IO;
using sk0ya.Loomo.Services;
using Xunit;

namespace sk0ya.Loomo.Tests;

/// <summary>§24.123 未コミットの変更が直している行を、どのコミットが書いたか。</summary>
[Collection(GitProcessTests.Name)]
public sealed class GitLineOriginsTests : IAsyncLifetime
{
    [Fact]
    public void Zero_context_hunks_give_the_head_side_ranges_and_skip_new_and_deleted_files()
    {
        var diff = """
            diff --git a/src/a.cs b/src/a.cs
            index 1111111..2222222 100644
            --- a/src/a.cs
            +++ b/src/a.cs
            @@ -3,2 +3,2 @@ class A
            -x
            -y
            +X
            +Y
            @@ -10 +10,0 @@
            -z
            @@ -20,0 +21,3 @@
            +added
            @@ -0,0 +1 @@
            +first
            diff --git a/new.txt b/new.txt
            new file mode 100644
            --- /dev/null
            +++ b/new.txt
            @@ -0,0 +1 @@
            +hello
            diff --git a/gone.txt b/gone.txt
            deleted file mode 100644
            --- a/gone.txt
            +++ /dev/null
            @@ -1 +0,0 @@
            -bye
            """;

        var ranges = GitLineOrigins.ParseZeroContextDiff(diff);

        Assert.Equal(
            [new GitTouchedRange("src/a.cs", 3, 2), new GitTouchedRange("src/a.cs", 10, 1),
             new GitTouchedRange("src/a.cs", 20, 1), new GitTouchedRange("src/a.cs", 1, 1)],
            ranges);
    }

    [Fact]
    public void Ranges_are_capped_per_file()
    {
        var limited = GitLineOrigins.Limit([
            new GitTouchedRange("a", 1, GitLineOrigins.MaxLinesPerFile - 10),
            new GitTouchedRange("a", 1000, 50),
            new GitTouchedRange("a", 2000, 5),
            new GitTouchedRange("b", 1, 3),
        ]);

        Assert.Equal(
            [new GitTouchedRange("a", 1, GitLineOrigins.MaxLinesPerFile - 10), new GitTouchedRange("a", 1000, 10), new GitTouchedRange("b", 1, 3)],
            limited);
    }

    // ── 実 git ──

    private readonly string _root = Path.Combine(Path.GetTempPath(), "loomo-line-origins", Guid.NewGuid().ToString("N"));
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
    }

    public Task DisposeAsync()
    {
        try { Directory.Delete(_root, recursive: true); } catch { /* git の解放待ちは無視 */ }
        return Task.CompletedTask;
    }

    [Fact]
    public async Task 直した行を書いたコミットが行数つきで分かる()
    {
        await File.WriteAllTextAsync(Path.Combine(_root, "a.txt"), "1\n2\n3\n4\n5\n");
        await MustRunAsync("add", "a.txt");
        await MustRunAsync("commit", "-m", "土台");
        var first = (await MustRunAsync("rev-parse", "HEAD")).Output.Trim();
        await File.WriteAllTextAsync(Path.Combine(_root, "a.txt"), "1\n2\nthree\nfour\n5\n");
        await MustRunAsync("commit", "-am", "3 と 4 を書き換える");
        var second = (await MustRunAsync("rev-parse", "HEAD")).Output.Trim();
        await File.WriteAllTextAsync(Path.Combine(_root, "b.txt"), "new\n");   // 新しいファイルは数えない

        // 人の手直し：second が書いた 2 行と、first が書いた 1 行に触れる
        await File.WriteAllTextAsync(Path.Combine(_root, "a.txt"), "ONE\n2\nTHREE\nFOUR\n5\n");
        await MustRunAsync("add", "b.txt");

        var origins = await _git.GetLineOriginsAsync(["a.txt", "b.txt"]);

        Assert.Equal(2, origins[second]);
        Assert.Equal(1, origins[first]);
        Assert.Equal(2, origins.Count);
    }

    private async Task<GitCommandResult> MustRunAsync(params string[] args)
    {
        var result = await _git.RunAsync(args);
        Assert.True(result.Success, $"git {string.Join(' ', args)}: {result.Error}");
        return result;
    }
}
