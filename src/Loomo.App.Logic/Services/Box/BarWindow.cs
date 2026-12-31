using System.Windows.Interop;
using System.Windows.Shell;
using static sk0ya.Loomo.App.Views.WindowNative;

namespace sk0ya.Loomo.App.Services;

/// <summary>箱の帯のボタンの直下に開く、大きさを変えられる窓（ファイル一覧 §26.10・Grabble §26.11）。載せて開く・押して固定する、の決まりは <see cref="BarPopup"/> と同じ。
/// <para>Popup と違い、固定している間はマウスを掴まない：右クリックのメニュー・確認の窓・よそへのドラッグの間も開いたままにでき、
/// 日本語入力も部屋と同じに使える。外を押すと前面が移るので、それで閉じる。</para></summary>
internal sealed class BarWindow : Window
{
    private readonly DispatcherTimer _openSoon = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private readonly DispatcherTimer _leave = new() { Interval = TimeSpan.FromMilliseconds(350) };
    /// <summary>前面の移り変わり（確認の窓を閉じた直後など）が落ち着いてから、閉じるかを決める。</summary>
    private readonly DispatcherTimer _settle = new() { Interval = TimeSpan.FromMilliseconds(80) };
    private readonly Window _box;
    private readonly FrameworkElement _button;
    private DateTime _closedAt;
    private IntPtr _handle;

