using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;

namespace RoomBox;

/// <summary>
/// 箱：<c>RoomBox.exe [--fit overlay|owner|child] [--follow event|poll] [--log 場所] --room "名前|exe|引数" …</c>
/// ダミーの部屋：<c>RoomBox.exe --dummy 名前 [--log 場所]</c>。exe を省いた --room はダミーを起こす。
/// </summary>
internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        string fit = "overlay", follow = "event";
        string? dummy = null;
        var rooms = new List<string>();
        for (var i = 0; i + 1 < args.Length; i += 2)
        {
            var value = args[i + 1];
            switch (args[i])
            {
                case "--fit": fit = value; break;
                case "--follow": follow = value; break;
                case "--log": Log.Path = value; break;
                case "--dummy": dummy = value; break;
                case "--room": rooms.Add(value); break;
                default: throw new ArgumentException(args[i]);
            }
        }
        var app = new Application();
        if (dummy is not null)
            app.Run(new DummyRoom(dummy));
        else
            app.Run(new BoxWindow(Enum.Parse<Fit>(fit, ignoreCase: true), follow == "poll",
                rooms.Select(Room.Parse).ToList()));
    }
}

/// <summary>収め方。Overlay が本命で、あとは固まりが伝わるかの比較用（Detached＝子窓にしてから入力のつながりだけ切る）。</summary>
internal enum Fit { Overlay, Owner, Child, Detached }

/// <summary>1 行 1 件の記録。箱とダミーの両方が同じファイルへ足す。</summary>
internal static class Log
{
    public static string? Path;
    private static readonly object Gate = new();
    private static readonly JsonSerializerOptions Options = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static void Write(string kind, object data)
    {
        if (Path is null)
            return;
        var line = JsonSerializer.Serialize(new { t = DateTime.Now.ToString("HH:mm:ss.fff"), kind, data }, Options) + "\n";
        lock (Gate)
        {
            for (var attempt = 0; attempt < 200; attempt++)
            {
                try
                {
                    using var stream = new FileStream(Path, FileMode.Append, FileAccess.Write, FileShare.Read)   /* 書き手は 1 つずつ（Append でもプロセスをまたぐと上書きし合う） */;
                    stream.Write(System.Text.Encoding.UTF8.GetBytes(line));
                    return;
                }
                catch (IOException) { Thread.Sleep(1); }
            }
        }
    }
}

/// <summary>部屋 1 つ＝プロセス 1 つ。</summary>
internal sealed class Room(string name, string exe, string arguments)
{
    public string Name { get; } = name;
    public Process? Process;
    public IntPtr Window;
    public bool Shown;

    public bool Alive => Window != IntPtr.Zero;

    public static Room Parse(string text)
    {
        var parts = text.Split('|');
        return parts.Length >= 2
            ? new Room(parts[0], parts[1], parts.Length > 2 ? parts[2] : "")
            : new Room(text, Environment.ProcessPath!, $"--dummy {text}" + (Log.Path is { } log ? $" --log \"{log}\"" : ""));
    }

    public void Start() => Process = Process.Start(new ProcessStartInfo(exe, arguments) { UseShellExecute = false });

    /// <summary>そのプロセスの主な窓（持ち主の無い、見えていて十分に大きい窓）。</summary>
    public IntPtr FindWindow()
    {
        var found = IntPtr.Zero;
        var pid = (uint)Process!.Id;
        Native.EnumWindows((hwnd, _) =>
        {
            Native.GetWindowThreadProcessId(hwnd, out var owner);
            if (owner != pid || !Native.IsWindowVisible(hwnd) || Native.GetWindow(hwnd, 4) != IntPtr.Zero)
                return true;
            Native.GetWindowRect(hwnd, out var r);
            if (r.Right - r.Left < 300)
                return true;
            found = hwnd;
            return false;
        }, IntPtr.Zero);
        return found;
    }
}
