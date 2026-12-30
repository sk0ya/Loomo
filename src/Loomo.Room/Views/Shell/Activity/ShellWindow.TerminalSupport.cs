namespace sk0ya.Loomo.App.Views;

/// <summary>ShellWindow: ターミナルサポートペイン（§39・<see cref="TerminalSupportFeature"/>）を組み立てる。ペインの DataContext を付けるのはここ。</summary>
public partial class ShellWindow {
    private readonly TerminalSupportViewModel _terminalSupport = new();
    private TerminalSupportFeature? _terminalSupportFeature;
    private TerminalSupportFeature TerminalSupport => _terminalSupportFeature ??= new TerminalSupportFeature(
        _terminalSupport, TerminalSupportPane, EditorSupportPreviewFolder, _workspace, _paneActivity, TerminalStatus,
        TerminalOutputs, ClaudeInput, Provenance, this, this, this, this);

    private void InitializeTerminalSupport() {
        TerminalSupportPane.DataContext = _terminalSupport;
        TerminalSupportPaneHost.DataContext = _terminalSupport;
        TerminalSupport.Start();
    }

    private void RequestTerminalSupportRefresh() => _terminalSupportFeature?.RequestRefresh();
}
