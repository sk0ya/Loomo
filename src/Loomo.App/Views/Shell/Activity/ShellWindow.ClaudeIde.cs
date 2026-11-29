using Terminal.Sessions;

namespace sk0ya.Loomo.App.Views;
/// <summary>
/// ShellWindow: Claude Code の IDE 連携（§38）の配線。中身は <see cref="ClaudeIdeIntegration"/>（部屋の窓口
/// <see cref="IRoomEditors"/>・<see cref="IRoomDiff"/> を通してタブと Diff に触れる）。ここはそれを作り、
/// エディタとターミナルにつなぐだけ。
/// </summary>
public partial class ShellWindow {
    private ClaudeIdeIntegration? _claudeIdeIntegration;

    /// <summary>エディタは初期化の途中からも作られるので、最初に触れたときに作る（サーバーの開始は <see cref="StartClaudeIde"/>）。</summary>
    private ClaudeIdeIntegration ClaudeIde
        => _claudeIdeIntegration ??= new ClaudeIdeIntegration(_vm, _settings, _workspace, this, this, Dispatcher);

    private void StartClaudeIde() {
        _vm.ClaudeChanges.ShowRequested += ClaudeChanges.ShowPlace;
        ClaudeIde.Start();
    }

    /// <summary>ターミナルのシェルへ渡す環境変数。タブの ID は Claude Code のフックが「どのタブの claude か」を
    /// Loomo へ名乗るのに使う（§24.1.1）。</summary>
    private Dictionary<string, string> TerminalEnvironmentFor(Guid tabId) {
        var environment = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) {
            ["LOOMO_TERMINAL_TAB"] = tabId.ToString(),
        };
        foreach (var (key, value) in ClaudeIde.TerminalEnvironment)
            environment[key] = value;
        if (ClaudeHooks.PipeName is { } pipe)
            environment["LOOMO_CLAUDE_HOOK_PIPE"] = pipe;
        EditWait.AddEnvironment(environment);
        return environment;
    }
    private static TerminalSessionRequest WithEnvironment(TerminalSessionRequest request, IReadOnlyDictionary<string, string> extra) {
        var merged = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in request.EnvironmentVariables)
            merged[key] = value;
        foreach (var (key, value) in extra)
            merged[key] = value;
        return request with { EnvironmentVariables = merged };
    }
}
