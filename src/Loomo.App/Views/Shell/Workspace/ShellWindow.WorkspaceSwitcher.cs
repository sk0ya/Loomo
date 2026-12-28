namespace sk0ya.Loomo.App.Views;
/// <summary>ShellWindow: タイトルバーのワークスペース切替ポップアップの開閉と、中身（<see cref="WorkspaceSwitcherView"/>）から上がってくる「ウィンドウ側でしかできない操作」の受け口——削除の確認と、生きている FolderTree を要するフォルダーの取り除き。</summary>
public partial class ShellWindow {
    /// <summary>部屋がまだ一つも無いうちは、空の一覧を挟まずフォルダーの選択へ直行する（初回起動の入口）。</summary>
    private void OnTitleBarWorkspaceClick(object sender, RoutedEventArgs e) {
        if (_vm.Workspaces.Workspaces.Count == 0) {
            _vm.Workspaces.OpenFolderCommand.Execute(null);
            return;
        }
        TogglePopup(WorkspacePopup, WorkspaceSwitcher.PrepareForOpen);
    }
    /// <summary>開始画面（StartScreenViewModel）が出たら主のボタンへ焦点を置き、Enter で開けるようにする。</summary>
    private void OnStartScreenVisibleChanged(object sender, DependencyPropertyChangedEventArgs e) {
        if (e.NewValue is true)
            _ = Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() => StartScreenOpenFolderButton.Focus()));
    }
    private void HookWorkspaceSwitcher() {
        // 開始画面の「空のファイルに書く」→ 下の無題タブへ。ツリーの空表示の「フォルダーを開く…」→ 開始画面と同じ入口。
        _vm.StartScreen.WriteRequested += (_, _) => _activeEditorTab?.Control.Focus();
        _vm.FolderTree.OpenFolderRequested += (_, _) => _vm.Workspaces.OpenFolderCommand.Execute(null);
        WorkspaceSwitcher.CloseRequested += (_, _) => WorkspacePopup.IsOpen = false;
        WorkspaceSwitcher.RemoveRequested += (_, entry) => RemoveWorkspaceWithConfirm(entry);
        // アクティブなワークスペースのフォルダー削除は、生きているツリー（WorkspaceService）を通す。
        // スナップショットへの反映は RootStateChanged → SaveActiveWorkspaceSnapshot の既存経路に乗る。
        _vm.Workspaces.FolderRemoveRequested += (_, path) => _vm.FolderTree.RemoveFolderFromWorkspace(path);
        TrackPopupClose(WorkspacePopup);
    }
    private RemovedWorkspacesFeature? _removedWorkspaces;
    private RemovedWorkspacesFeature RemovedWorkspaces => _removedWorkspaces ??= new RemovedWorkspacesFeature(_vm.Workspaces, this);

    /// <summary>一覧からの削除。フォルダ自体は消さないが、そのワークスペースのタブ・レイアウトの保存状態は
    /// 外れるので確認する（30 日のあいだ戻せる・§24.135）。最後の1つは常にアクティブが要るため削除できない。</summary>
    private void RemoveWorkspaceWithConfirm(WorkspaceEntryViewModel entry) {
        if (!_vm.Workspaces.RemoveWorkspaceCommand.CanExecute(entry)) {
            ToastService.Info("最後のワークスペースは削除できません（常に1つは開いている必要があります）。");
            return;
        }
        var result = LoomoMessageBox.Show( this, $"ワークスペース「{entry.Label}」を一覧から削除しますか？\n" +
            "フォルダ自体は削除されません。\nタブ・レイアウト・未保存の編集は、30 日のあいだパレットの「削除したワークスペースを戻す…」で戻せます。", "ワークスペースの削除", MessageBoxButton.OKCancel, MessageBoxImage.Warning);
        if (result == MessageBoxResult.OK)
            _vm.Workspaces.RemoveWorkspaceCommand.Execute(entry);
    }
}
