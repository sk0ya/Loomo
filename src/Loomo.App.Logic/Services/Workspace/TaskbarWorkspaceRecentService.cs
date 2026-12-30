using System.IO;
using System.Windows;
using System.Windows.Shell;
using System.Windows.Threading;
using sk0ya.Loomo.App.ViewModels;

namespace sk0ya.Loomo.App.Services;

/// <summary>ワークスペースを Windows タスクバーの「最近使った項目」に登録する。画面には何も出ない仕事なのに、シェルとの
/// やり取りで起動時に 50ms ほど UI スレッドを使うので、手が空いてから（初フレームと復元の後に）行う。</summary>
public sealed class TaskbarWorkspaceRecentService
{
    private JumpList? _jumpList;

    public void AddRecent(WorkspaceSnapshot workspace) =>
        Application.Current?.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () => Register(workspace));

    private void Register(WorkspaceSnapshot workspace)
    {
        var folder = workspace.RootPath;
        var applicationPath = LoomoExecutables.AppPath;
        if (Application.Current is not { } application || string.IsNullOrWhiteSpace(folder)
            || !Directory.Exists(folder) || string.IsNullOrWhiteSpace(applicationPath))
            return;

        try
        {
            if (_jumpList is null)
            {
                var jumpList = new JumpList { ShowRecentCategory = true };
                JumpList.SetJumpList(application, jumpList);
                _jumpList = jumpList;
            }

            folder = Path.GetFullPath(folder);
            var title = string.IsNullOrWhiteSpace(workspace.CustomName)
                ? WorkspaceListViewModel.DisplayName(folder)
                : workspace.CustomName!;

            JumpList.AddToRecentCategory(new JumpTask
            {
                ApplicationPath = applicationPath,
                Arguments = StartupArguments.FormatWorkspaceArgument(folder),
                Description = $"Loomo で {folder} を開く",
                IconResourcePath = applicationPath,
                IconResourceIndex = 0,
                Title = title,
                WorkingDirectory = folder
            });
        }
        catch
        {
            // Jump List は OS／シェル側の状態に左右されるため、失敗しても本体の操作を妨げない。
        }
    }
}
