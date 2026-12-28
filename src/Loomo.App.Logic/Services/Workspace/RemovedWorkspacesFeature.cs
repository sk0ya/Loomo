namespace sk0ya.Loomo.App.Services;

/// <summary>一覧から削除したワークスペースを、タブ・レイアウト・未保存の編集ごと戻す（§24.135）。</summary>
internal sealed class RemovedWorkspacesFeature(WorkspaceListViewModel workspaces, IRoomPalette palette)
{
    private const string Category = "削除したワークスペース";

    /// <summary>パレット「削除したワークスペースを戻す…」。</summary>
    public void Open()
    {
        var now = DateTime.UtcNow;
        var items = workspaces.RemovedWorkspaces()
            .Select(removed => new PaletteCommand(Category, removed.Label, () => Restore(removed))
            {
                Detail = $"削除: {RelativeAgeText.Of(now - removed.RemovedUtc)}{Environment.NewLine}{removed.Summary.RootPath}",
            })
            .ToList();
        if (items.Count == 0)
            items.Add(new PaletteCommand(Category, "戻せるワークスペースはありません（削除から 30 日残します）", () => { }));
        palette.ShowList(items);
    }

    private void Restore(RemovedWorkspace removed)
    {
        if (!System.IO.Directory.Exists(removed.Summary.RootPath))
            ToastService.Warning($"フォルダーがありません: {removed.Summary.RootPath}");
        else if (!workspaces.RestoreRemoved(removed))
            ToastService.Error($"ワークスペース「{removed.Label}」を戻せませんでした。");
    }
}
