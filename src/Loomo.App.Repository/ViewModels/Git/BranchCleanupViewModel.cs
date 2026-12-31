using CommunityToolkit.Mvvm.ComponentModel;

namespace sk0ya.Loomo.App.ViewModels;

/// <summary>ブランチの片付けの 1 行（§24.69）。取り込み済みかは裏で調べ終わったら入る。</summary>
public sealed partial class BranchCleanupRowViewModel : CleanupRowViewModel
{
    private readonly DateTime _nowUtc;

    public BranchCleanupRowViewModel(GitBranchInfo branch, string? blockedReason, bool hasOpenPullRequest, DateTime nowUtc)
    {
        Branch = branch;
        BlockedReason = blockedReason;
        HasOpenPullRequest = hasOpenPullRequest;
        _nowUtc = nowUtc;
        Recompute();
    }

    public GitBranchInfo Branch { get; }
    public string Name => Branch.Name;
    public string? BlockedReason { get; }
    public override bool CanClean => BlockedReason is null;
    public bool HasOpenPullRequest { get; }
    public string PullRequestText => HasOpenPullRequest ? "PR あり" : "";
    public string LastCommitText => GitWorktreeCleanup.FormatAgo(Branch.LastCommit?.UtcDateTime, _nowUtc);
    public string AheadText => Branch.Ahead > 0 ? $"↑{Branch.Ahead}" : "";

    /// <summary>既定ブランチへ取り込み済みか（調べ終わるまで false）。</summary>
    public bool IsMerged { get; private set; }

    /// <summary>マージ済みの PR が当たったか（GitHub のリポジトリで、調べ終わってから）。</summary>
    public MergedPullRequestMatch? MergedPullRequest { get; private set; }

    /// <summary>変更の中身が既定ブランチに入っているか（スカッシュマージ・調べ終わるまで false）。</summary>
    public bool IsContentMerged { get; private set; }

    /// <summary>PR か中身の比較で、作業が全部取り込まれている（ブランチの先頭が PR の最後のコミット）。git の <c>--merged</c> に載らなくても
    /// 消してよいが、git は <c>-d</c> を断るので <c>-D</c> で消す。</summary>
    public bool IsLanded => !IsMerged && (IsContentMerged || MergedPullRequest is { Landed: true });

    /// <summary>消すのに <c>-D</c> が要るか（取り込み済みでない）。</summary>
    public bool NeedsForce => !IsMerged;

    public GitBranchCleanupReason Reasons { get; private set; }

    [ObservableProperty] private string _reasonDetail = "";

    private string? _mergedInto;

    internal void ApplyMerged(bool merged, string? mergedInto)
    {
        IsMerged = merged;
        _mergedInto = mergedInto;
        Recompute();
    }

    internal void ApplyContentMerged(bool merged)
    {
        IsContentMerged = merged;
        Recompute();
    }

    internal void ApplyMergedPullRequest(MergedPullRequestMatch? match)
    {
        MergedPullRequest = match;
        Recompute();
    }

    private void Recompute()
    {
        Reasons = CanClean ? GitBranchCleanup.Reasons(Branch, IsMerged, _nowUtc, MergedPullRequest is not null, IsContentMerged) : GitBranchCleanupReason.None;
        IsCandidate = Reasons != GitBranchCleanupReason.None;
        ReasonText = BlockedReason ?? GitBranchCleanup.ReasonText(Reasons, _mergedInto, Branch.Upstream, MergedPullRequest);
        ReasonDetail = BlockedReason ?? GitBranchCleanup.ReasonDetail(Reasons, _mergedInto, Branch.Upstream, MergedPullRequest);
    }
}

/// <summary>ブランチの片付けの面（§24.69）。</summary>
public sealed partial class BranchCleanupViewModel(IEnumerable<BranchCleanupRowViewModel> rows) : CleanupViewModel<BranchCleanupRowViewModel>(rows)
{
    /// <summary>取り込まれていないもの（上流が消えた・動いていないだけ）も <c>-D</c> で消すか。既定は消さない——選んでも飛ばす。</summary>
    [ObservableProperty] private bool _forceUnmerged;
    [ObservableProperty] private bool _isInspecting = true;

    partial void OnForceUnmergedChanged(bool value) => Refresh();

    /// <summary>PR で取り込まれたものは <see cref="ForceUnmerged"/> でなくても消す。</summary>
    protected override bool WillRemove(BranchCleanupRowViewModel row) => ForceUnmerged || row.IsMerged || row.IsLanded;

    protected override bool Preselects(BranchCleanupRowViewModel row)
        => GitBranchCleanup.Preselect(row.Reasons, row.CanClean, row.HasOpenPullRequest);

    protected override string Describe(IReadOnlyList<BranchCleanupRowViewModel> remove, int skipped) => remove.Count == 0
        ? (skipped > 0 ? $"取り込まれていないものが {skipped} 本（消すには下の印を付ける）" : "消すブランチを選んでください")
        : $"{remove.Count} 本を削除します" + (skipped > 0 ? $"（取り込まれていない {skipped} 本は残します）" : "");
}
