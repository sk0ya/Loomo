namespace sk0ya.Loomo.App.Views;

/// <summary>
/// 自前キャプションの窓（<c>WindowStyle="None"</c>＋<c>WindowChrome</c>）を最大化したとき、モニターの作業領域
/// （タスクバーを除いた範囲）に収める。WS_CAPTION の無い窓は、OS に任せるとモニター全体（タスクバーの上まで）へ
/// 最大化される——実測で 1920×1080 のモニター（作業領域 1920×1032）に対して (-7,-7)-(1927,1087)。
/// <para>
/// WM_GETMINMAXINFO で大きさを伝えるだけでは足りない：そこで渡す大きさは「主モニター基準」で、主モニター以上の
/// 大きさなら OS がモニターの差のぶん引き伸ばす。主モニターより大きいモニターでは作業領域を渡しても引き伸ばされて、
/// タスクバーに掛かる。そこで最大化中の位置変更（WM_WINDOWPOSCHANGING）で、行き先のモニターの作業領域へ
/// 直接置き換える。最大化以外（通常・最小化・全モニターへの最大化・ペイン全画面）は触らない。
/// </para>
/// </summary>
internal static class MaximizedWorkArea
{
    private const int WM_GETMINMAXINFO = 0x0024;
    private const int WM_WINDOWPOSCHANGING = 0x0046;
    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_NOMOVE = 0x0002;

    /// <summary>HWND ができたら（OnSourceInitialized で）一度呼ぶ。</summary>
    internal static void Attach(Window window)
    {
        if (PresentationSource.FromVisual(window) is HwndSource source)
            source.AddHook(Hook);
    }

    private static IntPtr Hook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_GETMINMAXINFO)
            ApplyMinMaxInfo(hwnd, lParam);
        else if (msg == WM_WINDOWPOSCHANGING && IsZoomed(hwnd))
            ClampToWorkArea(lParam);
        return IntPtr.Zero;
    }

    /// <summary>最大化の大きさの見込み（Aero スナップの枠の予告など）も作業領域に合わせておく。
    /// 主モニター以外での引き伸ばしは <see cref="ClampToWorkArea"/> が打ち消す。</summary>
    private static void ApplyMinMaxInfo(IntPtr hwnd, IntPtr lParam)
    {
        var monitor = WindowNative.MonitorFromWindow(hwnd, WindowNative.MonitorDefaultToNearest);
        var info = new WindowNative.MonitorInfo { cbSize = Marshal.SizeOf<WindowNative.MonitorInfo>() };
        if (monitor == IntPtr.Zero || !WindowNative.GetMonitorInfo(monitor, ref info))
            return;
        var mmi = Marshal.PtrToStructure<WindowNative.MinMaxInfo>(lParam);
        mmi.ptMaxPosition.X = info.rcWork.Left - info.rcMonitor.Left;
        mmi.ptMaxPosition.Y = info.rcWork.Top - info.rcMonitor.Top;
        mmi.ptMaxSize.X = info.rcWork.Right - info.rcWork.Left;
        mmi.ptMaxSize.Y = info.rcWork.Bottom - info.rcWork.Top;
        Marshal.StructureToPtr(mmi, lParam, false);
    }

    private static void ClampToWorkArea(IntPtr lParam)
    {
        var pos = Marshal.PtrToStructure<WindowPos>(lParam);
        if ((pos.flags & (SWP_NOSIZE | SWP_NOMOVE)) == (SWP_NOSIZE | SWP_NOMOVE))
            return;   // Z 順やフレームの更新だけ
        // 行き先の矩形（大きさ・位置を変えない呼び出しでは今の矩形）が主に載るモニターの作業領域へ。
        var target = new WindowNative.NativeRect();
        if ((pos.flags & (SWP_NOSIZE | SWP_NOMOVE)) != 0 && !WindowNative.GetWindowRect(pos.hwnd, out target))
            return;
        var width = target.Right - target.Left;
        var height = target.Bottom - target.Top;
        if ((pos.flags & SWP_NOMOVE) == 0)
        {
            target.Left = pos.x;
            target.Top = pos.y;
        }
        if ((pos.flags & SWP_NOSIZE) == 0)
        {
            width = pos.cx;
            height = pos.cy;
        }
        target.Right = target.Left + width;
        target.Bottom = target.Top + height;
        var monitor = MonitorFromRect(ref target, WindowNative.MonitorDefaultToNearest);
        var info = new WindowNative.MonitorInfo { cbSize = Marshal.SizeOf<WindowNative.MonitorInfo>() };
        if (monitor == IntPtr.Zero || !WindowNative.GetMonitorInfo(monitor, ref info))
            return;
        var work = info.rcWork;
        pos.x = work.Left;
        pos.y = work.Top;
        pos.cx = work.Right - work.Left;
        pos.cy = work.Bottom - work.Top;
        pos.flags &= ~(SWP_NOSIZE | SWP_NOMOVE);
        Marshal.StructureToPtr(pos, lParam, false);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowPos
    {
        public IntPtr hwnd, hwndInsertAfter;
        public int x, y, cx, cy;
        public uint flags;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsZoomed(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromRect(ref WindowNative.NativeRect rect, uint flags);
}
