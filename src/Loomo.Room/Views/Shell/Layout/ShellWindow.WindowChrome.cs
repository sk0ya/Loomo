namespace sk0ya.Loomo.App.Views;
/// <summary>ShellWindow: カスタムタイトルバー（WindowChrome）と最大化サイズ制御（マルチモニタ跨ぎ最大化）</summary>
public partial class ShellWindow {
    private const int WM_NCLBUTTONDOWN = 0x00A1;
    private const int HTCAPTION = 0x0002;
    private long _lastActivityBarClickTick;
    private void OnActivityBarMouseDown(object sender, MouseButtonEventArgs e) {
        e.Handled = true;
        var now = Environment.TickCount64;
        var isDoubleClick = now - _lastActivityBarClickTick <= GetDoubleClickTime();
        _lastActivityBarClickTick = isDoubleClick ? 0 : now;
        if (_boxed is { } box) {
            box.Command(isDoubleClick ? BoxCommand.ToggleMaximize : BoxCommand.Move);
            return;
        }
        if (isDoubleClick) {
            OnMaximizeRestore(sender, e);
            return;
        }
        if (WindowState != WindowState.Normal)
            return;
        var hwnd = new WindowInteropHelper(this).Handle;
        ReleaseCapture();
        SendMessage(hwnd, WM_NCLBUTTONDOWN, (IntPtr)HTCAPTION, IntPtr.Zero);
    }
    private void OnMinimize(object sender, RoutedEventArgs e)
        => WindowState = WindowState.Minimized;
    private void OnMaximizeRestore(object sender, RoutedEventArgs e) {
        if (_isSpanMaximized) {
            RestoreFromSpan();
            return;
        }
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    }
    private void OnSpanMaximize(object sender, RoutedEventArgs e) {
        if (_isSpanMaximized)
            RestoreFromSpan();
        else if (!TrySpanMaximize())
            WindowState = WindowState.Maximized; // 横並びのモニタが無ければ通常の最大化
    }
    private void OnClose(object sender, RoutedEventArgs e) => Close();
    protected override void OnSourceInitialized(EventArgs e) {
        base.OnSourceInitialized(e);
        var source = (HwndSource)PresentationSource.FromVisual(this)!;
        source.AddHook(WndProc);
        MaximizedWorkArea.Attach(this);   // 最大化はタスクバーを除いた作業領域へ（全モニターへの最大化は自前の SetWindowPos）
        LiveResizeFocusPark.Attach(this); // 縁を引きずる間はテキスト欄のキャレット点滅を止める（上辺・左辺のチカチカ）
        PasteHistory.Attach(this);        // クリップボードの履歴（Ctrl+Shift+V）：コピーされた文字を溜め始める
        ApplyStartupPlacement(source.Handle);
        ApplyBoxedStyle(source.Handle);
        UpdateSpanButtonVisibility();
    }
    private const int WM_SYSCOMMAND = 0x0112;
    private const int WM_DISPLAYCHANGE = 0x007E;
    private const int SC_SIZE = 0xF000;
    private const int SC_MOVE = 0xF010;
    private const int SC_MAXIMIZE = 0xF030;
    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled) {
        if (msg == HorizontalWheelScroll.WM_MOUSEHWHEEL) {
            var delta = (short)(((long)wParam >> 16) & 0xFFFF);
            // エディタサポートは専用経路が先（カーソルが自分のペイン上のときだけ効く）。ページ側スクリプトの
            // scrollLeft 代入なので、プレゼン表示のように overflow を殺した状態でも動く＝ネイティブ入力の上位互換。
            if (SupportPane.TryHorizontalScrollEditorSupportWebView(delta) || HorizontalWheelScroll.Handle(wParam)) {
                handled = true;
                return new IntPtr(1);
            }
        } else if (msg == WM_SYSCOMMAND) {
            var command = (int)(wParam.ToInt64() & 0xFFF0);
            if (ForwardToBox(command)) {
                handled = true;
                return IntPtr.Zero;
            }
            if (command == SC_MAXIMIZE && _isSpanMaximized) {
                RestoreFromSpan();
                handled = true;
            } else if (command is SC_MOVE or SC_SIZE && _isSpanMaximized) {
                if (command == SC_MOVE && (wParam.ToInt64() & 0x000F) == HTCAPTION)
                    ShrinkToSpanRestoreSizeAtCursor(hwnd);
                ExitSpanState();
            }
        } else if (msg == WM_DISPLAYCHANGE) {
            UpdateSpanButtonVisibility();
        }
        return IntPtr.Zero;
    }
}
