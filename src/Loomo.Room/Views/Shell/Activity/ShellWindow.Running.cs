namespace sk0ya.Loomo.App.Views;

/// <summary>ShellWindow: 動いているもの面（§24.54）の配線。中身は <see cref="RunningFeature"/>。</summary>
public partial class ShellWindow {
    private RunningFeature? _running;

    private RunningFeature Running => _running ??= new RunningFeature(
        _vm, TerminalStatus, _paneActivity, _ptyHost, () => TerminalSessions.PersistentTerminalsEnabled, _lspWorkspace, this, this, Dispatcher);
}