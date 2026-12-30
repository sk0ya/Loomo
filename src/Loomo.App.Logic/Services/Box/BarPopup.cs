using System.Windows.Controls.Primitives;
using System.Windows.Interop;

namespace sk0ya.Loomo.App.Services;

/// <summary>箱の帯のボタンに載せるか押すかすると、直下に開く一覧（動いているもの §24.54・Work Items §24.140）の出し入れ。
/// <para>載せて開いた間は箱を前面にせず、部屋で打っている手を止めない。カーソルが外れたら閉じる。</para>
/// <para>押す（ボタンか、開いた中のどこか）と箱が前面になって固定され、入力欄と矢印キーが使える。外を押すか Esc で閉じる。</para></summary>
internal sealed class BarPopup
{
    private readonly DispatcherTimer _openSoon = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private readonly DispatcherTimer _closeSoon = new() { Interval = TimeSpan.FromMilliseconds(350) };
    private readonly Window _window;
    private readonly FrameworkElement _button, _content;
    private readonly Popup _popup;
    private DateTime _closedAt;

    /// <param name="canHover">載せただけで開いてよいか（Loomo が前面で、ほかに開いているものが無い）。</param>
    public BarPopup(Window window, FrameworkElement button, Popup popup, FrameworkElement content, Func<bool> canHover)
    {
        (_window, _button, _popup, _content) = (window, button, popup, content);
        _openSoon.Tick += (_, _) =>
        {
            _openSoon.Stop();
            if (_button.IsMouseOver && canHover())
                Open();
        };
        _closeSoon.Tick += (_, _) =>
        {
            _closeSoon.Stop();
            if (!IsPinned && !_button.IsMouseOver && !_content.IsMouseOver)
                Close();
        };
        button.MouseEnter += (_, _) =>
        {
            _closeSoon.Stop();
            if (!IsOpen && !PopupReopenPolicy.WasClosedRecently(_closedAt, DateTime.UtcNow))
                _openSoon.Start();
        };
        button.MouseLeave += (_, _) => Leave();
        content.MouseEnter += (_, _) => _closeSoon.Stop();
        content.MouseLeave += (_, _) => Leave();
        content.PreviewMouseDown += (_, _) => Pin();
        popup.Closed += (_, _) => OnClosed();
        window.Deactivated += (_, _) =>
        {
            if (IsPinned)
                Close();
        };
    }

    /// <summary>開く直前・閉じた直後（固定していたか）。</summary>
    public event Action? Opening;
    public event Action<bool>? Closed;

    /// <summary>ボタンを帯に出していないときの、開く場所。</summary>
    public required UIElement Fallback { get; init; }

    /// <summary>押して開いたとき、キーボードを受ける所へ焦点を置く。</summary>
    public required Action Focus { get; init; }

    public bool IsOpen => _popup.IsOpen;
    public bool IsPinned { get; private set; }

    public void Close() => _popup.IsOpen = false;

    /// <summary>載せて開くのをやめる（右クリックしたときなど）。</summary>
    public void CancelHover() => _openSoon.Stop();

    /// <summary>ボタンを押した・キーで呼んだ。固定して開いていれば閉じる。</summary>
    public void Toggle()
    {
        _openSoon.Stop();
        if (IsOpen && IsPinned)
        {
            Close();
            return;
        }
        if (!IsOpen)
        {
            // 固定して開いている間にもう一度押した：押し下げで閉じているので、ここで開き直さない。
            if (PopupReopenPolicy.WasClosedRecently(_closedAt, DateTime.UtcNow))
                return;
            Open();
        }
        Pin();
        Focus();
    }

    /// <summary>箱が前面になると部屋が最前面へ上がるので、その上へ戻す。</summary>
    public void Raise()
    {
        if (IsOpen && PresentationSource.FromVisual(_content) is HwndSource source)
            BoxNative.Raise(source.Handle);
    }

    private void Open()
    {
        Opening?.Invoke();
        _popup.PlacementTarget = _button.IsVisible ? _button : Fallback;
        _popup.StaysOpen = true;
        _popup.IsOpen = true;
    }

    private void Leave()
    {
        _openSoon.Stop();
        if (IsOpen && !IsPinned)
            _closeSoon.Start();
    }

    /// <summary>開いたままにして、キーボードを受けられるようにする。</summary>
    private void Pin()
    {
        if (IsPinned)
            return;
        IsPinned = true;
        _closeSoon.Stop();
        _window.Activate();
        Raise();
        // 押した処理が済んでから、外を押したら閉じる形にする（いまマウスを掴むと、その押下を横取りする）。
        _window.Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            if (IsPinned)
                _popup.StaysOpen = false;
        });
    }

    private void OnClosed()
    {
        _openSoon.Stop();
        _closeSoon.Stop();
        _closedAt = DateTime.UtcNow;
        var pinned = IsPinned;
        IsPinned = false;
        Closed?.Invoke(pinned);
    }
}
