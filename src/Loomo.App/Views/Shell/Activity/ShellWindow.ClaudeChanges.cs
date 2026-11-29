namespace sk0ya.Loomo.App.Views;

/// <summary>ShellWindow: Claude がしたことを Diff で見る入口（§15.4・§15.4.1）の配線。中身は <see cref="ClaudeChangesFeature"/>。</summary>
public partial class ShellWindow {
    private ClaudeChangesFeature? _claudeChanges;

    private ClaudeChangesFeature ClaudeChanges => _claudeChanges ??= new ClaudeChangesFeature(
        _vm, _git, _workspace, _paneActivity, this, this, this, this);
}