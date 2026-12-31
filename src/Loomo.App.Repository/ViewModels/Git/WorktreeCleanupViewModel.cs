using CommunityToolkit.Mvvm.ComponentModel;

namespace sk0ya.Loomo.App.ViewModels;

/// <summary>ワークツリーの片付けの 1 行（§24.55）。大きさと最後のコミットは裏で数え終わったら入る。</summary>
public sealed partial class WorktreeCleanupRowViewModel : CleanupRowViewModel
{
    private readonly DateTime _nowUtc;

    public WorktreeCleanupRowViewModel(GitWorktreeInfo worktree, DateTime? roomLastUsedUtc, DateTime nowUtc)
    {
        Worktree = worktree;
        RoomLastUsedUtc = roomLastUsedUtc;
        _nowUtc = nowUtc;
        CanClean = GitWorktreeCleanup.CanClean(worktree);
        BlockedReason = GitWorktreeCleanup.BlockedReason(worktree);
        _isMeasuring = CanClean && worktree.Exists;
        Recompute();
    }

    public GitWorktreeInfo Worktree { get; }

    /// <summary>このワークツリーの部屋（ワークスペース）を最後に開いた時刻。部屋が無ければ null。</summary>
    public DateTime? RoomLastUsedUtc { get; }

    public bool HasRoom => RoomLastUsedUtc is not null;

    public override bool CanClean { get; }
    public string? BlockedReason { get; }

    public GitWorktreeUsage? Usage { get; private set; }

    [ObservableProperty] private bool _isMeasuring;
    [ObservableProperty] private string _sizeText = "";
    [ObservableProperty] private string _lastActivityText = "";

    public string Name => Worktree.DisplayName;
    public string ChangesText => Worktree.IsDirty ? $"±{Worktree.ChangeCount}" : "";

    internal void ApplyUsage(GitWorktreeUsage usage)
    {
        Usage = usage;
        MarkMeasureFinished();
    }

    internal void MarkMeasureFinished()
    {
        IsMeasuring = false;
        Recompute();
    }

    private void Recompute()
    {
        SizeText = IsMeasuring ? "数えています…" : GitWorktreeCleanup.FormatSize(Usage?.SizeBytes);
        LastActivityText = GitWorktreeCleanup.FormatAgo(GitWorktreeCleanup.LastActivity(Usage, RoomLastUsedUtc), _nowUtc);
        var reasons = GitWorktreeCleanup.Reasons(Worktree, Usage, RoomLastUsedUtc, _nowUtc);
        IsCandidate = reasons != GitWorktreeCleanupReason.None;
        ReasonText = BlockedReason ?? GitWorktreeCleanup.ReasonText(reasons, Usage?.MergedInto);
    }
}

/// <summary>ワークツリーの片付けの面（§24.55）。</summary>
public sealed partial class WorktreeCleanupViewModel(IEnumerable<WorktreeCleanupRowViewModel> rows) : CleanupViewModel<WorktreeCleanupRowViewModel>(rows)
{
    /// <summary>未コミットの変更があるものも消してよいか（既定は消さない——選んでも飛ばす）。</summary>
    [ObservableProperty] private bool _discardChanges;

    /// <summary>数え終わったか（見出しの「数えています」を消す）。</summary>
    [ObservableProperty] private bool _isMeasuring = true;

    partial void OnDiscardChangesChanged(bool value) => Refresh();

    protected override bool WillRemove(WorktreeCleanupRowViewModel row) => DiscardChanges || !row.Worktree.IsDirty;

    protected override bool Preselects(WorktreeCleanupRowViewModel row) => row.CanClean && row.IsCandidate && !row.Worktree.IsDirty;

    protected override string Describe(IReadOnlyList<WorktreeCleanupRowViewModel> remove, int skipped) => remove.Count == 0
        ? (skipped > 0 ? $"未コミットの変更があるものが {skipped} 件（消すには下の印を付ける）" : "消すワークツリーを選んでください")
        : $"{remove.Count} 件・{GitWorktreeCleanup.FormatSize(remove.Sum(r => r.Usage?.SizeBytes ?? 0))} を空けます"
          + (skipped > 0 ? $"（未コミットの変更がある {skipped} 件は残します）" : "");
}
