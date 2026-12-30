namespace sk0ya.Loomo.App.Views;
/// <summary>ShellWindow: ワークスペースの一覧の操作のうち、部屋でしかできないものの受け口——生きている FolderTree を要するフォルダーの取り除き。一覧そのものは箱の帯が持つ。</summary>
public partial class ShellWindow {
    private void HookWorkspaceSwitcher() {
        _vm.FolderTree.OpenFolderRequested += (_, _) => _vm.Workspaces.OpenFolderCommand.Execute(null);
        // アクティブなワークスペースのフォルダー削除は、生きているツリー（WorkspaceService）を通す。
        // スナップショットへの反映は RootStateChanged → SaveActiveWorkspaceSnapshot の既存経路に乗る。
        _vm.Workspaces.FolderRemoveRequested += (_, path) => _vm.FolderTree.RemoveFolderFromWorkspace(path);
    }
    private RemovedWorkspacesFeature? _removedWorkspaces;
    private RemovedWorkspacesFeature RemovedWorkspaces => _removedWorkspaces ??= new RemovedWorkspacesFeature(_vm.Workspaces, this);
}
