using sk0ya.Loomo.Services.Terminal;

namespace sk0ya.Loomo.App.Services;

/// <summary>箱が部屋を覆ったままにならないようにする所。箱の面には部屋の写しが映るので、覆っても見た目は変わらず、マウスだけが
/// 部屋へ届かなくなる。どの順で起きても直るよう、結果（部屋のあるはずの場所で箱がマウスを受けた）で見つけて並べ直す。</summary>
internal sealed partial class BoxController
{
    private static readonly TimeSpan LowerWait = TimeSpan.FromSeconds(10);
    private bool _waitingLower, _uncovering;

    /// <summary>部屋が最前面から下りるのを待って、並べ直す。</summary>
    private async Task OrderWhenLoweredAsync(BoxRoom room)
    {
        if (_waitingLower)
            return;
        _waitingLower = true;
        var clock = Stopwatch.StartNew();
        while (!_raised && !_closing && room.IsUp && BoxNative.IsTopmost(room.Window) && clock.Elapsed < LowerWait)
            await Task.Delay(30);
        _waitingLower = false;
        Trace("room-lowered-late", clock.ElapsedMilliseconds);
        if (_raised || _closing || room.IsUp && BoxNative.IsTopmost(room.Window))
            return;   // 下りないままなら部屋が手前にいるので、覆ってはいない
        Order();
        RaiseOwnDialog();
    }

    /// <summary>並べ替えで箱と一緒に部屋の後ろへ連れて行かれる、箱が出した前面の窓を上げ直す。</summary>
    private void RaiseOwnDialog()
    {
        var front = BoxNative.GetForegroundWindow();
        if (_ownDialogs.Contains(front))
            BoxNative.Raise(front);
    }

    /// <summary>箱の面がマウスを受けた。</summary>
    public void OnCursorOverBox()
    {
        if (!_uncovering && CoveredRoom() is { } room)
            _ = UncoverAsync(room);
    }

    /// <summary>カーソルの下にいるはずなのに、箱に覆われている部屋。</summary>
    private BoxRoom? CoveredRoom()
    {
        if (_view is not { IsMinimized: false } view || _closing || _away || _overview || _sizing || BoxNative.Cursor is not { } at)
            return null;
        for (var i = 0; i < _layout.Shown.Count; i++)
            if (_layout.Shown[i] is { IsUp: true, Visible: true, Fullscreen: false, Veiled: false } room
                && view.Slot(i) is { } slot && at.X >= slot.Left && at.X < slot.Right && at.Y >= slot.Top && at.Y < slot.Bottom)
                return IsCovered(room) ? room : null;
        return null;
    }

    private bool IsCovered(BoxRoom room) => _view is { } view && room.IsUp && BoxNative.IsAbove(view.Handle, room.Window);

    private async Task UncoverAsync(BoxRoom room)
    {
        _uncovering = true;
        var clock = Stopwatch.StartNew();
        await Task.Delay(80);   // 出し入れの途中なら、ひとりでに済む
        var tries = 0;
        for (; tries < 20 && !_closing && !_away && !_overview && room is { Visible: true, Fullscreen: false } && IsCovered(room); tries++)
        {
            if (tries == 0)
                Trace("box-covers-room");
            Uncover(room);
            await Task.Delay(Math.Min(50 * (tries + 1), 500));   // 部屋が忙しい間は、下りる・上がるのが遅れる
        }
        if (tries > 0)
            Trace(IsCovered(room) ? "box-still-covers" : "box-uncovered", clock.ElapsedMilliseconds, tries);
        _uncovering = false;
    }

    private void Uncover(BoxRoom room)
    {
        if (_view is not { } view)
            return;
        if (BoxNative.GetForegroundWindow() == view.Handle)
        {
            _raised = false;   // 上げたつもりでも、実際には上がっていない
            Raise();
            GiveForegroundSoon();
        }
        else if (!BoxNative.IsTopmost(room.Window))
        {
            BoxNative.PutBelow(view.Handle, room.Window);
            RaiseOwnDialog();
        }
    }

    /// <summary>重なりの出来事を残す（窓の状態と時間だけ。題名や中身は残さない）。</summary>
    private void Trace(string kind, long ms = 0, int tries = 0)
    {
        if (TerminalTraceLog.Current is not { } log || _view is not { } view)
            return;
        var window = BoxNative.GetForegroundWindow();
        var front = window == view.Handle ? "box" : BoxNative.ProcessOf(window) == Environment.ProcessId ? "box-dialog"
            : RoomAt(window) is { } room ? room == Active ? "room" : "other-room" : "other-app";
        log.Box(kind, front, _raised, _giving, view.HoldsForeground, BoxNative.IsTopmost(view.Handle),
            Active is { IsUp: true } active && BoxNative.IsTopmost(active.Window), ms, tries);
    }
}
