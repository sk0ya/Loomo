using sk0ya.Loomo.App.Views;
using System.IO;
using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.Core.Files;

namespace sk0ya.Loomo.App.Services;

/// <summary>
/// 作業を始める（チケット・ブランチからワークツリーを作り、そこで Claude Code を起こす）。
/// </summary>
internal sealed partial class WorkStartFeature
{
    private readonly RoomTabs _tabs;
    private readonly ShellViewModel _vm;
    private readonly TerminalService _terminal;
    private readonly IRoomPanes panes;
    private readonly IRoomWorkspace room;
    private readonly IRoomTerminals terminals;
    private readonly IRoomWindow window;

    private readonly WorktreeCreatePrompt worktreeCreate;

    /// <param name="worktreeCreate">ワークツリー作成ダイアログ。</param>
    public WorkStartFeature(WorktreeCreatePrompt worktreeCreate, RoomTabs tabs, ShellViewModel vm, TerminalService terminal, IRoomPanes panes, IRoomWorkspace room, IRoomTerminals terminals, IRoomWindow window)
    {
        this.worktreeCreate = worktreeCreate;
        _tabs = tabs;
        _vm = vm;
        _terminal = terminal;
        this.panes = panes;
        this.room = room;
        this.terminals = terminals;
        this.window = window;
    }

    private System.Windows.Threading.Dispatcher Dispatcher => window.Window.Dispatcher;
    private List<TerminalTab> _terminalTabs => _tabs.Terminals;
    private WorkspaceSnapshot? _activeWorkspace => room.Active;
    private WorkspaceTransitionGate _workspaceTransition => room.Transition;
    private void SaveActiveWorkspaceSnapshot(bool immediate = false) => room.Save(immediate);
    private void FocusPane(PaneKind kind) => panes.Focus(kind);
    private void SetPaneVisible(PaneKind kind, bool visible) { if (visible) panes.Show(kind); else panes.Hide(kind); }
    private void ActivateTerminalTab(Guid id, bool focusView = true) => terminals.Activate(id, focusView);

    /// <summary>
    /// 課題から作業を始める（§24.56）。Work Items の行・GitHub の Issue から、課題の番号入りのブランチと
    /// ワークツリーを作り（§24.17 の作成ダイアログに初期値を入れて開く）、部屋として開き、望めばその部屋の新しいターミナルで
    /// Claude Code を課題の文面つきで起動する。GitKraken Desktop 12.4 の「Issue からエージェントのセッションを始める」の流れ。
    /// </summary>
    /// <summary>部屋の切替を待つ上限（切り替わらなければ Claude は今の部屋で起こす）。</summary>
    private static readonly TimeSpan WorkStartRoomTimeout = TimeSpan.FromSeconds(30);
    /// <summary>新しいタブのシェルがプロンプトを出すまで待つ上限。</summary>
    private static readonly TimeSpan WorkStartPromptTimeout = TimeSpan.FromSeconds(20);

    public async Task StartWorkOnTicketAsync(WorkTicket ticket) {
        var git = _vm.GitSession;
        if (!git.IsRepository) {
            ToastService.Error("Git のリポジトリを開いているときだけ、課題から作業を始められます。");
            return;
        }
        try {
            await git.RefreshWorktreesAsync();
            var carry = await git.LoadWorktreeCarryEntriesAsync();
            var seed = new WorktreeCreateSeed(
                WorkTicketStart.BranchName(ticket), WorkTicketStart.Mention(ticket), WorkTicketStart.ClaudePrompt(ticket));
            if (worktreeCreate(window.Window, git, WorkStartBaseBranch(git), null, carry, seed) is not { } result)
                return;
            if (!await git.CreateWorktreeAsync(result.Request, result.OpenAfter, result.CarryOver))
                return;   // 失敗の理由は Git ペインの状態欄に出ている
            if (result.StartClaudePrompt is { } prompt)
                await StartClaudeInWorktreeAsync(result.Request.Path, result.OpenAfter, prompt);
        } catch (Exception ex) when (ex is InvalidOperationException or IOException) {
            ToastService.Error($"課題から作業を始められませんでした: {ex.Message}");
        }
    }

