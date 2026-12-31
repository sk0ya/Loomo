using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using sk0ya.Loomo.App.Services.Infrastructure;
using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.Services;

namespace sk0ya.Loomo.App.Services;

/// <summary>コミット変更ファイル一覧の選択対象、差分・オープン操作、メニュー可否を反映する。</summary>
internal sealed class GitCommitFileInteractionPresenter
{
    private readonly TreeView _fileList;
    private readonly Func<GitSessionViewModel?> _getViewModel;

    internal GitCommitFileInteractionPresenter(
        TreeView fileList,
        Func<GitSessionViewModel?> getViewModel)
    {
        _fileList = fileList;
        _getViewModel = getViewModel;
    }

    internal CommitFileNode? SelectedFile
        => _fileList.SelectedItem is CommitFileNode { IsDirectory: false } node ? node : null;

    internal void OnDoubleClick(MouseButtonEventArgs e)
    {
        if (_getViewModel() is { } vm && SelectedFile?.NavigatePath is { } path)
        {
            e.Handled = true;
            vm.RequestChangedFileDiffWindow(path);
        }
    }

    /// <summary>変更ファイルの右クリックの並び。ファイルの行の上（かキーボード）でだけ出す。</summary>
    internal IEnumerable<MenuRow?> Rows(ContextMenuEventArgs e, GitCommitMenu commit)
    {
        var onRow = e.CursorLeft < 0 || WpfTreeTraversal.FindAncestor<TreeViewItem>(e.OriginalSource as DependencyObject) is not null;
        if (!onRow || _getViewModel() is not { } vm || SelectedFile?.NavigatePath is not { } path)
            return [];
        return
        [
            new("差分を別ウィンドウで表示", () => vm.RequestChangedFileDiffWindow(path)) { Bold = true },
            new("エディタで開く", () => vm.OpenChangedFileAsync(path)),
            new("パスをコピー", () => ClipboardText.Set(path)),
            // 履歴を書き換える操作なので区切って最後に置く（§24.62）。
            MenuRow.Separator,
            commit.UncommitTarget is null ? null
                : new("このコミットから外す（作業ツリーへ戻す）…", () => commit.UncommitFilesAsync(SelectedPaths())),
        ];
    }

    /// <summary>選んでいる行のファイル。フォルダーなら、その下のファイル全部。</summary>
    internal IReadOnlyList<string> SelectedPaths()
    {
        if (_fileList.SelectedItem is not CommitFileNode node)
            return [];
        var paths = new List<string>();
        Collect(node);
        return paths;

        void Collect(CommitFileNode n)
        {
            if (n.NavigatePath is { } path)
                paths.Add(path);
            foreach (var child in n.Children)
                Collect(child);
        }
    }
}
