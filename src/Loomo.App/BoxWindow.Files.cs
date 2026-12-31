using System.Windows;
using sk0ya.Loomo.App.Services;

namespace sk0ya.Loomo.App.Views;

/// <summary>箱の帯のファイル一覧（§26.10）。中身は最初に開いたときに作り、閉じても残す（場所・選択・履歴が次も同じ）。</summary>
internal sealed partial class BoxWindow
{
    private FilesBoardView? _filesView;

    private void InitializeFiles(Func<bool> canHover)
    {
        _filesWindow = new BarWindow(this, FilesButton, canHover)
        {
            Title = "ファイル一覧",
            Fallback = MenuButton,
            Area = () => PhysicalBounds(Body),
            Share = () => (_files.Value.Width, _files.Value.Height),
            FocusContent = () => _filesView?.FocusList(),
            IsBusy = () => ItemsFileDragSource.IsMoving,
        };
        _filesWindow.Opening += () =>
        {
            _running.Close();
            _work.Close();
            if (_filesView is null)
            {
                _filesView = new FilesBoardView { Margin = new Thickness(4), DataContext = _files.Value };   // 余白は大きさを変える縁
                _filesView.CloseRequested += (_, _) => _filesWindow.Dismiss();
                _files.Value.CloseRequested += _filesWindow.Dismiss;
                _filesWindow.Content = _filesView;
            }
            _files.Value.SetTabs(_box.FilesTabs(), _box.ClosedFilesTabs());
            _files.Value.Open();
        };
        _filesWindow.Dismissed += pinned =>
        {
            _files.Value.Close();
            _trim.Request();
            GiveBack(pinned);
        };
        _filesWindow.Resized += (width, height) => _files.Value.Resize(width, height);
    }

    private void RefreshFiles()
    {
        if (_filesView is null)
            return;
        _files.Value.SetTabs(_box.FilesTabs(), _box.ClosedFilesTabs());
        if (_box.AtStart)
            _filesWindow.Dismiss();
    }

    private void OnFilesClick(object sender, RoutedEventArgs e) => _filesWindow.Toggle();

    void IBoxView.ToggleFiles()
    {
        if (!_filesWindow.IsOpen)
            Activate();
        _filesWindow.Toggle();
    }

    void IBoxView.ShowFiles(FilesPlaceOrder order)
    {
        Activate();
        _filesWindow.ShowPinned();
        _files.Value.Reveal(order.Folder, order.Path);
    }
}
