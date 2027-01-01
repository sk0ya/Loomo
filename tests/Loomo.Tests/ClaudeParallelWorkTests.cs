using System.IO;
using System.Text.Json.Nodes;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.Services;
using sk0ya.Loomo.Services.ClaudeCode;

namespace sk0ya.Loomo.Tests;

/// <summary>並行作業（§38.13）：同じリポジトリのほかの Claude の選び方と知らせ・道具の受け口・起動の行。</summary>
public sealed class ClaudeParallelWorkTests
{
    private static readonly DateTimeOffset Now = new(2027, 1, 1, 12, 0, 0, TimeSpan.Zero);

    private static ClaudeLiveSession Session(int pid, string cwd, string status = "busy", string? name = null, double idleMinutes = 0)
        => new(pid, $"s{pid}", cwd, null, status, Now.AddMinutes(-idleMinutes), name ?? $"題{pid}");

    private static (string, string)? Locate(string? directory) => directory switch
    {
        null => null,
        _ when directory.StartsWith(@"C:\r\.claude\worktrees\w") => (@"C:\r\.claude\worktrees\w", @"C:\r\.git"),
        _ when directory.StartsWith(@"C:\r") => (@"C:\r", @"C:\r\.git"),
        _ when directory.StartsWith(@"C:\other") => (@"C:\other", @"C:\other\.git"),
        _ => null,
    };

    [Fact]
    public void 同じリポジトリのほかの_Claude_だけを_同じ作業ツリーのものから並べる()
    {
        var peers = ClaudeParallelWork.Peers(
        [
            Session(1, @"C:\r"),                                   // 自分
            Session(2, @"C:\r\.claude\worktrees\w"),
            Session(3, @"C:\r\src", "idle", idleMinutes: 10),
            Session(4, @"C:\other"),
            Session(5, @"C:\r"),                                   // 落ちたプロセスのファイル
            Session(6, @"C:\r", "idle", idleMinutes: 90),          // 忘れられたタブ
            Session(7, @"D:\plain"),
        ], "s1", @"C:\r\src", Locate, pid => pid != 5, Now);

        Assert.Equal([("s3", true, false), ("s2", false, true)], peers.Select(p => (p.SessionId, p.SharesFiles, p.Busy)));
        Assert.Empty(ClaudeParallelWork.Peers([Session(2, @"C:\r")], "s1", @"D:\plain", Locate, _ => true, Now));
    }

    [Fact]
    public void 知らせは_同じ作業ツリーに居るときだけステージの注意を添える()
    {
        Assert.Null(ClaudeParallelWork.PeersNote([]));
        var apart = ClaudeParallelWork.PeersNote([new("s2", "ログイン", @"C:\w", true, false)])!;
        Assert.Contains("「ログイン」作業中・別のワークツリー C:\\w", apart);
        Assert.DoesNotContain("ステージ", apart);
        Assert.Contains("ステージ", ClaudeParallelWork.PeersNote([new("s3", "設定", @"C:\r", false, true)])!);
    }

    [Fact]
    public void 題の改行は畳んで_知らせの行を増やさせない()
    {
        var peer = Assert.Single(ClaudeParallelWork.Peers([Session(2, @"C:\r", name: "a\n- b")], "s1", @"C:\r", Locate, _ => true, Now));
        Assert.Equal("a - b", peer.Name);
    }

    [Fact]
    public void 同じ相手は一度だけ知らせ_題が変わるか会話が始まり直したらまた知らせる()
    {
        var notices = new ClaudePeerNotices();
        ClaudePeer a = new("s2", "A", @"C:\r", true, true);
        Assert.False(notices.TakeNew("s1", []));
        Assert.True(notices.TakeNew("s1", [a]));
        Assert.False(notices.TakeNew("s1", [a with { Busy = false }]));
        Assert.True(notices.TakeNew("s1", [a with { Name = "B" }]));
        Assert.True(notices.TakeNew("s9", [a]));
        notices.Forget("s1");
        Assert.True(notices.TakeNew("s1", [a]));
    }

    [Theory]
    [InlineData("fix-login", true)]
    [InlineData("a", true)]
    [InlineData("-fix", false)]
    [InlineData("fix-", false)]
    [InlineData("Fix", false)]
    [InlineData("a;b", false)]
    [InlineData("..", false)]
    [InlineData("a\n", false)]
    [InlineData("修正", false)]
    public void 名前は引用なしで打てる形だけ(string name, bool valid) => Assert.Equal(valid, ClaudeParallelWork.IsValidName(name));

