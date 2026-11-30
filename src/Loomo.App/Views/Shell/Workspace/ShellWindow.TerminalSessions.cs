namespace sk0ya.Loomo.App.Views;

/// <summary>ShellWindow: <see cref="TerminalSessions"/> を組み立てる。</summary>
public partial class ShellWindow {
    private TerminalSessions? _terminalSessionsFeature;
    private TerminalSessions TerminalSessions => _terminalSessionsFeature ??= new TerminalSessions(_ptyHost, PaneActivity, TerminalEnvironmentFor, () => _terminalViews, (cwd, id) => CreateTerminalTab(cwd, id), _tabs, _vm, _settings, _terminal, _paneActivity, ClaudeHooks, this, this, this, this, this);
}
