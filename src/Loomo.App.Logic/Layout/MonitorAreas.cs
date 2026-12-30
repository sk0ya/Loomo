namespace sk0ya.Loomo.App.Layout;

/// <summary>つながっているモニタの作業領域（物理ピクセル）。箱の窓と、単独で開いた部屋の窓の両方が使う。</summary>
internal static class MonitorAreas
{
    public static List<ScreenRect> All()
    {
        var works = new List<ScreenRect>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr monitor, IntPtr _, ref RECT _, IntPtr _) =>
        {
            if (WorkOf(monitor) is { } work)
                works.Add(work);
            return true;
        }, IntPtr.Zero);
        return works;
    }

    /// <summary>窓が載っているモニタ。</summary>
    public static ScreenRect? Of(IntPtr window)
        => window == IntPtr.Zero ? null : WorkOf(MonitorFromWindow(window, MONITOR_DEFAULTTONEAREST));

    /// <summary><paramref name="current"/> と横に並ぶモニタ（自分を含む）。</summary>
    public static IReadOnlyList<ScreenRect> SideBySide(ScreenRect current) => SpanLayoutPlanner.SideBySide(current, All());

    private static ScreenRect? WorkOf(IntPtr monitor)
    {
        var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        return monitor != IntPtr.Zero && GetMonitorInfo(monitor, ref info)
            ? new ScreenRect(info.rcWork.Left, info.rcWork.Top, info.rcWork.Right, info.rcWork.Bottom) : null;
    }
}
