using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace sk0ya.Loomo.Tests;

/// <summary>
/// テストのプロセスが作った窓を、作られたときに DWM で隠す（cloak）見張り。窓は表示中のまま（IsVisible・レイアウト・
/// 描画はそのまま動く）で、画面にだけ描かれない。
/// <para>テストの窓は <see cref="TestWindows.ShowOffscreen"/> で画面外に置くが、WPF はポップアップ（右クリックメニュー・
/// 表示切替など）とダイアログ（CenterOwner／CenterScreen）をモニターの中へ置き直すので、位置の指定だけでは画面に出る
/// （出てから画面外へ動かしても WPF が置き直し、取り合いの間は見えていた）。製品コードが出す窓もあるので、窓ごとではなく
/// プロセス全体を OS のイベント（作る・表示）で見張る。</para>
/// <para>窓を目で見ながらテストを直したいときは環境変数 <c>LOOMO_TEST_WINDOWS_VISIBLE=1</c> で止める。</para>
/// </summary>
internal static class TestWindowCloak
{
    private const uint EventObjectCreate = 0x8000;
    private const uint EventObjectShow = 0x8002;
    private const int DwmwaCloak = 13;
    private const uint WinEventOutOfContext = 0x0000;
    private const uint WinEventSkipOwnThread = 0x0001;
    private const int ObjIdWindow = 0;
    private const uint GaRoot = 2;

    private delegate void WinEventProc(IntPtr hook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint thread, uint time);

    // 呼ばれている間に GC に回収されないよう持っておく。
    private static WinEventProc? _proc;

#pragma warning disable CA2255 // テストのアセンブリが読み込まれたら、どのテストより先に見張りを立てる
    [ModuleInitializer]
#pragma warning restore CA2255
    internal static void Start()
    {
        if (Environment.GetEnvironmentVariable("LOOMO_TEST_WINDOWS_VISIBLE") == "1")
            return;
        var thread = new Thread(Run) { IsBackground = true, Name = "offscreen-window-guard" };
        thread.Start();
    }

    private static void Run()
    {
        _proc = OnEvent;
        var hook = SetWinEventHook(EventObjectCreate, EventObjectShow, IntPtr.Zero, _proc,
            (uint)Environment.ProcessId, 0, WinEventOutOfContext | WinEventSkipOwnThread);
        if (hook == IntPtr.Zero)
            return;
        // 外から呼ぶ形（OUTOFCONTEXT）の知らせは、このスレッドのメッセージループに届く。
        while (GetMessage(out var message, IntPtr.Zero, 0, 0) > 0)
        {
            TranslateMessage(ref message);
            DispatchMessage(ref message);
        }
    }

    private static void OnEvent(IntPtr hook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
    {
        if (idObject != ObjIdWindow || hwnd == IntPtr.Zero || GetAncestor(hwnd, GaRoot) != hwnd)
            return;
        var cloak = 1;
        DwmSetWindowAttribute(hwnd, DwmwaCloak, ref cloak, sizeof(int));   // 2 度目（表示のとき）は何も変わらない
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Msg { public IntPtr Hwnd; public uint Message; public IntPtr WParam, LParam; public uint Time; public int X, Y; }

    [DllImport("user32.dll")]
    private static extern IntPtr SetWinEventHook(uint eventMin, uint eventMax, IntPtr module, WinEventProc proc, uint processId, uint threadId, uint flags);

    [DllImport("user32.dll")]
    private static extern int GetMessage(out Msg message, IntPtr hwnd, uint min, uint max);

    [DllImport("user32.dll")]
    private static extern bool TranslateMessage(ref Msg message);

    [DllImport("user32.dll")]
    private static extern IntPtr DispatchMessage(ref Msg message);

    [DllImport("user32.dll")]
    private static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
}
