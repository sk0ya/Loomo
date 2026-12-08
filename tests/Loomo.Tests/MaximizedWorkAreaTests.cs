using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Shell;
using System.Windows.Threading;
using sk0ya.Loomo.App.Views;
using Xunit;

namespace sk0ya.Loomo.Tests;

/// <summary>自前キャプションの窓（WindowStyle=None＋WindowChrome）を最大化しても、タスクバーを除いた作業領域に収まる。
/// 何もしないとモニター全体（タスクバーの上まで）へ最大化される——切り離しウィンドウ・設定ウィンドウで起きていた。</summary>
[Collection(WpfWindowCollection.Name)]
public class MaximizedWorkAreaTests
{
    [Fact]
    public void 最大化した窓は作業領域ちょうどに収まる()
    {
        RunSta(() =>
        {
            var window = NewChromeWindow();
            window.SourceInitialized += (_, _) => MaximizedWorkArea.Attach(window);
            try
            {
                window.ShowOffscreen();
                window.WindowState = WindowState.Maximized;
                Settle(window);
                var (rect, work) = RectAndWorkArea(window);
                Assert.Equal(work, rect);

                // 最小化から最大化へ戻したときも同じ。
                window.WindowState = WindowState.Minimized;
                Settle(window);
                window.WindowState = WindowState.Maximized;
                Settle(window);
                (rect, work) = RectAndWorkArea(window);
                Assert.Equal(work, rect);

                // 通常の大きさには口を出さない。
                window.WindowState = WindowState.Normal;
                Settle(window);
                (rect, _) = RectAndWorkArea(window);
                Assert.NotEqual(work, rect);
            }
            finally
            {
                window.Close();
            }
        });
    }

    private static Window NewChromeWindow()
    {
        var window = new Window
        {
            WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.CanResize,
            Width = 400,
            Height = 300,
        };
        WindowChrome.SetWindowChrome(window, new WindowChrome
        {
            CaptionHeight = 30,
            ResizeBorderThickness = new Thickness(6),
            GlassFrameThickness = new Thickness(0),
            UseAeroCaptionButtons = false,
        });
        return window;
    }

    private static void Settle(Window window)
        => window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);

    private static ((int, int, int, int) Rect, (int, int, int, int) Work) RectAndWorkArea(Window window)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        Assert.True(GetWindowRect(hwnd, out var r));
        var info = new MonitorInfo { cbSize = Marshal.SizeOf<MonitorInfo>() };
        Assert.True(GetMonitorInfo(MonitorFromWindow(hwnd, 2), ref info));
        return ((r.Left, r.Top, r.Right, r.Bottom),
            (info.rcWork.Left, info.rcWork.Top, info.rcWork.Right, info.rcWork.Bottom));
    }

    private static void RunSta(Action action)
    {
        Exception? exception = null;
        var thread = new Thread(() =>
        {
            try { action(); }
            catch (Exception ex) { exception = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (exception is not null) throw exception;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect32 { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo { public int cbSize; public Rect32 rcMonitor, rcWork; public uint dwFlags; }

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out Rect32 rect);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);

    [DllImport("user32.dll")]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
}
