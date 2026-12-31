using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.App.Services.Infrastructure;
using sk0ya.Loomo.App.ViewModels;

namespace sk0ya.Loomo.App.Views;

/// <summary>右クリックメニューとファイル操作のつなぎ。中身は共有の <see cref="FileMenu"/>・<see cref="FileCommands"/>。</summary>
public partial class FolderTreeView
{
    private readonly FileCommands _fileCommands;
    private readonly ContextMenu _menu;

    // 右クリックした項目を選択しておく（後続の操作対象を直感的にする）。空き領域なら何もしない。
    // 複数選択に含まれる項目なら集合を保ち（まとめて操作するため）、集合の外なら単一選択に戻す（Explorer と同じ）。
    private void OnTreeRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject source
            && WpfTreeTraversal.FindAncestor<TreeViewItem>(source) is { } item)
        {
            if (item.DataContext is FileNodeViewModel node && !_multiSelection.Contains(node))
                ClearMultiSelection();
            item.IsSelected = true;
            item.Focus();
        }
    }

    /// <summary>項目の上ならその項目のメニュー、空き領域なら表示中のルートのメニュー。</summary>
    private IEnumerable<MenuRow?> MenuRows(FileNodeViewModel? node)
    {
        if (DataContext is not FolderTreeViewModel vm)
            return [];
        var menu = new FileMenu(vm, _fileCommands, node, node is null ? [] : CurrentSelection(node));
        return node is null ? menu.TreeBackgroundRows(vm) : menu.TreeRows(vm, node);
    }

    private static FileNodeViewModel? NodeAt(object? source)
        => ItemsFileDragSource.RowOf(source as DependencyObject)?.DataContext as FileNodeViewModel;

    /// <summary>Shift+F10・メニューキー：選んでいる行のすぐ下に出す（選択が無ければツリーの空き領域のメニュー）。</summary>
    private void OpenSelectedContextMenu(TreeView tree)
    {
        var node = tree.SelectedItem as FileNodeViewModel;
        var row = node is null ? null : _selectionInteraction.FindContainer(node);
        if (node is not null && row is null)
            return;

        // キーボード移動直後の遅延プレビューが、メニューを出している間にファイルを開いてフォーカスを奪わないようにする。
        _selectionInteraction.StopPendingSelectionPreview();
        _selectionInteraction.SuppressSelectionPreview(() =>
        {
            row?.Focus();
            _menu.PlacementTarget = row?.Template?.FindName("Bd", row) as FrameworkElement ?? (FrameworkElement?)row ?? tree;
            _menu.Placement = row is null ? PlacementMode.Center : PlacementMode.Bottom;
            _menu.IsOpen = MenuRow.Fill(_menu, MenuRows(node));
        });
    }
}
