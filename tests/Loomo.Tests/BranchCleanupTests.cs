using System;
using System.Collections.Generic;
using System.Linq;
using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.Services;
using sk0ya.Loomo.Services.GitHub;
using Xunit;

namespace sk0ya.Loomo.Tests;

/// <summary>§24.69 ブランチの片付け——候補の理由・消せないもの・最初の印・消す範囲。</summary>
public sealed class BranchCleanupTests
{
    private static readonly DateTime Now = new(2026, 10, 25, 3, 0, 0, DateTimeKind.Utc);
    private static readonly IReadOnlySet<string> NoWorktrees = new HashSet<string>();

    private static GitBranchInfo Branch(string name, int daysAgo = 1, bool gone = false, bool current = false,
                                        bool remote = false, string? upstream = null)
        => new(name, current, remote, upstream ?? (gone ? $"origin/{name}" : null))
        {
            UpstreamGone = gone,
            LastCommit = new DateTimeOffset(Now.AddDays(-daysAgo)),
        };

    [Fact]
    public void Reasons_cover_merged_gone_and_stale()
    {
        Assert.Equal(GitBranchCleanupReason.Merged, GitBranchCleanup.Reasons(Branch("a"), isMerged: true, Now));
        Assert.Equal(GitBranchCleanupReason.UpstreamGone, GitBranchCleanup.Reasons(Branch("b", gone: true), false, Now));
        Assert.Equal(GitBranchCleanupReason.Stale, GitBranchCleanup.Reasons(Branch("c", daysAgo: 45), false, Now));
        Assert.Equal(GitBranchCleanupReason.None, GitBranchCleanup.Reasons(Branch("d", daysAgo: 10), false, Now));
    }

    [Fact]
    public void Reason_text_says_why()
    {
        var reasons = GitBranchCleanupReason.Merged | GitBranchCleanupReason.UpstreamGone;
        Assert.Equal("origin/main に取り込み済み・上流 origin/x が消えた",
            GitBranchCleanup.ReasonText(reasons, "origin/main", "origin/x"));
        Assert.Contains("git branch --merged origin/main", GitBranchCleanup.ReasonDetail(reasons, "origin/main", "origin/x"));
    }

    [Fact]
    public void Current_default_worktree_and_remote_branches_cannot_be_cleaned()
    {
        var worktrees = new HashSet<string> { "feature" };
        Assert.Equal("いまのブランチ", GitBranchCleanup.BlockedReason(Branch("x", current: true), "main", worktrees));
        Assert.Equal("既定ブランチ", GitBranchCleanup.BlockedReason(Branch("main"), "main", worktrees));
        Assert.Equal("ワークツリーで使用中", GitBranchCleanup.BlockedReason(Branch("feature"), "main", worktrees));
        Assert.Equal("リモートブランチ", GitBranchCleanup.BlockedReason(Branch("origin/y", remote: true), "main", worktrees));
        Assert.Null(GitBranchCleanup.BlockedReason(Branch("done"), "main", worktrees));
        Assert.Equal("main", GitBranchCleanup.LocalName("origin/main"));
    }

    [Fact]
    public void Blocked_rows_are_never_candidates()
    {
        var row = new BranchCleanupRowViewModel(Branch("main", daysAgo: 90), "既定ブランチ", false, Now);
        row.ApplyMerged(true, "main");
        Assert.False(row.IsCandidate);
        Assert.Equal("既定ブランチ", row.ReasonText);
    }

    [Fact]
    public void Preselect_skips_branches_with_an_open_pull_request()
    {
        var withPr = new BranchCleanupRowViewModel(Branch("pr", gone: true), null, hasOpenPullRequest: true, Now);
        var done = new BranchCleanupRowViewModel(Branch("done"), null, false, Now);
        var fresh = new BranchCleanupRowViewModel(Branch("fresh"), null, false, Now);
        var model = new BranchCleanupViewModel([withPr, done, fresh]);
        done.ApplyMerged(true, "main");

        model.PreselectCandidates();

        Assert.False(withPr.IsChecked);
        Assert.True(done.IsChecked);
        Assert.False(fresh.IsChecked);   // 理由が無い
    }

