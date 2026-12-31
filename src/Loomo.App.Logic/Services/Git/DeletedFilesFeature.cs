using System.IO;

namespace sk0ya.Loomo.App.Services;

/// <summary>
/// 消えたファイルを探して戻す（§24.94）。ツリーにもタブにも無いものへの入口。
/// パレットに消したファイルを新しい順に並べ（名前で絞るのはパレットの検索）、選ぶと消す直前の版でできることを並べる。
/// </summary>
internal sealed class DeletedFilesFeature(
    GitService git, GitSessionViewModel gitSession, IRoomEditors editors, IRoomPalette palette, IRoomPanes panes)
{
    private const string Category = "消えたファイル";

    /// <summary>パレット「Git: 消えたファイルを探す…」。</summary>
    public async void Open()
    {
        if (git.RootPath is not { Length: > 0 } root)
        {
            ToastService.Info("Git のリポジトリを開いていません。");
            return;
        }
        IReadOnlyList<PaletteCommand> loading = [new PaletteCommand(Category, "消したファイルを履歴から探しています…", () => { })];
        palette.ShowList(loading);
        IReadOnlyList<GitDeletedFile> deleted;
        try
        {
            deleted = await git.History.GetDeletedFilesAsync();
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or IOException)
        {
            deleted = [];
        }
        // 消したあとで作り直したもの（今ある）は「消えたファイル」ではない。
        var now = DateTimeOffset.Now;
        var items = deleted
            .Where(file => !File.Exists(Path.Combine(root, file.Path.Replace('/', Path.DirectorySeparatorChar))))
            .Select(file => new PaletteCommand(Category, file.Path, () => OpenActions(root, file))
            {
                Detail = Detail(file, now),
            })
            .ToList();
        if (items.Count == 0)
            items.Add(new PaletteCommand(Category, "消したファイルは見つかりませんでした（直近 300 回の削除まで見ています）", () => { }));
        if (palette.IsShowing(loading))
            palette.ShowList(items);
    }

    private static string Detail(GitDeletedFile file, DateTimeOffset now)
        => $"{file.ShortHash} で消した{(file.Date is { } at ? $"（{RelativeAgeText.Of(now - at)}・{at.LocalDateTime:yyyy-MM-dd}）" : "")}" +
           $"{Environment.NewLine}{file.Author}  {file.Subject}";

    private void OpenActions(string root, GitDeletedFile file)
    {
        var detail = Detail(file, DateTimeOffset.Now);
        PaletteCommand Act(string label, Action run, string? note = null)
            => new(Category, label, run) { Detail = note is null ? $"{file.Path}{Environment.NewLine}{detail}" : $"{file.Path}{Environment.NewLine}{note}" };
        palette.ShowList([
            Act("消す直前の版を開く（読み取り専用）", () => _ = OpenRevisionAsync(file)),
            Act("作業ツリーへ戻す", () => _ = RestoreAsync(root, file),
                $"消す直前（{file.ShortHash}^）の内容で作り直し、ステージする（git checkout {file.ShortHash}^ -- {file.Path}）"),
            Act("消したコミットを Git ペインで見る", () => _ = RevealDeletingCommitAsync(file)),
        ]);
    }

    private async Task OpenRevisionAsync(GitDeletedFile file)
    {
        var result = await git.Diffs.GetFileAtRevisionAsync(file.RevisionBefore, file.Path);
        if (!result.Success)
        {
            ToastService.Error($"消す直前の版を読めませんでした: {result.Message}");
            return;
        }
        // 過去の版なので保存先は無い。戻すなら「作業ツリーへ戻す」
        await editors.OpenCopyAsync(
            $"{Path.GetFileNameWithoutExtension(file.Path)}@{file.ShortHash}^{Path.GetExtension(file.Path)}", result.Output);
    }

    private async Task RestoreAsync(string root, GitDeletedFile file)
    {
        var fullPath = Path.Combine(root, file.Path.Replace('/', Path.DirectorySeparatorChar));
        if (File.Exists(fullPath))
        {
            ToastService.Warning($"{file.Path} は今あるので戻しません（上書きしない）。");
            return;
        }
        var result = await git.Diffs.RestoreFileAtRevisionAsync(file.RevisionBefore, file.Path);
        if (!result.Success)
        {
            ToastService.Error($"戻せませんでした: {result.Message}");
            return;
        }
        ToastService.Info($"{file.Path} を {file.ShortHash}^ の内容で戻しました（ステージ済み）。");
        await editors.OpenAtAsync(fullPath, line: 0, column: 0);
    }

    private async Task RevealDeletingCommitAsync(GitDeletedFile file)
    {
        panes.EnsureVisible(PaneKind.Git);
        await gitSession.SelectCommitAsync(file.Hash);
        panes.Focus(PaneKind.Git);
    }
}
