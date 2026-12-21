using System.Runtime.InteropServices;

namespace sk0ya.Loomo.App.Services;

/// <summary>システム全体で最後にキーボード・マウスが触られた時刻（Loomo の外での操作も含む）。</summary>
internal static class LastUserInput
{
    [StructLayout(LayoutKind.Sequential)]
    private struct LastInputInfo
    {
        public uint cbSize;
        public uint dwTime;
    }

    [DllImport("user32.dll")]
    private static extern bool GetLastInputInfo(ref LastInputInfo info);

    /// <summary>最後の入力の時刻（取れなければ null）。<c>dwTime</c> は起動からのミリ秒（49.7日で一周する
    /// 32bit）なので、同じく32bitに切った現在の TickCount との差で経過を求める。</summary>
    public static DateTime? TryGetUtc()
    {
        var info = new LastInputInfo { cbSize = (uint)Marshal.SizeOf<LastInputInfo>() };
        if (!GetLastInputInfo(ref info))
            return null;
        uint elapsedMs = unchecked((uint)Environment.TickCount - info.dwTime);
        return DateTime.UtcNow - TimeSpan.FromMilliseconds(elapsedMs);
    }

    /// <summary>最後の入力からの経過（取れなければ null）。</summary>
    public static TimeSpan? Idle() => TryGetUtc() is { } last ? DateTime.UtcNow - last : null;
}
