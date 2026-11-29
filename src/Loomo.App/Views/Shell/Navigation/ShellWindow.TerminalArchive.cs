namespace sk0ya.Loomo.App.Views;

/// <summary>ShellWindow: 閉じたターミナルの画面（§24.72）の配線。中身は <see cref="TerminalArchiveFeature"/>。</summary>
public partial class ShellWindow {
    private TerminalArchiveFeature? _terminalArchive;

    private TerminalArchiveFeature TerminalArchiveView => _terminalArchive ??= new TerminalArchiveFeature(() => _activeWorkspace?.Id, this, this);
}