    [Fact]
    public void 起動の行は_1_行で_引用符を閉じさせず_いまのコミットを土台にする()
    {
        var line = ParallelWorkCommand.Line("fix-a", "直す\r\n'; rm x; ’ \"y\"", @"C:\a b\s.json");
        Assert.Equal(@"claude '直す  ''; rm x; ’’ ”y”' --worktree fix-a --name fix-a --settings 'C:\a b\s.json'", line);
        Assert.Equal("head", (string?)JsonNode.Parse(ClaudeParallelWork.LaunchSettings)!["worktree"]!["baseRef"]);
    }

    [Fact]
    public async Task 道具は設定で許したときだけ見え_形の悪い頼みごとは始める前に断る()
    {
        static bool Has(JsonArray tools) => tools.Any(t => (string?)t?["name"] == "start_parallel_work");
        Assert.False(Has(LoomoMcpTools.List()));
        Assert.True(Has(LoomoMcpTools.List(includeParallelWork: true)));

        var host = new Host();
        var tools = new LoomoMcpTools(host);
        Assert.True((await tools.CallAsync("start_parallel_work", new() { ["name"] = "fix-a", ["brief"] = " 直す\n確かめる " })).Ok);
        Assert.Equal(["fix-a|直す\n確かめる"], host.Started);

        Assert.False((await tools.CallAsync("start_parallel_work", new() { ["name"] = "fix a", ["brief"] = "x" })).Ok);
        Assert.False((await tools.CallAsync("start_parallel_work", new() { ["name"] = "fix-a" })).Ok);
        Assert.False((await tools.CallAsync("start_parallel_work", new() { ["name"] = "fix-a", ["brief"] = "a\u001b[2J" })).Ok);
        Assert.False((await tools.CallAsync("start_parallel_work",
            new() { ["name"] = "fix-a", ["brief"] = new string('x', ClaudeParallelWork.MaxBriefLength + 1) })).Ok);
        host.ParallelWorkEnabled = false;
        Assert.False((await tools.CallAsync("start_parallel_work", new() { ["name"] = "fix-a", ["brief"] = "x" })).Ok);
        Assert.Single(host.Started);
    }

    [Fact]
    public void ワークツリーは本体と同じリポジトリに_サブモジュールは別のリポジトリに解ける()
    {
        var root = Path.Combine(Path.GetTempPath(), $"loomo-locate-{Guid.NewGuid():N}");
        try
        {
            var main = Path.Combine(root, "main");
            var gitDir = Path.Combine(main, ".git", "worktrees", "w");
            var tree = Path.Combine(main, ".claude", "worktrees", "w");
            var module = Path.Combine(main, "sub");
            foreach (var dir in new[] { gitDir, Path.Combine(tree, "src"), module, Path.Combine(main, ".git", "modules", "sub") })
                Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(gitDir, "commondir"), "../..\n");
            File.WriteAllText(Path.Combine(tree, ".git"), $"gitdir: {gitDir}\n");
            File.WriteAllText(Path.Combine(module, ".git"), "gitdir: ../.git/modules/sub\n");

            var common = Path.Combine(main, ".git");
            Assert.Equal((main, common), GitWorkTreeHeads.Locate(main));
            Assert.Equal((tree, common), GitWorkTreeHeads.Locate(Path.Combine(tree, "src")));
            Assert.Equal((module, Path.Combine(common, "modules", "sub")), GitWorkTreeHeads.Locate(module));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    private sealed class Host : ILoomoRoomHost
    {
        public List<string> Started { get; } = [];
        public bool ParallelWorkEnabled { get; set; } = true;

        public Task<LoomoRoomResult> StartParallelWorkAsync(LoomoCaller? caller, string name, string brief, string? directory)
        {
            Started.Add($"{name}|{brief}");
            return Task.FromResult(new LoomoRoomResult(true, "started"));
        }

        public Task<LoomoRoomResult> ShowFileAsync(string path, int line) => throw new NotSupportedException();
        public Task<LoomoRoomResult> ShowUrlAsync(string url) => throw new NotSupportedException();
        public Task<LoomoRoomResult> ShowChangesAsync() => throw new NotSupportedException();
        public string ViewerGuide() => "";
        public Task<LoomoRoomResult> ShowViewerAsync(string id) => throw new NotSupportedException();
    }
}
