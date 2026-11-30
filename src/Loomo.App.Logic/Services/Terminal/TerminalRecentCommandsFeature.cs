using System.IO;
using sk0ya.Loomo.App.ViewModels;

namespace sk0ya.Loomo.App.Services;

/// <summary>
/// ターミナルの「最近のコマンド」（§24.20）。可視ターミナルで人間が実行し終えたコマンドを終了コード付きでワークスペースへ残し、パレットから選び直してターミナルへ送る（Enter は送らない）。
/// </summary>
internal sealed partial class TerminalRecentCommandsFeature
{
    private readonly RoomTabs _tabs;
    private readonly ShellViewModel _vm;
    private readonly CommandPaletteController Palette;
    private readonly TerminalOutputsFeature TerminalOutputs;
    private readonly IRoomPanes panes;
    private readonly IRoomWorkspace room;

    private readonly IRoomEditors editors;

    public TerminalRecentCommandsFeature(RoomTabs tabs, ShellViewModel vm, CommandPaletteController palette, TerminalOutputsFeature terminalOutputs, IRoomPanes panes, IRoomWorkspace room, IRoomEditors editors)
    {
        this.editors = editors;
        _tabs = tabs;
        _vm = vm;
        Palette = palette;
        TerminalOutputs = terminalOutputs;
        this.panes = panes;
        this.room = room;
    }

    private TerminalTab? _activeTerminalTab => _tabs.ActiveTerminal;
    private WorkspaceSnapshot? _activeWorkspace => room.Active;
    private void SaveActiveWorkspaceSnapshot(bool immediate = false) => room.Save(immediate);
    private void EnsurePaneVisibleOrSwapTopLeft(PaneKind kind) => panes.EnsureVisible(kind);
    private void FocusPane(PaneKind kind) => panes.Focus(kind);
    private void SetPaneVisible(PaneKind kind, bool visible) { if (visible) panes.Show(kind); else panes.Hide(kind); }
    private void OpenCommandPalette(PaletteMode mode = PaletteMode.All, IReadOnlyList<PaletteCommand>? items = null) => Palette.Open(mode, items);

    /// <summary>ターミナルの「最近のコマンド」（§24.20）。可視ターミナルで人間が実行し終えた
    /// コマンドを終了コード付きでワークスペースへ残し、コマンドパレットから選び直して<b>ターミナルへ送る</b>
    /// （§24.3 の「送る」＝プロンプトへ入力するだけで実行はしない。複数行はプロンプト暴発を避けてエディタで開く）。
    /// 記録は UI スレッドでスナップショットの参照を差し替えるだけで、ディスクへの書き出しは定期保存の
    /// 書き出しスレッドが引き取る（§31.15）。</summary>
    private readonly Dictionary<Guid, TerminalCommandRunTracker> _terminalRunTrackers = new();
    /// <summary>裏のワークスペースのタブで終わった実行。スナップショットは表のものしか書き出さないので、
    /// そのワークスペースへ戻ったときに積む（<see cref="ApplyPendingTerminalCommands"/>）。</summary>
    private readonly Dictionary<Guid, List<RecentTerminalCommandRun>> _pendingTerminalCommands = new();

    public void HookTerminalRecentCommands(TerminalTab tab) {
        var tracker = new TerminalCommandRunTracker();
        _terminalRunTrackers[tab.Id] = tracker;
        tab.View.CommandHistoryRecorded += (_, command) => tracker.OnCommandLine(command);
        tab.View.ShellCommandActivity += (_, e) => {
            // C／D に載るコマンド行（Terminal 1.0.37〜）を渡す——直前と同じコマンドの連続実行も毎回記録できる。
            switch (e.Phase) {
                case ShellCommandPhase.PromptStart:
                    tracker.OnPromptStart();
                    break;
                case ShellCommandPhase.CommandExecuted:
                    tracker.OnExecuted(e.CommandLine);
                    break;
                case ShellCommandPhase.CommandDone:
                    if (tracker.OnDone(e.ExitCode, DateTime.UtcNow, e.CommandLine) is { } run)
                        RecordTerminalCommandRun(tab.Id, run);
                    break;
            }
        };
        TerminalOutputs.Hook(tab);
    }

