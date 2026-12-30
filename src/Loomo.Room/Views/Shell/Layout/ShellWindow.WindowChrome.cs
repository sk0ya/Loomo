namespace sk0ya.Loomo.App.Views;
/// <summary>ShellWindow: 窓のメッセージの受け口。枠も最大化も箱が持つ（ShellWindow.Box.cs）</summary>
public partial class ShellWindow {
    private long _lastActivityBarClickTick;
    private void OnActivityBarMouseDown(object sender, MouseButtonEventArgs e) {
        e.Handled = true;
        var now = Environment.TickCount64;
        var isDoubleClick = now - _lastActivityBarClickTick <= GetDoubleClickTime();
        _lastActivityBarClickTick = isDoubleClick ? 0 : now;
        _boxed?.Command(isDoubleClick ? BoxCommand.ToggleMaximize : BoxCommand.Move);
    }
    protected override void OnSourceInitialized(EventArgs e) {
        base.OnSourceInitialized(e);
        var source = (HwndSource)PresentationSource.FromVisual(this)!;
        source.AddHook(WndProc);
        PasteHistory.Attach(this);        // クリップボードの履歴（Ctrl+Shift+V）：コピーされた文字を溜め始める
        ApplyBoxedStyle(source.Handle);
    }
    private const int WM_SYSCOMMAND = 0x0112;
    private const int SC_MAXIMIZE = 0xF030;
    private const int WM_WINDOWPOSCHANGED = 0x0047;
    private const int WindowPosFlagsOffset = 32;   // WINDOWPOS.flags（x64）
    private const int SWP_SHOWWINDOW = 0x0040;
    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled) {
        if (msg == HorizontalWheelScroll.WM_MOUSEHWHEEL) {
            var delta = (short)(((long)wParam >> 16) & 0xFFFF);
            // エディタサポートは専用経路が先（カーソルが自分のペイン上のときだけ効く）。ページ側スクリプトの
            // scrollLeft 代入なので、プレゼン表示のように overflow を殺した状態でも動く＝ネイティブ入力の上位互換。
            if (SupportPane.TryHorizontalScrollEditorSupportWebView(delta) || HorizontalWheelScroll.Handle(wParam)) {
                handled = true;
                return new IntPtr(1);
            }
        } else if (msg == WM_SYSCOMMAND && ForwardToBox((int)(wParam.ToInt64() & 0xFFF0))) {
            handled = true;
        } else if (msg == WM_WINDOWPOSCHANGED && (Marshal.ReadInt32(lParam, WindowPosFlagsOffset) & SWP_SHOWWINDOW) != 0) {
            _ = Dispatcher.BeginInvoke(OnRoomShown);
        }
        return IntPtr.Zero;
    }
}
