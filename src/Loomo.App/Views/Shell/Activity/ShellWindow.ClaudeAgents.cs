namespace sk0ya.Loomo.App.Views;

/// <summary>ShellWindow: 動いている Claude Code の一覧（§38.8）の配線。中身は <see cref="ClaudeAgentsFeature"/>。</summary>
public partial class ShellWindow
{
    private ClaudeAgentsFeature? _claudeAgents;

    private ClaudeAgentsFeature ClaudeAgents => _claudeAgents ??= new ClaudeAgentsFeature(
        _paneActivity, this, this, this, this, id => _keybindings.For(id)?.Format(), ClaudeHooks.OpenSessions);
}