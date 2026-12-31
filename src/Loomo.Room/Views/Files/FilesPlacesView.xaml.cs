using sk0ya.Loomo.App.Services;

namespace sk0ya.Loomo.App.Views;

/// <summary>箱のファイル一覧の左の「場所」。DataContext は <see cref="FilesBoardViewModel"/>。</summary>
public partial class FilesPlacesView : UserControl
{
    public FilesPlacesView()
    {
        InitializeComponent();
        MenuRow.Attach(Groups, MenuRows);
    }

    /// <summary>場所を開いた（続きは一覧でする）。</summary>
    public event EventHandler? Opened;

    private FilesBoardViewModel? Board => DataContext as FilesBoardViewModel;

    private void OnPlaceClick(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: FilesPlace place })
            return;
        Board?.OpenPlace(place);
        Opened?.Invoke(this, EventArgs.Empty);
    }

    private IEnumerable<MenuRow?> MenuRows(ContextMenuEventArgs e)
    {
        if (Board is not { } board || e.OriginalSource is not FrameworkElement { DataContext: FilesPlace { Kind: FilesPlaceKind.Workspace } place })
            return [];
        return
        [
            new(place.IsOpen ? "このワークスペースへ移る" : "ワークスペースを開く", () => board.OpenWorkspace(place.FullPath)) { Enabled = !place.IsMissing },
            new("エクスプローラーで開く", () => FileExplorerLauncher.OpenInExplorer(place.FullPath)) { Enabled = !place.IsMissing },
        ];
    }
}
