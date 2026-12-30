using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace sk0ya.Loomo.App.Services;

/// <summary>
/// UI スレッドが最後に受け取った窓メッセージの種類の番号と時刻を控える（設計 §34.14）。クリックやコピーの通知のように、
/// 窓が直接受け取って走る処理には Dispatcher の名前が無いので、止まったときの手がかりにする。
/// 残すのは番号と時刻だけで、どのキーか・どの窓か・中身は読まない。
/// </summary>
internal sealed class UiMessageMarks : IDisposable
{
    // 1 つの値に詰める（上位 = 時刻 ms、下位 16 ビット = 番号）。書くのは UI スレッド、読むのは見張りのスレッド。
    private long _posted;
    private long _sent;
    private readonly HookProc _onPosted;   // ネイティブから呼ばれるので、GC に回収されないよう持っておく
    private readonly HookProc _onSent;
    private IntPtr _postedHook;
    private IntPtr _sentHook;

    /// <summary>見張りたい UI スレッドで作る。</summary>
    public UiMessageMarks()
    {
        _onPosted = OnPosted;
        _onSent = OnSent;
        var thread = GetCurrentThreadId();
        _postedHook = SetWindowsHookEx(WhGetMessage, _onPosted, IntPtr.Zero, thread);
        _sentHook = SetWindowsHookEx(WhCallWndProc, _onSent, IntPtr.Zero, thread);
    }

    /// <summary>最後に列から取り出したもの（クリック・キー・コピーの通知など）。まだ無ければ番号 0。</summary>
    public (int Message, long AgoMs) LastPosted => Read(ref _posted);

    /// <summary>最後に直に送られてきたもの（ほかのアプリや Windows からの問い合わせ・窓の切り替えなど）。まだ無ければ番号 0。</summary>
    public (int Message, long AgoMs) LastSent => Read(ref _sent);

    /// <summary>作ったスレッドで呼ぶ。</summary>
    public void Dispose()
    {
        if (_postedHook != IntPtr.Zero) UnhookWindowsHookEx(_postedHook);
        if (_sentHook != IntPtr.Zero) UnhookWindowsHookEx(_sentHook);
        _postedHook = _sentHook = IntPtr.Zero;
    }

    private static (int, long) Read(ref long mark)
    {
        var value = Volatile.Read(ref mark);
        return value == 0 ? (0, 0) : ((int)(value & 0xFFFF), Environment.TickCount64 - (value >> 16));
    }

    private static void Write(ref long mark, int message)
        => Volatile.Write(ref mark, (Environment.TickCount64 << 16) | (uint)(message & 0xFFFF));

    private IntPtr OnPosted(int code, IntPtr wParam, IntPtr lParam)
    {
        // 覗いただけ（PM_NOREMOVE）のものは、まだ処理されない。
        if (code >= 0 && wParam == PmRemove)
        {
            // 登録名のメッセージは控えない。WPF はキーなどを処理している途中で自分の合図（DispatcherProcessQueue）を列から
            // 取り除くので、控えると本当の番号が消える。合図から走る処理には Dispatcher の処理の名前がある。
            var message = Marshal.ReadInt32(lParam, IntPtr.Size);   // MSG.message
            if (message < FirstRegistered) Write(ref _posted, message);
        }
        return CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
    }

    private IntPtr OnSent(int code, IntPtr wParam, IntPtr lParam)
    {
        if (code >= 0) Write(ref _sent, Marshal.ReadInt32(lParam, IntPtr.Size * 2));   // CWPSTRUCT.message
        return CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
    }

    private const int WhGetMessage = 3;
    private const int WhCallWndProc = 4;
    private const nint PmRemove = 1;
    private const int FirstRegistered = 0xC000;

    private delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr SetWindowsHookEx(int kind, HookProc proc, IntPtr module, uint threadId);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")] private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
}
