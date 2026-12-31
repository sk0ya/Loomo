namespace sk0ya.Loomo.App.Services;

/// <summary>消したワークツリーを、未コミットの変更ごと戻す（§24.134）。退避してあるものをパレットに並べ、選ぶと元の場所に作り直す。</summary>
internal sealed class RemovedWorktreesFeature(GitService git, GitSessionViewModel gitSession, IRoomPalette palette)
{
    private const string Category = "消したワークツリー";

    /// <summary>パレット「Git: 消したワークツリーを戻す…」と Git ペインの「⋯」。</summary>
    public async void Open()
    {
        if (git.RootPath is not { Length: > 0 })
        {
            ToastService.Info("Git のリポジトリを開いていません。");
            return;
        }
        var now = DateTimeOffset.Now;
        var items = (await git.Worktrees.ListBackupsAsync())
            .Select(backup => new PaletteCommand(Category, backup.Branch ?? System.IO.Path.GetFileName(backup.Path),
                () => _ = RestoreAsync(backup))
            {
                Detail = $"削除: {RelativeAgeText.Of(now - backup.RemovedAt)}{Environment.NewLine}{backup.Path}",
            })
            .ToList();
        if (items.Count == 0)
            items.Add(new PaletteCommand(Category, "戻せるワークツリーはありません（未コミットの変更ごと消したものを 30 日残します）", () => { }));
        palette.ShowList(items);
    }

    private async Task RestoreAsync(GitWorktreeBackup backup)
    {
        var result = await git.Worktrees.RestoreBackupAsync(backup);
        if (result.Success)
            ToastService.Success($"ワークツリーを戻しました: {backup.Path}");
        else
            ToastService.Error($"ワークツリーを戻せませんでした: {result.Message}");
        await gitSession.RefreshWorktreesAsync();
    }
}
