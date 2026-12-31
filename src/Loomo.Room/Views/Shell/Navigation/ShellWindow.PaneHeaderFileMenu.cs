using System.IO;
using System.Windows;
using System.Windows.Controls;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.App.ViewModels;

namespace sk0ya.Loomo.App.Views;

/// <summary>ShellWindow: エディタペインの見出し（見ているファイルのパス）の右クリックに足す、ファイルの操作。
/// 項目の名前と入れ子（「パスをコピー」「ペインへ送る」「Git」）はフォルダーツリーの右クリックと揃える。
/// 操作はツリー・ファイル一覧と同じ経路（<see cref="FolderTreeViewModel"/> のパス指定版）へ流し、挙動を分けない。
/// 実在しないファイルでは「名前の変更」「削除」「Git」を出さない。</summary>
public partial class ShellWindow {
    private void AddEditorFileMenuItems(ContextMenu menu, TabEntryViewModel tab) {
        if (!tab.HasRealFile || tab.FilePath is not { Length: > 0 } path)
            return;
        var exists = File.Exists(path);
        var item = new FileItem(path);

        menu.Items.Add(new Separator());
        AddEditorFileItem(menu, "エクスプローラーで表示", () => _vm.Tabs.RevealInExplorerCommand.Execute(tab));

        var send = AddEditorFileSubmenu(menu, "ペインへ送る");
        AddEditorFileItem(send, "ターミナル", () => _vm.FolderTree.RequestSetInTerminal(item),
            enabled: exists);
        AddEditorFileItem(send, "ファイル一覧", () => _vm.FolderTree.RequestRevealInFilesPane(item),
            enabled: exists);
        AddEditorFileItem(send, "Viewer", () => OpenPathInViewer(path), enabled: exists);

        menu.Items.Add(new Separator());
        var copy = AddEditorFileSubmenu(menu, "パスをコピー");
        AddEditorFileItem(copy, "フルパス", () => ClipboardText.Set(path));
        AddEditorFileItem(copy, "相対パス", () => ClipboardText.Set(_workspace.ToDisplayPath(path)),
            enabled: _workspace.Contains(path));
        AddEditorFileItem(copy, "名前", () => ClipboardText.Set(Path.GetFileName(path)));

        if (!exists)
            return;
        menu.Items.Add(new Separator());
        AddEditorFileItem(menu, "名前の変更", () => RenameEditorFile(item));
        AddEditorFileItem(menu, "削除", () => DeleteEditorFile(item));
        if (_vm.FolderTree.CanGit(path)) {
            var git = AddEditorFileSubmenu(menu, "Git");
            AddEditorFileItem(git, "履歴を表示", () => _vm.FolderTree.RequestGitHistory(item));
            AddEditorFileItem(git, "Git Blame", () => _vm.FolderTree.RequestGitBlame(item));
        }
    }

    private static void AddEditorFileItem(ItemsControl parent, string header, Action run, bool enabled = true) {
        var item = new MenuItem { Header = header, IsEnabled = enabled };
        item.Click += (_, _) => run();
        parent.Items.Add(item);
    }

    private static MenuItem AddEditorFileSubmenu(ItemsControl parent, string header) {
        var item = new MenuItem { Header = header };
        parent.Items.Add(item);
        return item;
    }

    private void RenameEditorFile(FileItem file) {
        if (InputDialog.Prompt(this, "名前の変更", "新しい名前を入力:", file.Name, selectNameOnly: true) is not { } newName)
            return;
        try { _vm.FolderTree.RenameEntry(file, newName); }
        catch (InvalidOperationException ex) { ToastService.Error(ex.Message); }
    }

    private void DeleteEditorFile(FileItem file) {
        if (!FileCommands.ConfirmDelete(this, [file]))
            return;
        try { _vm.FolderTree.DeleteEntry(file); }
        catch (InvalidOperationException ex) { ToastService.Error(ex.Message); }
    }
}
