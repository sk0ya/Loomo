namespace sk0ya.Loomo.App.Services;

/// <summary>別のプロセスの窓（部屋）を箱の区画へ重ねるための Win32。部屋への操作は頼むだけで待たない（固まった部屋に箱が付き合わない）。</summary>
internal static class BoxNative
{
    /// <summary>部屋のプロセスが出す窓（別ウィンドウに切り離したペインなど）を、タスクバーで箱と同じ 1 つのボタンにまとめる。
    /// 名乗らないアプリには Windows が exe のパスを ID に使うので、部屋は箱の exe のパスを名乗る——箱の側に独自の ID を付けると、
    /// ピン留めしてある Loomo とボタンが別れてしまう。最初の窓より先に呼ぶ。</summary>
    public static void JoinTaskbarOf(string executable) => _ = SetCurrentProcessExplicitAppUserModelID(executable);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SetCurrentProcessExplicitAppUserModelID(string id);

    public const int WmActivate = 0x06, WmClose = 0x10, WmSetCursor = 0x20, WmMouseActivate = 0x21, WmWindowPosChanged = 0x47, WmDisplayChange = 0x7E,
        WmEnterSizeMove = 0x231, WmExitSizeMove = 0x232;

    private const uint NoSize = 1, NoMove = 2, NoZOrder = 4, NoActivate = 0x10, Show = 0x40, HideWindow = 0x80, NoOwnerZOrder = 0x200, Async = 0x4000;
    private const uint OrderOnly = NoSize | NoMove | NoActivate | NoOwnerZOrder;
    private static readonly IntPtr Topmost = new(-1), NotTopmost = new(-2);

    public delegate void WinEventProc(IntPtr hook, uint ev, IntPtr hwnd, int idObject, int idChild, uint thread, uint time);

    public static void Place(IntPtr window, ScreenRect at, bool show)
        => SetWindowPos(window, IntPtr.Zero, at.Left, at.Top, at.Right - at.Left, at.Bottom - at.Top,
            NoZOrder | NoActivate | Async | (show ? Show : 0));

    /// <summary>隠す。最前面に上げてあっても下ろす（次に出したとき、最前面のまま居座らないように）。</summary>
    public static void Hide(IntPtr window) => SetWindowPos(window, NotTopmost, 0, 0, 0, 0, OrderOnly | Async | HideWindow);

    /// <summary>窓を、もう 1 つの窓のすぐ下へ。</summary>
    public static void PutBelow(IntPtr window, IntPtr above) => SetWindowPos(window, above, 0, 0, 0, 0, OrderOnly | Async);

    /// <summary>最前面へ上げる。返事のある部屋には、上がり終えるまで待つ（箱が前面になる前に上げておくため）。</summary>
    public static void Raise(IntPtr window) => PutAndWait(window, Topmost);

    /// <summary>最前面から外す（<paramref name="below"/> があれば、そのすぐ下へ）。返事のある部屋には終わるまで待つ：続けて箱を部屋の下へ置くので、
    /// 順が入れ替わると箱が最前面に残って部屋を覆う（写しが映るので見た目は同じまま、部屋が押せず、ファイルも落とせなくなる）。</summary>
    public static void Lower(IntPtr window, IntPtr below = default) => PutAndWait(window, below == IntPtr.Zero ? NotTopmost : below);

    private static void PutAndWait(IntPtr window, IntPtr after)
    {
        var answers = SendMessageTimeout(window, 0, IntPtr.Zero, IntPtr.Zero, 2, 50, out _) != IntPtr.Zero;
        SetWindowPos(window, after, 0, 0, 0, 0, OrderOnly | (answers ? 0 : Async));
    }

    /// <summary>その窓が、もう 1 つの窓より手前にあるか（どちらも見えているとき）。</summary>
    public static bool IsAbove(IntPtr window, IntPtr other)
    {
        if (!IsWindowVisible(window) || !IsWindowVisible(other))
            return false;
        // 数えている間に並びが変わっても、回り続けないように。
        for (var (next, i) = (GetWindow(window, 2), 0); next != IntPtr.Zero && i < 5000; next = GetWindow(next, 2), i++)
            if (next == other)
                return true;
        return false;
    }

