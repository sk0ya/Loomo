using System.Runtime.InteropServices;

namespace sk0ya.Loomo.Pty.Host;

/// <summary>このホストのプロセスがジョブオブジェクトの中で動いているか（ログに残すためだけ）。</summary>
internal static class HostJob
{
    /// <summary>中なら true、外なら false、調べられなければ null。</summary>
    public static bool? IsInJob()
    {
        try
        {
            return IsProcessInJob(GetCurrentProcess(), IntPtr.Zero, out bool result) ? result : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    [DllImport("kernel32.dll")] private static extern IntPtr GetCurrentProcess();
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool IsProcessInJob(IntPtr process, IntPtr job, out bool result);
}
