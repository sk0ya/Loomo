using System.Windows.Controls;
using System.Windows.Input;
using sk0ya.Loomo.App.ViewModels;

namespace sk0ya.Loomo.App.Services;

internal sealed record FolderTreeKeyboardActions(
    Func<FileNodeViewModel?, IReadOnlyList<FileNodeViewModel>> CurrentSelection,
    Action SelectAllVisibleNodes,
    Action<TreeView> OpenSelectedContextMenu,
    Action ClearMultiSelection,
    Action<TreeView, int> MoveVisibleSelection,
    Action<TreeView, Key> RaiseKey,
    Action<FileNodeViewModel> Activate,
    Action<bool> GoToEdge);

/// <summary>フォルダーツリーのショートカットと Vim 風移動キーを解釈して View の操作へ渡す。</summary>
internal sealed class FolderTreeKeyboardController(FileCommands commands, FolderTreeKeyboardActions actions)
{
    private bool _pendingG;

    public bool HandleKeyDown(
        TreeView tree,
        KeyEventArgs e,
        bool hasMultiSelection)
    {
        var modifiers = e.KeyboardDevice.Modifiers;
        var wasPendingG = _pendingG;
        _pendingG = false;

        var node = tree.SelectedItem as FileNodeViewModel;
        if (commands.HandleKey(e.Key, modifiers, node, () => actions.CurrentSelection(node)))
            return true;
        if (e.Key == Key.A && (modifiers & (ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Windows)) == ModifierKeys.Control)
        {
            actions.SelectAllVisibleNodes();
            return true;
        }

        // Ctrl/Alt/Win 付きの組み合わせは対象外。上位（ウィンドウ）のショートカットへ通す。
        if ((modifiers & (ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Windows)) != 0)
            return false;

        // F10 は WPF では Key.System（実キーは SystemKey）で届く。e.Key だけを見ると Shift+F10 が
        // 一度も当たらず、TreeView 自身の空き領域メニューが開いていた。メニューキー（Apps）も同じ扱い。
        var isShiftF10 = (modifiers & ModifierKeys.Shift) != 0
            && (e.Key == Key.F10 || (e.Key == Key.System && e.SystemKey == Key.F10));
        if (isShiftF10 || (e.Key == Key.Apps && modifiers == ModifierKeys.None))
        {
            actions.OpenSelectedContextMenu(tree);
            return true;
        }

        // ツリーの移動キーは複数選択を解除し、通常の単一選択へ戻す。
        if (hasMultiSelection && ShouldClearMultiSelection(e.Key))
            actions.ClearMultiSelection();

        switch (e.Key)
        {
            case Key.J:
                actions.MoveVisibleSelection(tree, 1);
                return true;
            case Key.K:
                actions.MoveVisibleSelection(tree, -1);
                return true;
            case Key.H:
                actions.RaiseKey(tree, Key.Left);
                return true;
            case Key.L:
            case Key.Enter:
                if (tree.SelectedItem is FileNodeViewModel { IsDirectory: false } file)
                    actions.Activate(file);
                else
                    actions.RaiseKey(tree, Key.Right);
                return true;
            case Key.G:
                if ((modifiers & ModifierKeys.Shift) != 0)
                    actions.GoToEdge(true);
                else if (wasPendingG)
                    actions.GoToEdge(false);
                else
                    _pendingG = true;
                return true;
            case Key.Home:
                actions.GoToEdge(false);
                return true;
            case Key.End:
                actions.GoToEdge(true);
                return true;
            default:
                return false;
        }
    }

    private static bool ShouldClearMultiSelection(Key key)
        => key is Key.J or Key.K or Key.H or Key.L or Key.Enter or Key.G
            or Key.Up or Key.Down or Key.Left or Key.Right or Key.Home or Key.End
            or Key.PageUp or Key.PageDown;
}
