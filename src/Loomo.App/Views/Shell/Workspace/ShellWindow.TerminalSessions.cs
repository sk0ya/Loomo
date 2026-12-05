namespace sk0ya.Loomo.App.Views;

/// <summary>ShellWindow: <see cref="TerminalSessions"/> を組み立てる。</summary>
public partial class ShellWindow {
    private TerminalSessions? _terminalSessionsFeature;
    private TerminalSessions TerminalSessions => _terminalSessionsFeature ??= CreateTerminalSessions();

    private TerminalSessions CreateTerminalSessions() {
        var sessions = new TerminalSessions(_ptyHost, PaneActivity, TerminalEnvironmentFor, () => _terminalViews, (cwd, id) => CreateTerminalTab(cwd, id), _tabs, _vm, _settings, _terminal, _paneActivity, ClaudeHooks, this, this, this, this, this);
        // 乗り換えで消えた Claude の変更の札を、繋ぎ直したタブの会話の記録から出し直す（§34.6・§15.4）。
        sessions.RestoredClaudeFound += ClaudeChanges.OnRestored;
        return sessions;
    }
}
