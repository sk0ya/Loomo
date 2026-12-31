using System.IO;

namespace sk0ya.Loomo.App.Views;

/// <summary>箱のファイル一覧の 1 枚：頭の行の左端にワークスペースの名前を置いた一覧（<see cref="FilesColumnView"/>）。</summary>
public partial class FilesBoardCell : UserControl
{
    private FilesBoardViewModel? _board;
    private DateTime _menuClosedAt;

    public FilesBoardCell()
    {
        InitializeComponent();
        Host.Children.Remove(NameButton);
        ColumnView.Lead = NameButton;
        NameMenu.Closed += (_, _) => _menuClosedAt = DateTime.UtcNow;
        NameButton.ContextMenuOpening += (_, e) =>
        {
            e.Handled = true;   // 右クリックでも同じものを出す（空のメニューを開かない）
            OpenMenu();
        };
    }

    internal FilesColumnView View => ColumnView;
    internal FilesBoardColumn Column { get; private set; } = null!;

    internal void Show(FilesBoardViewModel board, FilesBoardColumn column)
    {
        (_board, Column) = (board, column);
        DataContext = NameButton.DataContext = column;   // 名前は一覧の行の中に置くので、受け継がせず直に渡す
        ColumnView.DataContext = column.Content;
    }

    private void OnNameClick(object sender, RoutedEventArgs e)
    {
        if (!Services.PopupReopenPolicy.WasClosedRecently(_menuClosedAt, DateTime.UtcNow))
            OpenMenu();
    }

    /// <summary>開いているワークスペースと、開いていないワークスペース。複数のフォルダーを持つなら、いまのワークスペースのフォルダーも続けて並べる。</summary>
    private void OpenMenu()
    {
        if (_board is not { } board)
            return;
        NameMenu.Items.Clear();
        foreach (var tab in board.Tabs)
            Add(NameMenu, tab.Label, tab.Folder, tab.Folder == Column.Tab.Folder, () => board.Choose(Column, tab));
        if (board.ClosedTabs.Count > 0)
        {
            var closed = new MenuItem { Header = Services.FilesPlaces.ClosedWorkspaces };
            foreach (var tab in board.ClosedTabs)
                Add(closed, tab.Label, tab.Folder, tab.Folder == Column.Tab.Folder, () => board.Choose(Column, tab));
            NameMenu.Items.Add(closed);
        }
        if (Column.Tab.Folders.Count > 1)
        {
            NameMenu.Items.Add(new Separator());
            foreach (var folder in Column.Tab.Folders)
                Add(NameMenu, Path.GetFileName(Path.TrimEndingDirectorySeparator(folder)), folder, false, () => Column.Content.Navigate(folder));
        }
        NameMenu.PlacementTarget = NameButton;
        NameMenu.Placement = PlacementMode.Bottom;
        NameMenu.IsOpen = true;

        void Add(ItemsControl menu, string label, string path, bool current, Action run)
        {
            var item = new MenuItem { Header = new TextBlock { Text = label }, ToolTip = path, IsChecked = current };   // 名前の「_」をアクセスキーにしない
            item.Click += (_, _) => run();
            menu.Items.Add(item);
        }
    }
}
