using System.Windows;
using sk0ya.Loomo.App.Services;

namespace sk0ya.Loomo.App.Views;

/// <summary>箱の帯の Grabble（§26.11）。出すのは、選んでいる部屋のワークスペースのメモ。閉じてもページは残すので、整理は裏で続く。</summary>
internal sealed partial class BoxWindow
{
    private readonly Lazy<GrabbleFeature> _grabble;
    private GrabbleBoardView? _grabbleView;

    private void InitializeGrabble(Func<bool> canHover)
    {
        _grabbleWindow = new BarWindow(this, GrabbleButton, canHover)
        {
            Title = "Grabble",
            Fallback = MenuButton,
            Area = () => PhysicalBounds(Body),
            Share = () => _titleBar.GrabbleSize,
            FocusContent = () => _grabbleView?.FocusPage(),
            IsBusy = () => false,
        };
        _grabbleWindow.Opening += () =>
        {
            _running.Close();
            _work.Close();
            _filesWindow.Dismiss();
            if (_grabbleView is null)
            {
                _grabbleView = new GrabbleBoardView(_grabble.Value) { Margin = new Thickness(4) };   // 余白は大きさを変える縁
                _grabbleView.CloseRequested += _grabbleWindow.Dismiss;
                _grabbleWindow.Content = _grabbleView;
            }
            _grabbleView.SetWorkspace(_box.Active?.Report.WorkspaceId);
        };
        _grabbleWindow.Dismissed += GiveBack;
        _grabbleWindow.Resized += _titleBar.ResizeGrabble;
    }

    private void RefreshGrabble()
    {
        if (_box.AtStart)
            _grabbleWindow.Dismiss();
        else if (_grabbleWindow.IsOpen)
            _grabbleView?.SetWorkspace(_box.Active?.Report.WorkspaceId);
    }

    private void OnGrabbleClick(object sender, RoutedEventArgs e) => _grabbleWindow.Toggle();

    void IBoxView.ToggleGrabble()
    {
        if (!_grabbleWindow.IsOpen)
            Activate();
        _grabbleWindow.Toggle();
    }
}
