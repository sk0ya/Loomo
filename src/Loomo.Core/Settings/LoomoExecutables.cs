using System.Diagnostics;

namespace sk0ya.Loomo.Core.Settings;

/// <summary>
/// Loomo の実行ファイル。人が起こす入口（<see cref="App"/>）と、ワークスペース 1 つを受け持つ部屋（<see cref="Room"/>）の 2 つが
/// 同じフォルダーに並ぶ。登録・タスクバー・「別ウィンドウで開く」が指すのはいつも入口、端末やエディタを持っているのは部屋。
/// </summary>
public static class LoomoExecutables
{
    public const string App = "sk0ya.Loomo.App";
    public const string Room = "sk0ya.Loomo.Room";

    /// <summary>入口の exe。部屋のプロセスから呼んでも入口を返す。無ければ（テストなど）このプロセスの exe。</summary>
    public static string? AppPath => PathOf(App) ?? Environment.ProcessPath;

    /// <summary>部屋の exe。無ければ null。</summary>
    public static string? RoomPath => PathOf(Room);

    private static string? PathOf(string name)
        => Path.Combine(AppContext.BaseDirectory, name + ".exe") is var path && File.Exists(path) ? path : null;

    /// <summary>Loomo のプロセス名か（部屋を自分の中で開いていたころの版は、入口の名前で部屋を持っている）。</summary>
    public static bool IsLoomo(string? processName)
        => string.Equals(processName, App, StringComparison.OrdinalIgnoreCase)
           || string.Equals(processName, Room, StringComparison.OrdinalIgnoreCase);

    /// <summary>その PID の Loomo が動いているか（PID が別のプロセスに使い回されていたら false）。</summary>
    public static bool IsAlive(int processId)
    {
        try
        {
            using var process = Process.GetProcessById(processId);
            return !process.HasExited && IsLoomo(process.ProcessName);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }

    /// <summary>Loomo が 1 つでも動いているか。</summary>
    public static bool AnyRunning()
    {
        var running = Process.GetProcessesByName(App).Concat(Process.GetProcessesByName(Room)).ToList();
        foreach (var process in running)
            process.Dispose();
        return running.Count > 0;
    }
}
