namespace sk0ya.Loomo.App.Views;
/// <summary>
/// ShellWindow: 動きで読む（§44.3）と言いつけ（§44.4）の配線。中身は <see cref="MotionAndOrders"/>（部屋の窓口を通して
/// Viewer・エディタ・Diff・窓に触れる）。ここはそれを作るだけ。
/// </summary>
public partial class ShellWindow {
    private MotionAndOrders? _motionOrders;

    /// <summary>動きの記録は ClaudeStop・MCP からも初期化の前に引かれるので、最初に触れたときに作る（時刻の見回りは Start から）。</summary>
    private MotionAndOrders MotionOrders => _motionOrders ??= new MotionAndOrders(
        _workspace, _paneActivity, _claudeNotes, this, this, this, this, () => ClaudeProvenance,
        (session, promptLine, usageKey) => Provenance.OpenTurnDiff(session, promptLine, usageKey), Dispatcher);
}
