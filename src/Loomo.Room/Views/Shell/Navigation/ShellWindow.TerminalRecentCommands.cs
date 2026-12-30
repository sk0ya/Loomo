namespace sk0ya.Loomo.App.Views;

/// <summary>ShellWindow: <see cref="TerminalRecentCommandsFeature"/> を組み立てる。</summary>
public partial class ShellWindow {
    private TerminalRecentCommandsFeature? _terminalRecentCommandsFeature;
    private TerminalRecentCommandsFeature TerminalRecentCommands => _terminalRecentCommandsFeature ??= new TerminalRecentCommandsFeature(_tabs, _vm, Palette, TerminalOutputs, this, this, this);
}
