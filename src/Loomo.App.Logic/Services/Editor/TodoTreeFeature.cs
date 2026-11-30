using System.IO;
using sk0ya.Loomo.App.ViewModels;

namespace sk0ya.Loomo.App.Services;

/// <summary>
/// TODO の一覧（ワークスペースの TODO・FIXME などを集めて、押せばその行へ）。
/// </summary>
internal sealed partial class TodoTreeFeature
{
    private readonly RoomTabs _tabs;
    private readonly ShellViewModel _vm;
    private readonly IWorkspaceService _workspace;
    private readonly IRoomEditors editors;

    private readonly FrameworkElement todoTree;
    private readonly Action focusSelectedEntry;

    /// <param name="todoTree">サイドバーの TODO の一覧（焦点を戻すかの判定）。</param>
    /// <param name="focusSelectedEntry">一覧の選んでいる行へ焦点を戻す。</param>
    public TodoTreeFeature(FrameworkElement todoTree, Action focusSelectedEntry, RoomTabs tabs, ShellViewModel vm, IWorkspaceService workspace, IRoomEditors editors)
    {
        this.todoTree = todoTree;
        this.focusSelectedEntry = focusSelectedEntry;
        _tabs = tabs;
        _vm = vm;
        _workspace = workspace;
        this.editors = editors;
    }

    private EditorTab? _activeEditorTab => _tabs.ActiveEditor;
    private Task OpenFileInNewEditorTabAsync(string path) => editors.OpenFileAsync(path);

    private readonly SemaphoreSlim _todoNavigationGate = new(1, 1);
    private int _todoNavigationVersion;

    /// <summary>連続選択を直列化し、遅れたプレビューが新しい選択の行位置を上書きしないようにする。</summary>
    public async Task NavigateTodoAsync(ContentSearchHit hit, bool preview)
    {
        var version = ++_todoNavigationVersion;
        var keepFocus = preview && todoTree.IsKeyboardFocusWithin;
        await _todoNavigationGate.WaitAsync();
        try
        {
            if (version != _todoNavigationVersion || !_workspace.Contains(hit.FullPath)) return;
            if (!File.Exists(hit.FullPath))
            {
                ToastService.Error("ファイルが見つかりません。TODO 一覧を更新してください。");
                return;
            }
            if (preview) await editors.PreviewAsync(hit.FullPath);
            else await OpenFileInNewEditorTabAsync(hit.FullPath);
            if (version != _todoNavigationVersion || !_workspace.Contains(hit.FullPath)
                || !string.Equals(_activeEditorTab?.Control.FilePath, hit.FullPath, StringComparison.OrdinalIgnoreCase)) return;
            _activeEditorTab?.Control.NavigateTo(hit.Line - 1, Math.Max(0, hit.Column - 1));
            if (keepFocus && todoTree.IsVisible && _vm.TodoTree?.SelectedEntry?.Hit == hit)
                focusSelectedEntry();
        }
        catch (Exception ex) { ToastService.Error($"TODO を開けませんでした: {ex.Message}"); }
        finally { _todoNavigationGate.Release(); }
    }
}
