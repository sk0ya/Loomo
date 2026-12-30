using sk0ya.Loomo.Core.Settings;

namespace sk0ya.Loomo.App;

/// <summary>部屋の exe の入口。ふだんは Loomo.App が起こす。単独で起こしても部屋は開く（入口の付き添いが無いだけ）。</summary>
internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        LoomoDataPaths.Capture();
        var process = RoomProcess.Parse(args);
        var room = new RoomApp(process);
        room.Run();
        if (room.HandoffTo is not { } next)
            return 0;
        if (!process.IsSupervised)
            VersionHandoff.Start(next);   // 入口が居なければ自分で起こす
        return RoomProcess.HandoffExitCode;
    }
}
