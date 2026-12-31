using sk0ya.Loomo.Services.ClaudeCode;

namespace sk0ya.Loomo.App.Views;
/// <summary>
/// ShellWindow: 部屋を Claude から使う（§43.6 D・<see cref="LoomoMcpFeature"/>）を組み立てる。
/// フォーカスを奪わずに置く（<see cref="WithoutStealingFocusAsync"/>）のは部屋の焦点の仕事なのでここに残す。
/// </summary>
public partial class ShellWindow {
    /// <summary>次の頼みごとに添える知らせ（§45.6 P3・§45.4 P1）。サーバーのスレッドからも読むので、待ち行列はスレッドセーフ。</summary>
    private readonly ClaudeNoteQueue _claudeNotes = new();

    private LoomoMcpFeature? _loomoMcp;
    private LoomoMcpFeature LoomoMcp => _loomoMcp ??= CreateLoomoMcp();

    private LoomoMcpFeature CreateLoomoMcp() {
        var feature = new LoomoMcpFeature(_settings, _workspace, _claudeNotes, Viewers.Store,
            () => sk0ya.Loomo.Services.Motion.MotionGuide.Text(MotionOrders.Motion.Store, _workspace.PrimaryFolder),
            () => _paneActivity.AgentTabs()
                .Select(agent => _paneActivity.AgentSessionOf(agent.TabId)?.SessionId)
                .FirstOrDefault(id => id is { Length: > 0 }),
            ClaudeHooks, ClaudeStop, ClaudeChanges, Provenance,
            this, this, this, this, this, this,
            () => TerminalOutputs.Active, id => TerminalStatus.Title(id),
            new GrabbleStateStore(GrabbleStateStore.DefaultDirectory), () => _vm.Workspaces.ActiveWorkspace?.Id);
        feature.ReviewMarksChanged += control => _pullRequestComments.RefreshExtraMarkers(control);
        return feature;
    }

    /// <summary>操作のあと、フォーカスを元のペインへ戻す（Claude が物を置いても、人間の打鍵の行き先は変えない）。</summary>
    private async Task<T> WithoutStealingFocusAsync<T>(Func<Task<T>> act) {
        var before = _focusedRegion?.Pane;
        var result = await act();
        if (before is { } pane && _focusedRegion?.Pane != pane)
            FocusPane(pane);
        return result;
    }
}
