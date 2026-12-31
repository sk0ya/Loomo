namespace sk0ya.Loomo.App.Services;

/// <summary>ワークスペース一覧の絞り込みと並び：ピン留め → 最後に使った順。ワークツリーの部屋は本体の部屋の直下へ畳む（§24.17.1）。</summary>
internal static class WorkspaceListOrder
{
    /// <summary>見せる順の部屋と、畳んで（字下げして）出すか。</summary>
    public static IReadOnlyList<(WorkspaceEntryViewModel Entry, bool IsNested)> Arrange(IEnumerable<WorkspaceEntryViewModel> workspaces, string filter)
    {
        var terms = filter.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var matched = workspaces
            .Where(w => terms.All(t => w.Label.Contains(t, StringComparison.OrdinalIgnoreCase) || w.RootPath.Contains(t, StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(w => w.IsPinned)
            .ThenByDescending(w => w.LastUsedUtc)
            .ToList();
        // 親は「本体のワークツリーをルートに持つ部屋」。目印はパスなので、親の部屋が後から作られても畳める。
        // 本体が絞り込みで外れたら上の階層へ出す。
        bool IsChildOf(WorkspaceEntryViewModel child, WorkspaceEntryViewModel parent)
            => child != parent && child.WorktreeOf is { } main && FilePathRelations.AreEqual(parent.RootPath, main);
        var rows = matched.Where(w => !matched.Any(parent => IsChildOf(w, parent)))
            .SelectMany(top => matched.Where(w => IsChildOf(w, top)).Select(child => (child, true)).Prepend((top, false)))
            .ToList();
        // 親子が入れ子になった（本来作らない形の）保存でも、行を落とさない。
        rows.AddRange(matched.Except(rows.Select(row => row.Item1)).ToList().Select(orphan => (orphan, false)));
        return rows;
    }
}
