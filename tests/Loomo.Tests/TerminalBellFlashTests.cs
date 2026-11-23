using sk0ya.Loomo.App.Services;
using Xunit;

namespace sk0ya.Loomo.Tests;

/// <summary>Loomo が裏にいるときのベルの点滅（§24.35）。見えているタブで鳴っても、人がほかのアプリにいれば知らせる。</summary>
public sealed class TerminalBellFlashTests
{
    [Fact]
    public void VisibleTabBellFlashesWhenLoomoIsBehind()
    {
        var tracker = new PaneActivityTracker();
        var marked = tracker.TerminalBellRang(System.Guid.NewGuid(), paneWatched: true);

        Assert.False(marked);   // 見えているので袖には残さない
        Assert.True(TerminalBellFlash.ShouldFlash(marked, paneWatched: true));
    }

    [Fact]
    public void UnseenTabBellFlashesOnceUntilSeen()
    {
        var tracker = new PaneActivityTracker();
        var tab = System.Guid.NewGuid();

        Assert.True(TerminalBellFlash.ShouldFlash(tracker.TerminalBellRang(tab, paneWatched: false), paneWatched: false));
        Assert.False(TerminalBellFlash.ShouldFlash(tracker.TerminalBellRang(tab, paneWatched: false), paneWatched: false));
    }
}
