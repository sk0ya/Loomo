namespace sk0ya.Loomo.App.Views;
/// <summary>ShellWindow: ターミナルの出力の置き場（§24.21 <see cref="TerminalOutputsFeature"/>）と
/// 留守中・この日のまとめ（§24.22・§24.23 <see cref="AwaySummaryFeature"/>）を組み立てる。</summary>
public partial class ShellWindow {
    private TerminalOutputsFeature? _terminalOutputs;
    private TerminalOutputsFeature TerminalOutputs => _terminalOutputs ??= CreateTerminalOutputs();

    private TerminalOutputsFeature CreateTerminalOutputs() {
        var feature = new TerminalOutputsFeature(
            tabId => _terminalWorkspaces.FirstOrDefault(pair => pair.Value.Tabs.Any(t => t.Id == tabId)).Key,
            () => _activeWorkspace?.Id, this, this, this);
        feature.Recorded += RequestTerminalSupportRefresh;
        return feature;
    }

    private AwaySummaryFeature? _away;
    private AwaySummaryFeature Away => _away ??= new AwaySummaryFeature(
        _vm.AwaySummary, _vm.Trail, _git, () => _activeWorkspace, TerminalOutputs, this, this, this, this);
}
