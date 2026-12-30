using sk0ya.Loomo.Core.Settings;

namespace sk0ya.Loomo.App;

/// <summary>部屋の exe の入口。起こすのは Loomo.App だけ。じかに起こされたら Loomo.App を同じ引数で起こして終わる
/// （動いている間に箱が落ちた部屋は、そのまま単独の窓として使え続ける）。</summary>
internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        LoomoDataPaths.Capture();
        var process = RoomProcess.Parse(args);
        if (process.Supervisor is null)
            return RoomProcess.StartBox(args) ? 0 : 1;
        var room = new RoomApp(process);
        room.Run();
        if (room.HandoffTo is not { } next)
            return 0;
        if (!process.IsSupervised)
            VersionHandoff.Start(next);   // 入口が居なければ自分で起こす
        return RoomProcess.HandoffExitCode;
    }
}
