using sk0ya.Loomo.App.ViewModels;

namespace sk0ya.Loomo.App.Services;

/// <summary>エクスプローラーとファイル一覧の、ファイルを落とせる側。中どうしは移動、外（Windows のエクスプローラーなど）からはコピー。
/// Ctrl でコピー、Shift で移動に変えられる。</summary>
internal static class FileDropTarget
{
    public static void Attach(ItemsControl list, FileCommands commands)
    {
        list.DragOver += (_, e) =>
        {
            e.Effects = Resolve(list, e, out string? _, out IReadOnlyList<string> _);
            e.Handled = true;
        };
        list.Drop += (_, e) =>
        {
            e.Handled = true;
            if (Resolve(list, e, out var directory, out var sources) is var effect and not DragDropEffects.None && sources.Count > 0)
                commands.PasteInto(directory!, sources, move: effect == DragDropEffects.Move);
        };
    }

    private static DragDropEffects Resolve(ItemsControl list, DragEventArgs e, out string? directory, out IReadOnlyList<string> sources)
    {
        directory = null;
        sources = [];
        if (!e.Data.GetDataPresent(DataFormats.FileDrop) || list.DataContext is not FileOperationsViewModel vm
            || (directory = vm.DropTargetFor(
                ItemsFileDragSource.RowOf(e.OriginalSource as DependencyObject)?.DataContext as IFileItem)) is null)
            return DragDropEffects.None;
        sources = FileDragDrop.TryGetPaths(e.Data);
        var target = directory;
        var inside = ItemsFileDragSource.IsMoving;
        var copy = (e.KeyStates & DragDropKeyStates.ControlKey) != 0;
        // フォルダーを自身／配下へは不可（無限再帰）。同じフォルダーへの移動は何も起きないので受けない。
        if (sources.Any(source => Directory.Exists(source) && FilePathRelations.IsSameOrAncestorOf(source, target)
                || inside && !copy && FilePathRelations.AreEqual(Path.GetDirectoryName(source), target)))
            return DragDropEffects.None;
        return !copy && (inside || (e.KeyStates & DragDropKeyStates.ShiftKey) != 0) ? DragDropEffects.Move : DragDropEffects.Copy;
    }
}
