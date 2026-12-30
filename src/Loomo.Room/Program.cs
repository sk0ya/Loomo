using sk0ya.Loomo.Core.Settings;

namespace sk0ya.Loomo.App;

/// <summary>部屋の exe の入口。起こすのは Loomo.App だけ。じかに起こされたら Loomo.App を同じ引数で起こして終わる
/// （動いている間に箱が落ちたら、閉じて箱を起こし直す）。</summary>
internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        LoomoDataPaths.Capture();
        var process = RoomProcess.Parse(args);
        if (process.Supervisor is null)
            return RoomProcess.StartBox(args) ? 0 : 1;
        if (LoomoExecutables.AppPath is { } box)
            BoxNative.JoinTaskbarOf(box);
        var room = new RoomApp(process);
        var code = room.Run();
        if (room.HandoffTo is not { } next)
            return code;
        if (!process.IsSupervised)   // 箱が居なければ自分で起こす
        {
            BoxRevival.WaitForSiblings(process.Supervisor.Value, TimeSpan.FromSeconds(15));
            VersionHandoff.Start(next, room.ReviveFolder);
        }
        return RoomProcess.HandoffExitCode;
    }
}
