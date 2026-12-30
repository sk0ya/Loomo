using sk0ya.Loomo.Core.Settings;

namespace sk0ya.Loomo.App;

/// <summary>部屋の exe の入口。ふだんは Loomo.App が <see cref="RoomApp"/> を同じプロセスの中で開くので、ここは通らない。</summary>
internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        LoomoDataPaths.Capture();
        new RoomApp(StartupArguments.Parse(args)).Run();
    }
}