    [Fact]
    public void Unmerged_branches_are_removed_only_when_forced()
    {
        var gone = new BranchCleanupRowViewModel(Branch("gone", gone: true), null, false, Now);
        var done = new BranchCleanupRowViewModel(Branch("done"), null, false, Now);
        done.ApplyMerged(true, "main");
        var model = new BranchCleanupViewModel([gone, done]);
        model.PreselectCandidates();

        Assert.Equal(new[] { "done" }, model.ToRemove.Select(r => r.Name));
        Assert.Contains("取り込まれていない 1 本は残します", model.Summary);

        model.ForceUnmerged = true;
        Assert.Equal(new[] { "gone", "done" }, model.ToRemove.Select(r => r.Name));
        Assert.True(model.CanRemove);
    }

    private static readonly GitHubMergedPullRequest[] Merged =
    [
        new(12, "feature/x", "aaa111", "main", new DateTimeOffset(Now.AddDays(-3))),
        new(7, "feature/x", "old000", "main", new DateTimeOffset(Now.AddDays(-30))),   // 同じ名前で前にも出していた
        new(20, "feature/y", "bbb222", "main", new DateTimeOffset(Now.AddDays(-1))),
    ];

    [Fact]
    public void Merged_pull_request_is_matched_by_branch_and_landed_by_tip()
    {
        var landed = GitBranchCleanup.MatchMergedPullRequest("feature/x", "AAA111", Merged);
        Assert.Equal(new MergedPullRequestMatch(12, "main", Landed: true), landed);   // いちばん新しくマージされたもの・大小は無視

        var moved = GitBranchCleanup.MatchMergedPullRequest("feature/y", "ccc333", Merged);
        Assert.Equal(new MergedPullRequestMatch(20, "main", Landed: false), moved);   // マージの後にコミットが足された

        Assert.False(GitBranchCleanup.MatchMergedPullRequest("feature/y", null, Merged)!.Landed);   // 先頭が分からなければ言わない
        Assert.Null(GitBranchCleanup.MatchMergedPullRequest("feature/z", "aaa111", Merged));
    }

    [Fact]
    public void Merged_pull_request_reason_says_which_pull_request()
    {
        var reasons = GitBranchCleanup.Reasons(Branch("feature/x"), isMerged: false, Now, pullRequestMerged: true);
        Assert.Equal(GitBranchCleanupReason.PullRequestMerged, reasons);
        Assert.Equal("PR #12 はマージ済み",
            GitBranchCleanup.ReasonText(reasons, null, null, new MergedPullRequestMatch(12, "main", true)));
        Assert.Equal("PR #20 はマージ済み（その後にコミットあり）",
            GitBranchCleanup.ReasonText(reasons, null, null, new MergedPullRequestMatch(20, "main", false)));
        Assert.Contains("その後にこのブランチへコミットが足されている",
            GitBranchCleanup.ReasonDetail(reasons, null, null, new MergedPullRequestMatch(20, "main", false)));
    }

    [Fact]
    public void Branch_landed_by_pull_request_is_removed_without_force_but_one_with_later_commits_is_not()
    {
        var landed = new BranchCleanupRowViewModel(Branch("feature/x"), null, false, Now);
        landed.ApplyMergedPullRequest(new MergedPullRequestMatch(12, "main", Landed: true));
        var moved = new BranchCleanupRowViewModel(Branch("feature/y"), null, false, Now);
        moved.ApplyMergedPullRequest(new MergedPullRequestMatch(20, "main", Landed: false));
        var model = new BranchCleanupViewModel([landed, moved]);
        model.PreselectCandidates();

        Assert.True(landed.IsChecked);
        Assert.True(landed.IsLanded);
        Assert.True(landed.NeedsForce);   // git は -d を断るので -D で消す
        Assert.Equal(new[] { "feature/x" }, model.ToRemove.Select(r => r.Name));
    }
}