    /// <param name="canHover">載せただけで開いてよいか（Loomo が前面で、ほかに開いているものが無い）。</param>
    public BarWindow(Window box, FrameworkElement button, Func<bool> canHover)
    {
        (_box, _button) = (box, button);
        WindowStyle = WindowStyle.None;
        ShowInTaskbar = false;
        ShowActivated = false;
        WindowStartupLocation = WindowStartupLocation.Manual;
        (MinWidth, MinHeight) = (420, 260);
        SetResourceReference(BackgroundProperty, "Panel");
        WindowChrome.SetWindowChrome(this, new WindowChrome
        {
            CaptionHeight = 0, ResizeBorderThickness = new Thickness(6), GlassFrameThickness = new Thickness(0, 0, 0, 1), UseAeroCaptionButtons = false,
        });
        _openSoon.Tick += (_, _) =>
        {
            _openSoon.Stop();
            if (_button.IsMouseOver && canHover())
                Open();
        };
        _leave.Tick += (_, _) =>
        {
            if (!IsOpen || IsPinned)
                _leave.Stop();
            else if (!_button.IsMouseOver && !HasCursor)
                Dismiss();
        };
        _settle.Tick += (_, _) =>
        {
            _settle.Stop();
            Settle();
        };
        button.MouseEnter += (_, _) =>
        {
            if (!IsOpen && !PopupReopenPolicy.WasClosedRecently(_closedAt, DateTime.UtcNow))
                _openSoon.Start();
        };
        button.MouseLeave += (_, _) => _openSoon.Stop();
        PreviewMouseDown += (_, _) => Pin();
        KeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape || e.Handled || e.OriginalSource is Views.LoomoWebView2)   // ページの中の Esc は、ページがメニューを閉じるのに使うことがある
                return;
            e.Handled = true;   // 焦点のあった部品が消えて、中身がキーを受けていないとき
            Dismiss();
        };
        Deactivated += (_, _) => _settle.Start();
    }

    /// <summary>開く直前・閉じた直後（固定していたか）。</summary>
    public event Action? Opening;
    public event Action<bool>? Dismissed;
    /// <summary>縁を引いて大きさを変えた（区画に対する割合）。</summary>
    public event Action<double, double>? Resized;

    /// <summary>ボタンを帯に出していないときの、開く場所。</summary>
    public required FrameworkElement Fallback { get; init; }
    /// <summary>部屋の並ぶ区画（物理ピクセル）。この中に収める。</summary>
    public required Func<ScreenRect?> Area { get; init; }
    /// <summary>区画に対する大きさの割合。</summary>
    public required Func<(double Width, double Height)> Share { get; init; }
    /// <summary>キーボードを受ける所へ焦点を置く。</summary>
    public required Action FocusContent { get; init; }
    /// <summary>ファイルを外へ運んでいる途中など、よそが前面になっても閉じないとき。</summary>
    public required Func<bool> IsBusy { get; init; }

    public bool IsOpen => IsVisible;
    public bool IsPinned { get; private set; }

    private bool HasCursor => GetCursorPos(out var at) && GetWindowRect(_handle, out var r) && at.X >= r.Left && at.X < r.Right && at.Y >= r.Top && at.Y < r.Bottom;

    /// <summary>この窓が出した確認・入力を待っている。</summary>
    private bool IsAsking => _handle != IntPtr.Zero && !IsWindowEnabled(_handle);

    public void CancelHover() => _openSoon.Stop();

    /// <summary>ボタンを押した・キーで呼んだ。固定して開いていれば閉じる。</summary>
    public void Toggle()
    {
        _openSoon.Stop();
        if (IsOpen && IsPinned)
            Dismiss();
        else if (IsOpen || !PopupReopenPolicy.WasClosedRecently(_closedAt, DateTime.UtcNow))   // 押し下げで閉じた：開き直さない
            ShowPinned();
    }

    /// <summary>開いて固定する（もう開いていれば固定するだけ）。</summary>
    public void ShowPinned()
    {
        _openSoon.Stop();
        if (!IsOpen)
            Open();
        Pin();
        FocusContent();
    }

    private void Open()
    {
        Opening?.Invoke();
        if (_handle == IntPtr.Zero)
        {
            Owner = _box;
            _handle = new WindowInteropHelper(this).EnsureHandle();
        }
        Locate();
        Show();
        BoxNative.Raise(_handle);
        _leave.Start();
    }

    /// <summary>ボタンの直下へ。右にはみ出すぶんは左へ寄せる。</summary>
    private void Locate()
    {
        if (Area() is not { } area)
            return;
        var button = _button.IsVisible ? _button : Fallback;
        var (shareWidth, shareHeight) = Share();
        int width = (int)((area.Right - area.Left) * shareWidth), height = (int)((area.Bottom - area.Top) * shareHeight);
        var left = Math.Max(area.Left, Math.Min((int)button.PointToScreen(new Point()).X, area.Right - width));
        // 拡大率の違うモニタへ移すと 1 回目は大きさが変わるので、同じモニタの上でもう 1 回置く。
        for (var i = 0; i < 2; i++)
            SetWindowPos(_handle, IntPtr.Zero, left, area.Top, width, height, SWP_NOZORDER | SWP_NOACTIVATE);
    }

    /// <summary>開いたままにして、キーボードを受けられるようにする。</summary>
    private void Pin()
    {
        if (IsPinned)
            return;
        IsPinned = true;
        Activate();
        BoxNative.Raise(_handle);
    }

    public void Dismiss()
    {
        _openSoon.Stop();
        _leave.Stop();
        _settle.Stop();
        if (!IsOpen)
            return;
        var pinned = IsPinned;
        IsPinned = false;
        _closedAt = DateTime.UtcNow;
        Hide();
        Dismissed?.Invoke(pinned);
    }

    /// <summary>前面が変わった：Loomo が前面の間は部屋の上に保ち、よそのアプリの上には残らない。</summary>
    public void OnForeground(bool loomo)
    {
        if (!IsOpen)
            return;
        var front = BoxNative.GetForegroundWindow();
        // この窓が出した確認・入力も連れて動かす。置いていくと部屋の後ろに隠れ、一覧が固まったように見える。
        var asking = IsAsking ? GetWindow(_handle, EnabledPopup) : IntPtr.Zero;
        if (loomo)
        {
            BoxNative.Raise(_handle);
            if (asking != IntPtr.Zero)
                BoxNative.Raise(asking);
        }
        else if (front != IntPtr.Zero)
        {
            BoxNative.PutBelow(_handle, front);
            if (asking != IntPtr.Zero)
                BoxNative.PutBelow(asking, front);
        }
        _settle.Stop();
        _settle.Start();
    }

    private void Settle()
    {
        if (!IsOpen || IsActive || IsAsking || IsBusy())
            return;
        var front = BoxNative.GetForegroundWindow();
        var box = new WindowInteropHelper(_box).Handle;
        if (front == IntPtr.Zero)
            _settle.Start();   // 移り変わりの途中
        else if (front != box && BoxNative.ProcessOf(front) == Environment.ProcessId)
            return;   // 自分が出した窓（プロパティ・設定など）
        else if (IsPinned || front != box && !BoxNative.IsShell(front) && !_button.IsMouseOver && !HasCursor)
            Dismiss();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        HwndSource.FromHwnd(new WindowInteropHelper(this).Handle)!.AddHook(WndProc);   // EnsureHandle の間は FromVisual が null
    }

    private const int WmNcLeftButtonDown = 0xA1;

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr w, IntPtr l, ref bool handled)
    {
        if (msg == WmNcLeftButtonDown)
            Pin();   // 縁を掴んだ
        else if (msg == BoxNative.WmExitSizeMove && Area() is { } area && GetWindowRect(hwnd, out var r))
            Resized?.Invoke((double)(r.Right - r.Left) / (area.Right - area.Left), (double)(r.Bottom - r.Top) / (area.Bottom - area.Top));
        return IntPtr.Zero;
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        base.OnClosing(e);
        if (!_box.IsLoaded || !IsOpen)
            return;
        e.Cancel = true;   // Alt+F4：この窓だけを閉じる（使い回す）
        Dismiss();
    }

    private const uint EnabledPopup = 6;
    [DllImport("user32.dll")] private static extern bool IsWindowEnabled(IntPtr window);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr window, uint relation);
}
