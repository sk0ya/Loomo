using System.Diagnostics;
using System.IO;
using System.Text.Json;
using sk0ya.Loomo.Services;
using sk0ya.Loomo.Services.ClaudeCode;

namespace sk0ya.Loomo.Tests;

/// <summary>Claude の会話でしたこと（§15.4）：記録からコミットと最後のターンの変更を読み、起点を決める。</summary>
public sealed class ClaudeSessionWorkTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "loomo-session-work", Guid.NewGuid().ToString("N"));

    public ClaudeSessionWorkTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try
        {
            foreach (var file in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories))
                File.SetAttributes(file, FileAttributes.Normal);
            Directory.Delete(_root, recursive: true);
        }
        catch { }
    }

    [Fact]
    public void 記録からコミットを古い順に拾い_最後のターンで変えたかを見る()
    {
        var lines = new[]
        {
            Prompt("直して", @"C:\repo"),
            ToolUse("t1", "Edit", new { file_path = @"C:\repo\a.cs" }),
            ToolResult("t1", "ok"),
            ToolUse("t2", "Bash", new { command = "git commit -m 'fix'" }),
            ToolResult("t2", "[main 1a2b3c4] fix\n 1 file changed"),
            ToolUse("t3", "Bash", new { command = "git commit --amend --no-edit" }),
            ToolResult("t3", "[main (root-commit) 9f8e7d6] fix\n"),
            Prompt("説明して", @"C:\repo\.claude\worktrees\wt"),
            ToolUse("t4", "Read", new { file_path = @"C:\repo\a.cs" }),
            ToolResult("t4", "..."),
            ToolUse("t5", "Bash", new { command = "echo '[main abcdef1] not git'" }),
            ToolResult("t5", "[main abcdef1] not git"),
        };

        var work = ClaudeSessionWorkReader.Parse(lines);

        Assert.Equal(["1a2b3c4", "9f8e7d6"], work.Commits);
        Assert.False(work.LastTurnChanged);   // 最後の頼みごとは読んだだけ（git でない echo は数えない）
        Assert.Equal(@"C:\repo\.claude\worktrees\wt", work.Cwd);   // 会話の途中で移った先
    }

    [Fact]
    public void 失敗した編集は変更に数えず_成功した編集とコミットは数える()
    {
        Assert.False(ClaudeSessionWorkReader.Parse([
            Prompt("直して", @"C:\repo"),
            ToolUse("t1", "Edit", new { file_path = "a" }),
            ToolResult("t1", "String not found", isError: true),
        ]).LastTurnChanged);
        Assert.True(ClaudeSessionWorkReader.Parse([
            Prompt("直して", @"C:\repo"),
            ToolUse("t1", "Write", new { file_path = "a" }),
            ToolResult("t1", "ok"),
        ]).LastTurnChanged);
        Assert.True(ClaudeSessionWorkReader.Parse([
            Prompt("コミットして", @"C:\repo"),
            ToolUse("t1", "Bash", new { command = "git commit -am x" }),
            ToolResult("t1", "[feature/x 0123abc] x"),
        ]).LastTurnChanged);
    }

    [Fact]
    public async Task 起点は会話で最初に作ったコミットの親_書き直されて辿れないものは飛ばす()
    {
        var repo = Repo("repo");
        var before = Git(repo, "rev-parse", "HEAD").Trim();
        Commit(repo, "b.txt", "first by claude");
        var first = Git(repo, "rev-parse", "HEAD").Trim();
        Commit(repo, "c.txt", "second by claude");
        var git = new GitService(new FakeWorkspaceService(repo));

        // 記録の最初のハッシュは amend で消えた（どこからも辿れない）もの。
        var scope = await ClaudeWorkScopeResolver.ResolveAsync(git,
            new ClaudeSessionWork(["deadbee", first[..7], "0000000"], true, Path.Combine(repo, "sub")));

        Assert.NotNull(scope);
        Assert.Equal(repo, scope.RepositoryRoot);
        Assert.Equal(before, scope.StartCommit);
        Assert.Equal(2, scope.CommitCount);
        Assert.False(scope.IsWorktree);

        // まだコミットしていない会話：起点は HEAD（作業中の変更だけ）。
        var none = await ClaudeWorkScopeResolver.ResolveAsync(git, new ClaudeSessionWork([], true, repo));
        Assert.Equal(Git(repo, "rev-parse", "HEAD").Trim(), none!.StartCommit);
        Assert.Equal(0, none.CommitCount);
    }

    [Fact]
    public async Task ワークツリーで作業した会話はそのワークツリーを範囲にする()
    {
        var repo = Repo("main");
        var worktree = Path.Combine(_root, "wt-feature");
        Git(repo, "worktree", "add", "-q", "-b", "feature", worktree);
        Commit(worktree, "w.txt", "in worktree");
        var made = Git(worktree, "rev-parse", "--short", "HEAD").Trim();
        var git = new GitService(new FakeWorkspaceService(repo));

        var scope = await ClaudeWorkScopeResolver.ResolveAsync(git, new ClaudeSessionWork([made], true, worktree));

        Assert.NotNull(scope);
        Assert.Equal(worktree, scope.RepositoryRoot);
        Assert.True(scope.IsWorktree);
        Assert.Equal("wt-feature", scope.Label);
        Assert.Equal(Git(repo, "rev-parse", "HEAD").Trim(), scope.StartCommit);
        Assert.Equal(1, scope.CommitCount);
    }

    private static string Prompt(string text, string cwd)
        => JsonSerializer.Serialize(new { type = "user", cwd, message = new { role = "user", content = text } });

    private static string ToolUse(string id, string name, object input)
        => JsonSerializer.Serialize(new
        {
            type = "assistant", cwd = (string?)null,
            message = new { role = "assistant", content = new object[] { new { type = "tool_use", id, name, input } } },
        });

    private static string ToolResult(string id, string text, bool isError = false)
        => JsonSerializer.Serialize(new
        {
            type = "user",
            message = new { role = "user", content = new object[] { new { type = "tool_result", tool_use_id = id, content = text, is_error = isError } } },
        });

    private string Repo(string name)
    {
        var path = Path.Combine(_root, name);
        Directory.CreateDirectory(path);
        Directory.CreateDirectory(Path.Combine(path, "sub"));
        Git(path, "init", "-q");
        Git(path, "config", "core.autocrlf", "false");
        Commit(path, "a.txt", "initial");
        return path;
    }

    private static void Commit(string repo, string file, string message)
    {
        File.WriteAllText(Path.Combine(repo, file), message);
        Git(repo, "add", file);
        Git(repo, "-c", "user.name=t", "-c", "user.email=t@t", "commit", "-q", "-m", message);
    }

    internal static string Git(string directory, params string[] args)
    {
        var info = new ProcessStartInfo("git") { WorkingDirectory = directory, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
        foreach (var arg in args) info.ArgumentList.Add(arg);
        using var process = Process.Start(info)!;
        var error = process.StandardError.ReadToEndAsync();
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        Assert.True(process.ExitCode == 0, error.Result);
        return output;
    }
}
