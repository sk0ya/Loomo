namespace sk0ya.Loomo.App.Views;
/// <summary>
/// ShellWindow: 出自（§43）の配線。中身は <see cref="ClaudeProvenanceFeature"/>。ここは軌跡の展開ビュー（XAML の TrailTimeline）に
/// Claude の段の材料と押されたときの行き先をつなぐだけ。
/// </summary>
public partial class ShellWindow {
    private ClaudeProvenanceFeature? _claudeProvenanceFeature;

    private ClaudeProvenanceFeature Provenance => _claudeProvenanceFeature ??= new ClaudeProvenanceFeature(
        _workspace, this, this, this, this, this,
        (path, line, tabId) => {
            TerminalSideModel.Open(harness: false);
            return _terminalSupport.ShowRecordAsync(path, line, tabId);
        }, ClaudeHooks.ResumeSession,
        _paneActivity.TabOfRunningSession);

    private ClaudeConversationSearchFeature? _claudeConversationSearch;
    private ClaudeConversationSearchFeature ClaudeConversations => _claudeConversationSearch ??= new ClaudeConversationSearchFeature(
        _workspace, this, this, Provenance.OpenRecord, ClaudeHooks.ResumeSession, ClaudeHooks.ForkSession);

    /// <summary>行を書いた頼みごとの索引（エディタの blame・動きの記録・MCP も引く）。</summary>
    private sk0ya.Loomo.Services.ClaudeCode.ClaudeProvenanceIndex ClaudeProvenance => Provenance.Index;

    private void OnTrailTimelineLoaded(object sender, RoutedEventArgs e) {
        if (TrailTimeline.ClaudeTurnsProvider is not null)
            return;
        TrailTimeline.ClaudeTurnsProvider = Provenance.TurnsOfDay;
        Provenance.DayTurnsChanged += TrailTimeline.RefreshClaude;
        TrailTimeline.ClaudeTurnClicked += (_, turn) => Provenance.OpenTurnFromTrail(turn);
    }
}