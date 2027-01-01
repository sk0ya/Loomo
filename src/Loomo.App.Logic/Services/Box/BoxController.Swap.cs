using sk0ya.Loomo.Services.Terminal;

namespace sk0ya.Loomo.App.Services;

/// <summary>映す部屋の入れ替え。部屋の窓は別のプロセスのものなので、「出て」と頼んでも、その部屋の手が空くまで出てこない。
/// 前の部屋をすぐ隠すと、そのあいだ箱の地か描きかけの窓が見える。新しい部屋が描き終えたと返すまで、前の部屋を手前に残す。</summary>
internal sealed partial class BoxController
{
    /// <summary>新しい部屋を待つ長さの上限。固まった部屋に付き合って、切り替わらないように見せない。</summary>
    private static readonly TimeSpan SwapWait = TimeSpan.FromMilliseconds(300);

    private int _swap;

    /// <summary>入れ替えの間、手前に残す部屋。新しく出す部屋があるときだけ残す。まだ描けていない部屋は残しても空なので、
    /// 残すのはその前から映っていたものだけ。</summary>
    internal static List<BoxRoom> Staying(IEnumerable<BoxRoom> rooms, IReadOnlyList<BoxRoom> shown)
        => shown.Any(r => r is { IsUp: true, Visible: false, Fullscreen: false })
            ? [.. rooms.Where(r => r is { IsUp: true, Visible: true, Fullscreen: false, Drawing: false } && !shown.Contains(r))]
            : [];

    /// <summary>新しい部屋を出す前に、残す部屋を手前へ上げておく。</summary>
    private void BeginSwap(IReadOnlyList<BoxRoom> shown)
    {
        foreach (var room in shown.Where(r => r.Leaving))
        {
            // 隠す前に戻ってきた。
            room.Leaving = false;
            if (!_raised && room is { IsUp: true, Fullscreen: false })
                BoxNative.Lower(room.Window);
        }
        if (!IsInFront || _away || _overview || Staying(_layout.Rooms, shown) is not { Count: > 0 } staying)
            return;
        foreach (var room in staying.Where(r => !r.Leaving))
        {
            BoxNative.Raise(room.Window);
            room.Leaving = true;
        }
        _view?.KeepToolWindowsInFront(true);   // 設定の窓は、上げた部屋よりさらに上
    }

    /// <summary>映さなくなった部屋のうち、待たなくてよいものを隠す。</summary>
    private void HideUnshown(IReadOnlyList<BoxRoom> shown)
    {
        foreach (var room in _layout.Rooms.Where(r => r is { IsUp: true, Visible: true } && (!r.Leaving || shown.Count == 0) && !shown.Contains(r)))
            Hide(room);
    }

    private static void Hide(BoxRoom room)
    {
        BoxNative.Hide(room.Window);
        room.Visible = room.Leaving = room.Drawing = false;
    }

    /// <summary>新しく出した部屋が描き終えるのを待ち、前の部屋を隠す。</summary>
    private async Task SwapAsync(IReadOnlyList<BoxRoom> entering)
    {
        var swap = ++_swap;
        var clock = Stopwatch.StartNew();
        var drawn = Task.WhenAll(entering.Select(DrawnAsync));
        await Task.WhenAny(drawn, Task.Delay(SwapWait));
        var held = clock.ElapsedMilliseconds;
        if (swap == _swap)   // 続けて別の部屋へ移ったら、そちらが描けるまで残す
            foreach (var room in _layout.Rooms.Where(r => r is { IsUp: true, Leaving: true }).ToList())
                Hide(room);
        var answers = await drawn;
        for (var i = 0; i < entering.Count; i++)
            TerminalTraceLog.Current?.RoomSwap(held, answers[i].Ms, answers[i].Drawn?.Shown, answers[i].Drawn?.Painted);
    }

    private static async Task<(long Ms, RoomDrawn? Drawn)> DrawnAsync(BoxRoom room)
    {
        room.Drawing = true;
        var clock = Stopwatch.StartNew();
        var reply = await room.AskAsync(BoxOps.Drawn);
        room.Drawing = false;
        return (clock.ElapsedMilliseconds, BoxOps.Read<RoomDrawn>(reply?.Payload));
    }
}
