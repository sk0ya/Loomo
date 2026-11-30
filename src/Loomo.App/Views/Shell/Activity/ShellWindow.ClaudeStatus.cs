namespace sk0ya.Loomo.App.Views;

/// <summary>ShellWindow: Claude Code の接続の状態（§45.3 P0d）と添える知らせ（§45.4 P1）の配線。中身は <see cref="ClaudeStatusFeature"/>。</summary>
public partial class ShellWindow {
    private ClaudeStatusFeature? _claudeStatus;

    private ClaudeStatusFeature ClaudeStatus => _claudeStatus ??= new ClaudeStatusFeature(
        _claudeNotes, ClaudeHooks, ClaudeAgents, this,
        () => _loomoMcp?.IsRunning == true, () => LoomoMcp.CopyRegistrationCommand(),
        () => {
            if (_activeEditorTab is { IsRealized: true } active)
                _pullRequestComments.RefreshExtraMarkers(active.Control);
        });
}