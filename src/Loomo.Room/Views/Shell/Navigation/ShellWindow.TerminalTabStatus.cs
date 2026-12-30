namespace sk0ya.Loomo.App.Views;

/// <summary>ShellWindow: ターミナルタブごとのいまの様子（§24.53）の配線。中身は <see cref="TerminalStatusBoard"/>。</summary>
public partial class ShellWindow {
    private TerminalStatusBoard? _terminalStatusBoard;

    /// <summary>タブはワークスペースの読み込みの途中から作られるので、最初に触れたときに作る。</summary>
    private TerminalStatusBoard TerminalStatus => _terminalStatusBoard ??= new TerminalStatusBoard(_vm.Tabs, _workspace, this);

    /// <summary>どれかのターミナルで git の取得・プル・プッシュが走っているか（裏の取得が譲る合図・§24.92）。</summary>
    public bool IsRemoteGitRunningInTerminal() => _terminalStatusBoard?.IsRemoteGitRunning() == true;
}