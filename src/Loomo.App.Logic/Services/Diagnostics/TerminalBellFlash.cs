namespace sk0ya.Loomo.App.Services;

/// <summary>ターミナルのベル（・通知・人を待ち始めた申告）で、Loomo が裏にいるときにタスクバーを点滅させるか（§24.35）。</summary>
internal static class TerminalBellFlash
{
    /// <param name="marked">見ていないタブとして袖に新しく印を残した。</param>
    /// <param name="paneWatched">ターミナルのペインが見えている。</param>
    /// <remarks>見えているタブで鳴ったときも点滅させる——Loomo が裏なら、見えていても誰も見ていない。
    /// 見えていないタブで、既に印が残っている（まだ見に来ていない）ときは鳴らし直さない（前からの約束どおり）。</remarks>
    public static bool ShouldFlash(bool marked, bool paneWatched) => marked || paneWatched;
}
