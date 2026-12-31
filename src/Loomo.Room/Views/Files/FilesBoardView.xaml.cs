using System.Runtime.CompilerServices;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.App.Services.Infrastructure;

namespace sk0ya.Loomo.App.Views;

/// <summary>箱のファイル一覧（§26.10）。<see cref="FilesBoardCell"/> を並びどおりに置く。
/// <para>カラムのビューは中身（<see cref="FilesColumnViewModel"/>）ごとに使い回す：タブを移って戻っても、スクロールと選択が残る。</para></summary>
public partial class FilesBoardView : UserControl
{
    private readonly ConditionalWeakTable<FilesColumnViewModel, FilesBoardCell> _cells = new();
    private FilesBoardViewModel? _board;

    public FilesBoardView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (_board is not null)
                _board.Arranged -= Rebuild;
            _board = DataContext as FilesBoardViewModel;
            if (_board is not null)
            {
                _board.Arranged += Rebuild;
                PlacesColumn.Width = new GridLength(_board.PlacesWidth);
            }
            Rebuild();
        };
        PreviewMouseDown += OnNavigateButton;
        KeyDown += (_, e) =>
        {
            // 絞り込み・住所欄・メニューは、それぞれが先に受け取って閉じる。
            if (e.Key == Key.Escape && !e.Handled)
            {
                e.Handled = true;
                if (!CloseMenus())
                    CloseRequested?.Invoke(this, EventArgs.Empty);
            }
        };
    }

    public event EventHandler? CloseRequested;

    public void FocusList()
    {
        // 窓を出した直後は、まだ並べ終えていない。
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            if (_board?.ActiveColumn is { } active && _cells.TryGetValue(active.Content, out var cell))
                cell.View.FocusList();
            else
                Header.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
        });
    }

    private void OnPlaceOpened(object? sender, EventArgs e) => FocusList();

    private void OnPlacesResized(object sender, DragCompletedEventArgs e)
    {
        if (_board is not null)
            _board.PlacesWidth = PlacesColumn.ActualWidth;
    }

    private bool CloseMenus()
    {
        if (_board?.ActiveColumn?.Content is not { } column || !(column.IsGroupMenuOpen || column.IsDisplayMenuOpen || column.IsColumnSettingsOpen))
            return false;
        column.IsGroupMenuOpen = column.IsDisplayMenuOpen = column.IsColumnSettingsOpen = false;
        return true;
    }

    private void OnClose(object sender, RoutedEventArgs e) => CloseRequested?.Invoke(this, EventArgs.Empty);

    /// <summary>マウスの戻る／進むボタンは、ポインタの下のカラムへ。</summary>
    private void OnNavigateButton(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton is not (MouseButton.XButton1 or MouseButton.XButton2)
            || WpfTreeTraversal.FindAncestor<FilesBoardCell>(e.OriginalSource as DependencyObject) is not { } cell)
            return;
        e.Handled = true;
        FilesBoardViewModel.NavigateHistory(cell.Column.Content, back: e.ChangedButton == MouseButton.XButton1);
    }

    private void Rebuild()
    {
        var columns = _board?.Columns ?? [];
        Nothing.Visibility = columns.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        FilesBoardLayoutPresenter.Rebuild(ColumnHost, [.. columns.Select(Cell)], (Brush)FindResource("Border"), (Brush)FindResource("Accent"));
    }

    private FilesBoardCell Cell(FilesBoardColumn column)
    {
        var cell = _cells.GetValue(column.Content, _ => new FilesBoardCell());
        cell.Show(_board!, column);
        return cell;
    }
}