    /// <summary>起点の初期値：既定ブランチ（main / master …）がローカルにあればそれ、無ければいまのブランチ。</summary>
    private static string? WorkStartBaseBranch(GitSessionViewModel git) {
        var locals = git.BranchInfos.Where(b => !b.IsRemote).Select(b => b.Name).ToList();
        return GitCompareArgs.DefaultBranchCandidates.FirstOrDefault(locals.Contains)
            ?? git.BranchInfos.FirstOrDefault(b => b.IsCurrent)?.Name;
    }

    /// <summary>
    /// 作ったワークツリーで Claude Code を起こす。部屋として開いたなら、その部屋に切り替わり終わるのを待ってから
    /// （切替の途中で開いたタブは前の部屋へ紛れ込む・§24.29 の WorkspaceTransitionGate）。新しいタブを作り、
    /// シェルが最初のプロンプトを出してから 1 行を送る——既存のタブへは打たない（§24.3.1：前面が埋まっているかもしれない）。
    /// </summary>
    private async Task StartClaudeInWorktreeAsync(string worktreePath, GitWorktreeOpenMode? openAfter, string prompt) {
        if (openAfter == GitWorktreeOpenMode.Workspace) {
            var deadline = DateTime.UtcNow + WorkStartRoomTimeout;
            while (DateTime.UtcNow < deadline
                   && !(_activeWorkspace?.RootPath is { } root && WorkspacePaths.IsWithin(root, worktreePath)
                        && WorkspacePaths.IsWithin(worktreePath, root)))
                await Task.Delay(150);
            await _workspaceTransition.WhenSettledAsync();
            await Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);
        }
        await StartClaudeInNewTabAsync(worktreePath, WorkTicketStart.PowerShellClaudeCommand(prompt));
    }

    /// <summary>TABS の右クリック：そのターミナルと同じフォルダーの新しいタブで Claude Code を起こす。
    /// フォルダーの決め方は「新しいタブ」と同じ。</summary>
    public async Task StartClaudeBesideTerminalTabAsync(Guid sourceTabId) {
        var source = _terminalTabs.FirstOrDefault(t => t.Id == sourceTabId);
        if (source is null)
            return;   // メニューを開いている間に閉じられた
        await StartClaudeNearAsync(source);
    }

    /// <summary>TABS の「＋」・空いている所・「ターミナル」の見出しから：前に出ているターミナルと同じフォルダーの新しいタブで
    /// Claude Code を起こす（ターミナルが無ければワークスペースのフォルダー）。</summary>
    public Task StartClaudeInNewTabAsync() => StartClaudeNearAsync(_tabs.ActiveTerminal);

    private async Task StartClaudeNearAsync(TerminalTab? source) {
        var directory = WorkspaceSessionCoordinator.ResolveWorkingDirectory(
            source?.View.WorkingDirectory,
            _activeWorkspace?.RootPath ?? _terminal.CurrentDirectory) ?? _terminal.CurrentDirectory;
        await StartClaudeInNewTabAsync(directory, "claude");
    }

    /// <summary>新しいタブを作り、シェルが最初のプロンプトを出してから 1 行を送る。送れたらそのタブ、間に合わなければ null（知らせてある）。</summary>
    public async Task<Guid?> StartClaudeInNewTabAsync(string directory, string commandLine) {
        var tab = terminals.OpenAt(directory, header: "Claude Code");

        if (!await TerminalPrompt.WaitForFirstAsync(tab, WorkStartPromptTimeout)) {
            ToastService.Error("ターミナルの準備が間に合わなかったので、Claude Code は起動しませんでした。");
            return null;
        }
        tab.View.SendTerminalInput(commandLine + "\r");
        FocusPane(PaneKind.Terminal);
        return tab.Id;
    }
}
