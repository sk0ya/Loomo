namespace sk0ya.Loomo.App.Views;

/// <summary>ツリーの行の種類と、右クリックメニューの項目（<c>Tag</c> の印）を出すかの判定（純ロジック）。</summary>
internal static class GitTreeMenuKind
{
    public const string Branch = "branch";
    public const string Worktree = "worktree";
    public const string Tag = "tag";
    public const string Submodule = "submodule";

    /// <summary>ブランチの行に付く「ワークツリー」の下位メニュー（置いているときだけ）。</summary>
    public const string BranchWorktree = "branch-worktree";

    public static string? Of(BranchTreeNode node)
        => node.Branch is not null ? Branch
            : node.Tag is not null ? Tag
            : node.Submodule is not null ? Submodule
            : node.IsWorktreeItem ? Worktree
            : null;

    public static bool IsVisible(string? itemTag, string kind, bool branchHasWorktree) => itemTag switch
    {
        null => kind == Branch,
        BranchWorktree => kind == Branch && branchHasWorktree,
        _ => itemTag == kind,
    };
}
