using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using sk0ya.Loomo.App.Services;

namespace sk0ya.Loomo.App.Views;

/// <summary>箱の帯の「動いているもの」（§24.54）の出し入れ。
/// <para>載せて開いた間は箱を前面にせず、部屋で打っている手を止めない。カーソルが外れたら閉じる。</para>
/// <para>押す（ボタンか、開いた中のどこか）と箱が前面になって固定され、入力欄と矢印キーが使える。外を押すか Esc で閉じる。</para></summary>
internal sealed partial class BoxWindow
{
    private readonly DispatcherTimer _runningOpen = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private readonly DispatcherTimer _runningClose = new() { Interval = TimeSpan.FromMilliseconds(350) };
    private readonly DispatcherTimer _runningTick = new() { Interval = TimeSpan.FromSeconds(1) };
    private bool _runningPinned;
    private DateTime _runningClosedAt;

    private void InitializeRunning()
    {
        RunningButton.DataContext = RunningBoard.DataContext = _box.Running;
        _runningOpen.Tick += (_, _) =>
        {
            _runningOpen.Stop();
            if (RunningButton.IsMouseOver && _box.IsInFront && !((IBoxView)this).HoldsForeground)
                OpenRunning();
        };
        _runningClose.Tick += (_, _) =>
        {
            _runningClose.Stop();
            if (!_runningPinned && !RunningButton.IsMouseOver && !RunningBoard.IsMouseOver)
                RunningPopup.IsOpen = false;
        };
        _runningTick.Tick += (_, _) => _box.Running.Tick();

        RunningButton.MouseEnter += (_, _) =>
        {
            _runningClose.Stop();
            if (!RunningPopup.IsOpen && !PopupReopenPolicy.WasClosedRecently(_runningClosedAt, DateTime.UtcNow))
                _runningOpen.Start();
        };
        RunningButton.MouseLeave += (_, _) => LeaveRunning();
        RunningBoard.MouseEnter += (_, _) => _runningClose.Stop();
        RunningBoard.MouseLeave += (_, _) => LeaveRunning();
        RunningBoard.PreviewMouseDown += (_, _) => PinRunning();
        RunningBoard.CloseRequested += (_, _) => RunningPopup.IsOpen = false;
        RunningPopup.Closed += (_, _) => OnRunningClosed();
        RunningButton.SizeChanged += (_, _) => FitTabs();
        Deactivated += (_, _) =>
        {
            if (_runningPinned)
                RunningPopup.IsOpen = false;
        };
    }

    private void LeaveRunning()
    {
        _runningOpen.Stop();
        if (RunningPopup.IsOpen && !_runningPinned)
            _runningClose.Start();
    }

    private void OpenRunning()
    {
        _box.Running.Open();
        RunningPopup.StaysOpen = true;
        RunningPopup.IsOpen = true;
        _runningTick.Start();
    }

    /// <summary>開いたままにして、キーボードを受けられるようにする。</summary>
    private void PinRunning()
    {
        if (_runningPinned)
            return;
        _runningPinned = true;
        _runningClose.Stop();
        Activate();
        RaiseRunning();
        // 押した処理が済んでから、外を押したら閉じる形にする（いまマウスを掴むと、その押下を横取りする）。
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            if (_runningPinned)
                RunningPopup.StaysOpen = false;
        });
    }

    /// <summary>箱が前面になると部屋が最前面へ上がるので、その上へ戻す。</summary>
    private void RaiseRunning()
    {
        if (RunningPopup.IsOpen && PresentationSource.FromVisual(RunningBoard) is HwndSource source)
            BoxNative.Raise(source.Handle);
    }

    private void OnRunningClosed()
    {
        _runningOpen.Stop();
        _runningClose.Stop();
        _runningTick.Stop();
        _runningClosedAt = DateTime.UtcNow;
        _box.Running.Close();
        if (!_runningPinned)
            return;
        _runningPinned = false;
        _box.GiveForegroundSoon();
    }

    private void OnRunningClick(object sender, RoutedEventArgs e) => ToggleRunning();

    void IBoxView.ToggleRunning()
    {
        if (!RunningPopup.IsOpen)
            Activate();
        ToggleRunning();
    }

    private void ToggleRunning()
    {
        _runningOpen.Stop();
        if (RunningPopup.IsOpen && _runningPinned)
        {
            RunningPopup.IsOpen = false;
            return;
        }
        if (!RunningPopup.IsOpen)
        {
            // 固定して開いている間にもう一度押した：押し下げで閉じているので、ここで開き直さない。
            if (PopupReopenPolicy.WasClosedRecently(_runningClosedAt, DateTime.UtcNow))
                return;
            OpenRunning();
        }
        PinRunning();
        RunningBoard.FocusList();
    }
}
