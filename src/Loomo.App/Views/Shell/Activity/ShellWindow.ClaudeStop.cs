namespace sk0ya.Loomo.App.Views;

/// <summary>
/// ShellWindow: 「動きが悪くなったら Claude に直させる」（§45.6 P3）の配線。中身は <see cref="ClaudeStopGuard"/>。
/// </summary>
public partial class ShellWindow {
    private ClaudeStopGuard? _claudeStopGuard;

    private ClaudeStopGuard ClaudeStop => _claudeStopGuard ??= new ClaudeStopGuard(_settings, _workspace, () => MotionOrders.Motion, _claudeNotes);
}