    private void RecordTerminalCommandRun(Guid tabId, RecentTerminalCommandRun run) {
        var owner = _tabs.OwnerOfTerminal(tabId);
        if (owner == Guid.Empty)
            return;   // どのワークスペースにも属さない仮のタブ（ワークスペース未選択時）は残さない
        // 1回ずつの記録（この日のまとめ・§24.23）。最近のコマンドは同じ行をまとめてしまうので別に残す。
        _vm.Trail.RecordCommandRun(owner.ToString(), run);
        if (_activeWorkspace is { } active && active.Id == owner) {
            if (RecentTerminalCommands.Record(active.RecentTerminalCommands, run) is { } updated) {
                active.RecentTerminalCommands = updated;
                SaveActiveWorkspaceSnapshot();
            }
            return;
        }
        if (!_pendingTerminalCommands.TryGetValue(owner, out var pending))
            _pendingTerminalCommands[owner] = pending = new();
        pending.Add(run);
        if (pending.Count > RecentTerminalCommands.MaxCount)
            pending.RemoveAt(0);
    }

    /// <summary>復元したワークスペースへ、裏で終わっていた実行を積む（保存は復元の最後の定期保存に乗る）。</summary>
    public void ApplyPendingTerminalCommands(WorkspaceSnapshot workspace) {
        if (!_pendingTerminalCommands.Remove(workspace.Id, out var pending))
            return;
        if (RecentTerminalCommands.RecordAll(workspace.RecentTerminalCommands, pending) is { } updated)
            workspace.RecentTerminalCommands = updated;
    }

    public void ForgetTerminalRecentCommands(Guid tabId) => _terminalRunTrackers.Remove(tabId);

    /// <summary>パレットに並べる「最近のコマンド」（新しい順）。</summary>
    public List<PaletteCommand> BuildRecentTerminalPaletteCommands() {
        var items = _activeWorkspace?.RecentTerminalCommands;
        if (items is null || items.Count == 0)
            return new();
        var now = DateTime.UtcNow;
        return items
            .Where(item => !string.IsNullOrWhiteSpace(item.Command))
            .Select(item => {
                var command = item.Command;
                return new PaletteCommand(RecentTerminalCommandCategory, RecentTerminalCommands.Title(command),
                    () => SendRecentCommandToTerminal(command)) {
                    Badge = RecentTerminalCommands.Badge(item.ExitCode),
                    Detail = RecentTerminalCommands.Detail(item, now),
                };
            })
            .ToList();
    }

    private const string RecentTerminalCommandCategory = "最近のコマンド";

    /// <summary>「最近のコマンドを選び直す」。パレットを「$ ターミナル」の探し方で開く。</summary>
    public void OpenRecentTerminalCommands() => OpenCommandPalette(PaletteMode.Terminal);

    /// <summary>選んだコマンドを可視ターミナルのプロンプトへ入力する（Enter は送らない・§24.3）。
    /// 複数行はプロンプトへ打つと行ごとに走ってしまうので、エディタの新しいタブで開く。</summary>
    public void SendRecentCommandToTerminal(string command) {
        if (RecentTerminalCommands.IsMultiline(command)) {
            _ = OpenMultilineCommandInEditorAsync(command);
            return;
        }
        SetPaneVisible(PaneKind.Terminal, true);
        _activeTerminalTab?.View.SendTerminalInput(command);
        FocusPane(PaneKind.Terminal);
    }

    /// <summary>複数行のコマンドを <c>command.ps1</c> という名前の無いタブで開く（どこにも書き戻さない）。</summary>
    private async Task OpenMultilineCommandInEditorAsync(string command) {
        await editors.OpenCopyAsync("command.ps1", command.Replace("\r\n", "\n").Replace("\n", Environment.NewLine));
        ToastService.Info("複数行のコマンドなのでエディタで開きました");
    }
}
