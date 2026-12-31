using System.IO;
using System.Linq;
using sk0ya.Loomo.Core.Diff;
using sk0ya.Loomo.Services;

namespace sk0ya.Loomo.Tests;

public sealed class GitConflictTests : IAsyncLifetime
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "loomo-git-conflict-tests", Guid.NewGuid().ToString("N"));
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
        try { Directory.Delete(_root, recursive: true); } catch { /* Git がファイルを解放するまでの競合は無視 */ }
        return Task.CompletedTask;
    }

    [Fact]
    public async Task 内容衝突で実際のoursとtheirsを取得できる()
    {
        await CreateConflictingBranchesAsync();

        var mergeResult = await _git.Merges.MergeAsync("feature");
        Assert.False(mergeResult.Success);

        var status = await _git.GetStatusAsync();
        Assert.Contains(status.Unstaged, e => e.Path == "file.txt" && e.IsConflicted);

        var (baseContent, ours, theirs) = await _git.Diffs.GetConflictSidesAsync("file.txt");
        Assert.Equal("line1\nline2\nline3\n", baseContent);
        Assert.Equal("line1\nours-change\nline3\n", ours);
        Assert.Equal("line1\ntheirs-change\nline3\n", theirs);
    }

    [Fact]
    public async Task 削除変更衝突では欠けている側がnullになる()
    {
        await File.WriteAllTextAsync(Path.Combine(_root, "file.txt"), "line1\nline2\n");
        await MustRunAsync("add", "file.txt");
        await MustRunAsync("commit", "-m", "base");

        await MustRunAsync("switch", "-c", "feature");
        await MustRunAsync("rm", "file.txt");
        await MustRunAsync("commit", "-m", "delete-on-feature");

        await MustRunAsync("switch", "-");
        await File.WriteAllTextAsync(Path.Combine(_root, "file.txt"), "line1\nline2-modified\n");
        await MustRunAsync("add", "file.txt");
        await MustRunAsync("commit", "-m", "modify-on-main");

        var mergeResult = await _git.Merges.MergeAsync("feature");
        Assert.False(mergeResult.Success);

        var (baseContent, ours, theirs) = await _git.Diffs.GetConflictSidesAsync("file.txt");
        Assert.Equal("line1\nline2\n", baseContent);
        Assert.Equal("line1\nline2-modified\n", ours);
        Assert.Null(theirs);
    }

    [Fact]
    public async Task マーカー解決から解決済みまでのエンドツーエンド()
    {
        await CreateConflictingBranchesAsync();
        await _git.Merges.MergeAsync("feature");
        Assert.True((await _git.GetStatusAsync()).Unstaged.Single(e => e.Path == "file.txt").IsConflicted);

        var filePath = Path.Combine(_root, "file.txt");
        var raw = await File.ReadAllTextAsync(filePath);
        var parsed = ConflictMarkerParser.Parse(raw);
        Assert.True(parsed.HasConflicts);
        var conflictIndex = parsed.Regions.ToList().FindIndex(r => r.Kind == ConflictRegionKind.Conflict);

        var resolved = ConflictMarkerParser.ResolveRegion(parsed, conflictIndex, ConflictResolution.Ours);
        Assert.False(ConflictMarkerParser.Parse(resolved).HasConflicts);
        await File.WriteAllTextAsync(filePath, resolved);

        var stageResult = await _git.Commits.StageAsync("file.txt");
        Assert.True(stageResult.Success, stageResult.Error);

        var status = await _git.GetStatusAsync();
        Assert.DoesNotContain(status.Staged.Concat(status.Unstaged), e => e.IsConflicted);
    }

    /// <summary>base → feature（theirs-change） と base → 現在ブランチ（ours-change）に分岐させる
    /// （file.txt の同じ行をそれぞれ書き換えるので、merge すると内容衝突になる）。</summary>
    [Fact]
    public async Task マージの衝突でoursとtheirsの行を書いたコミットを引ける()
    {
        await CreateConflictingBranchesAsync();
        await _git.Merges.MergeAsync("feature");
        var oursHash = (await MustRunAsync("rev-parse", "HEAD")).Output.Trim();
        var theirsHash = (await MustRunAsync("rev-parse", "feature")).Output.Trim();

        var ours = await _git.GetConflictSideOriginAsync("file.txt", GitConflictSide.Ours, new[] { "ours-change" }, nearLine: 2);
        var theirs = await _git.GetConflictSideOriginAsync("file.txt", GitConflictSide.Theirs, new[] { "theirs-change" }, nearLine: 2);

        Assert.Null(ours.Error);
        Assert.Equal("HEAD", ours.Origin!.Revision);
        Assert.Equal(oursHash, ours.Origin.Authors.Single().Hash);
        Assert.Equal("ours", ours.Origin.Authors.Single().Subject);
        Assert.Equal("MERGE_HEAD", theirs.Origin!.Revision);
        Assert.Equal(theirsHash, theirs.Origin.Authors.Single().Hash);
    }

    [Fact]
    public async Task 衝突していないときtheirsの元は分からないと言う()
    {
        await CreateConflictingBranchesAsync();

        var theirs = await _git.GetConflictSideOriginAsync("file.txt", GitConflictSide.Theirs, new[] { "theirs-change" }, nearLine: 2);

        Assert.Null(theirs.Origin);
        Assert.NotNull(theirs.Error);
    }

    private async Task CreateConflictingBranchesAsync()
    {
        await File.WriteAllTextAsync(Path.Combine(_root, "file.txt"), "line1\nline2\nline3\n");
        await MustRunAsync("add", "file.txt");
        await MustRunAsync("commit", "-m", "base");

        await MustRunAsync("switch", "-c", "feature");
        await File.WriteAllTextAsync(Path.Combine(_root, "file.txt"), "line1\ntheirs-change\nline3\n");
        await MustRunAsync("add", "file.txt");
        await MustRunAsync("commit", "-m", "theirs");

        await MustRunAsync("switch", "-");
        await File.WriteAllTextAsync(Path.Combine(_root, "file.txt"), "line1\nours-change\nline3\n");
        await MustRunAsync("add", "file.txt");
        await MustRunAsync("commit", "-m", "ours");
    }

    private async Task<GitCommandResult> MustRunAsync(params string[] args)
    {
        var result = await _git.RunAsync(args);
        Assert.True(result.Success, result.Error);
        return result;
    }
}