    public static (int X, int Y)? Cursor => GetCursorPos(out var at) ? (at.X, at.Y) : null;

    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr window, uint relation);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out ScreenPoint point);

    public static bool IsTopmost(IntPtr window) => (GetWindowLongPtr(window, -20).ToInt64() & 8) != 0;

    public static void Close(IntPtr window) => PostMessage(window, WmClose, IntPtr.Zero, IntPtr.Zero);

    public static int ProcessOf(IntPtr window)
    {
        GetWindowThreadProcessId(window, out var id);
        return (int)id;
    }

    /// <summary>画面のその場所に見えている窓のプロセス。</summary>
    public static int ProcessAt(int x, int y) => ProcessOf(WindowFromPoint(new ScreenPoint { X = x, Y = y }));

    [StructLayout(LayoutKind.Sequential)]
    private struct ScreenPoint
    {
        public int X, Y;
    }

    [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(ScreenPoint point);

    /// <summary>その窓の、いちばん外の持ち主（ダイアログなら、出した窓）。</summary>
    public static IntPtr RootOwner(IntPtr window) => GetAncestor(window, 3);

    /// <summary>描いたものが画面に載るまで待つ。</summary>
    public static void WaitComposed() => _ = DwmFlush();

    [DllImport("dwmapi.dll")] private static extern int DwmFlush();

    public static bool AnyButtonDown => GetAsyncKeyState(1) < 0 || GetAsyncKeyState(2) < 0;
    public static bool LeftButtonDown => GetAsyncKeyState(1) < 0;

    public static IntPtr HookForeground(WinEventProc proc) => SetWinEventHook(3, 3, IntPtr.Zero, proc, 0, 0, 0);

    /// <summary>このプロセスの窓が、Windows に隠された・出された（仮想デスクトップの切り替えなど）。</summary>
    public static IntPtr HookCloak(WinEventProc proc) => SetWinEventHook(0x8017, 0x8018, IntPtr.Zero, proc, (uint)Environment.ProcessId, 0, 0);

    /// <summary>見ているのとは別の仮想デスクトップにある（Windows のシェルが隠している）。</summary>
    public static bool IsOnOtherDesktop(IntPtr window)
        => DwmGetWindowAttribute(window, 14, out var cloaked, sizeof(int)) == 0 && (cloaked & 2) != 0;

    /// <summary>タスクビュー・Alt+Tab の画面（Windows 11 と 10 で名前が違う）。</summary>
    public static bool IsTaskView(IntPtr window) => ClassOf(window) is "XamlExplorerHostIslandWindow" or "MultitaskingViewFrame";

    /// <summary>タスクバーかデスクトップ（使っているアプリが無い）。</summary>
    public static bool IsShell(IntPtr window) => window == IntPtr.Zero || ClassOf(window) is "Shell_TrayWnd" or "Progman" or "WorkerW";

    private static string ClassOf(IntPtr window)
    {
        var name = new System.Text.StringBuilder(64);
        _ = GetClassName(window, name, name.Capacity);
        return name.ToString();
    }

    /// <summary>自分の窓が前面なら、デスクトップへ譲る。</summary>
    public static void YieldForeground(IntPtr window)
    {
        if (GetForegroundWindow() == window)
            SetForegroundWindow(GetShellWindow());
    }

    [DllImport("user32.dll")] private static extern IntPtr GetShellWindow();

    [DllImport("user32.dll", EntryPoint = "GetClassNameW", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr window, System.Text.StringBuilder name, int size);

    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out int value, int size);

    /// <summary>タスクバーのボタンを点滅させる（前面に来るまで）。<paramref name="on"/> が false なら止める。</summary>
    public static void Flash(IntPtr window, bool on)
    {
        var info = new FlashInfo { Size = (uint)Marshal.SizeOf<FlashInfo>(), Window = window, Flags = on ? 0x2u | 0xCu : 0 };
        FlashWindowEx(ref info);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FlashInfo
    {
        public uint Size;
        public IntPtr Window;
        public uint Flags, Count, Timeout;
    }

    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] public static extern bool AllowSetForegroundWindow(int processId);
    [DllImport("user32.dll")] public static extern bool IsHungAppWindow(IntPtr window);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] public static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("user32.dll")] private static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr module, WinEventProc proc, uint pid, uint thread, uint flags);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern IntPtr GetWindowLongPtr(IntPtr window, int index);
    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr window, uint flags);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr window, int message, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")] private static extern bool FlashWindowEx(ref FlashInfo info);
    [DllImport("user32.dll", EntryPoint = "SendMessageTimeoutW")]
    private static extern IntPtr SendMessageTimeout(IntPtr window, uint message, IntPtr w, IntPtr l, uint flags, uint ms, out IntPtr result);
}
