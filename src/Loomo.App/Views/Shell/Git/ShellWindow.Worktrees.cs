namespace sk0ya.Loomo.App.Views;

/// <summary>ShellWindow: Git ペインのワークツリーを部屋のどこへ開くか（<see cref="WorktreeRoomFeature"/>）を組み立てる。</summary>
public partial class ShellWindow {
    private WorktreeRoomFeature? _worktrees;
    private WorktreeRoomFeature Worktrees => _worktrees ??= new WorktreeRoomFeature(
        _vm, _workspace,
        () => _paneActivity.AgentTabs().Select(agent => new WorktreeAgentSighting(agent.State, agent.TranscriptPath,
            CurrentTerminalWorkspace.AllTabs.FirstOrDefault(t => t.Id == agent.TabId)?.View.WorkingDirectory)),
        this, this, this, this, this, this);
}
