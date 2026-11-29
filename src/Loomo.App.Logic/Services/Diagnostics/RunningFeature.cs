using System.IO;
using System.Windows.Threading;
using sk0ya.Loomo.Services.Lsp;
using sk0ya.Loomo.Services.Terminal;

namespace sk0ya.Loomo.App.Services;

/// <summary>
/// 動いているもの面（§24.54）。部屋の中でいま走っているもの——ターミナルの前面のコマンド、Claude Code、デバッグ・実行のセッション、
/// IDE のビルド・テスト、言語サーバー——を 1 か所に集め、行を押せばその出所へ行き、■ で止める。材料は袖のバッジ（§24.1）と
/// TABS の要約（§24.53・<see cref="TerminalStatusBoard"/>）と同じもので、新しく見張るものは無い。引き直しはまとめて 1 回にする
/// （合図は短い間に何度も来る）。
/// </summary>
/// <param name="persistentTerminals">ターミナルを常駐ホストで動かしているか（覗き窓の画面は常駐ホストの画面モデルから取る）。</param>
internal sealed class RunningFeature(
    ShellViewModel vm, TerminalStatusBoard terminalStatus, PaneActivityTracker paneActivity,
    PtyHostClient ptyHost, Func<bool> persistentTerminals, LspWorkspaceService lsp,
    IRoomTerminals terminals, IRoomPanes panes, Dispatcher dispatcher)
{
    private readonly Dictionary<string, (Action Activate, Action? Stop)> _actions = new(StringComparer.Ordinal);
    private bool _refreshQueued;

    public void Start()
    {
        vm.Running.ActivateRequested += (_, item) =>
        {
            if (_actions.TryGetValue(item.Key, out var actions)) actions.Activate();
        };
        vm.Running.StopRequested += (_, item) =>
        {
            if (_actions.TryGetValue(item.Key, out var actions)) actions.Stop?.Invoke();
        };
        vm.Running.PeekRequested += (_, item) =>
        {
            if (TerminalTabIdOf(item.Key) is { } tabId)
                vm.Running.Peek = CreateTerminalPeek(tabId);
        };
        vm.Tabs.TerminalPeekRequested += (_, entry) => vm.Tabs.Peek = CreateTerminalPeek(entry.Id);
        // 「あとで」（§24.71）で人の番の数が変わったら、ActivityBar の印も付け直す。
        vm.Running.AttentionChanged += (_, _) => UpdateActivityMark();
        terminalStatus.Changed += RequestRefresh;
        terminalStatus.Ticked += now => vm.Running.Tick(now);
        // 言語サーバーの状態は裏のスレッドから届く。
        lsp.ServerStateChanged += () => dispatcher.BeginInvoke(RequestRefresh);
        foreach (var manager in new DebugManagerViewModelBase[] { vm.Debug, vm.TsIde })
        {
            manager.Sessions.CollectionChanged += (_, _) => RequestRefresh();
            manager.SessionStateChanged += RequestRefresh;
            manager.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName is nameof(DebugManagerViewModelBase.IsTaskRunning)
                    or nameof(DebugManagerViewModelBase.StatusMessage))
                    RequestRefresh();
            };
        }
        RequestRefresh();
    }

    /// <summary>
    /// 行のタブを切り替えずに覗く（§24.108）。画面はホストの画面モデルから取り（表示中のタブでも、まだ表示していないタブでも同じ）、
    /// 送るのはそのタブのビューへ。タブを前に出さず、ペインも動かさない。
    /// </summary>
    private TerminalPeekViewModel? CreateTerminalPeek(Guid tabId)
    {
        if (terminals.Tabs.FirstOrDefault(t => t.Id == tabId) is not { } tab)
            return null;
        var view = tab.View;
        return new TerminalPeekViewModel(
            tabId,
            terminalStatus.Title(tabId) ?? "Terminal",
            fetch: () => persistentTerminals()
                ? ptyHost.TailAsync(tabId, TerminalPeekViewModel.Lines)
                : Task.FromResult<string?>(null),
            send: text => terminals.Tabs.Any(t => t.Id == tabId) && view.SendTerminalInput(text));
    }

    /// <summary>動いているもの面の行の鍵（terminal:／claude:／program:）からタブの ID を引く。</summary>
    internal static Guid? TerminalTabIdOf(string key)
    {
        var parts = key.Split(':');
        return parts.Length >= 2 && parts[0] is "terminal" or "claude" or "program" && Guid.TryParse(parts[1], out var id) ? id : null;
    }

    /// <summary>引き直しを予約する（すでに予約があれば何もしない）。</summary>
    public void RequestRefresh()
    {
        if (_refreshQueued)
            return;
        _refreshQueued = true;
        dispatcher.BeginInvoke(DispatcherPriority.Background, Refresh);
    }

    private void Refresh()
    {
        _refreshQueued = false;
        _actions.Clear();

        var agents = paneActivity.AgentTabs().ToDictionary(a => a.TabId, a => a.State);
        var terminalSources = new List<RunningTerminalSource>();
        foreach (var tab in terminals.Tabs)
        {
            var id = tab.Id;
            var agent = agents.TryGetValue(id, out var state) ? state : (ClaudeAgentState?)null;
            var status = terminalStatus.StatusOf(id);
            var programs = paneActivity.ProgramsOf(id);
            if (agent is null && !status.IsRunning && programs.Count == 0)
                continue;
            terminalSources.Add(new RunningTerminalSource(id, terminalStatus.Title(id) ?? "Terminal", status, agent, programs));
            var view = tab.View;
            Action go = () => GoToTerminalTab(id);
            Action stop = () => view.SendTerminalInput("\u0003");
            _actions[$"terminal:{id}"] = (go, stop);
            _actions[$"claude:{id}"] = (go, stop);
            foreach (var program in programs)
                _actions[$"program:{id}:{program.Id}"] = (go, stop);
        }

        var sessions = new List<RunningDebugSource>();
        var ideTasks = new List<RunningIdeTaskSource>();
        foreach (var (kind, manager, pane) in new (PaneKind, DebugManagerViewModelBase, string)[]
                 { (PaneKind.Debug, vm.Debug, "IDE"), (PaneKind.TsIde, vm.TsIde, "TS IDE") })
        {
            foreach (var session in manager.Sessions)
            {
                sessions.Add(new RunningDebugSource(pane, session.SessionId, session.DisplayName,
                    session.IsBusy, session.IsStopped, session.StatusMessage));
                var target = session;
                _actions[$"debug:{session.SessionId}"] = (
                    () => { manager.ActiveSession = target; ShowPane(kind); },
                    () => _ = StopDebugSessionAsync(target));
            }
            if (manager.IsTaskRunning)
            {
                ideTasks.Add(new RunningIdeTaskSource(pane, manager.StatusMessage));
                _actions[$"idetask:{pane}"] = (() => ShowPane(kind), null);
            }
        }

        var servers = lsp.ServerStatuses;
        foreach (var server in servers)
            _actions[$"lsp:{server.Executable}|{server.Root}"] = (OpenLspSettings, null);

        var entries = RunningEntries.Build(terminalSources, sessions, ideTasks, servers);
        vm.Running.Apply(entries, DateTime.UtcNow);
        UpdateActivityMark();
    }

    /// <summary>そのペインを見えるようにして焦点を移す（デバッグのモニターの知らせからも）。</summary>
    public void ShowPane(PaneKind kind)
    {
        panes.EnsureVisible(kind);
        panes.Focus(kind);
    }

    private void GoToTerminalTab(Guid tabId)
    {
        if (terminals.Tabs.All(t => t.Id != tabId))
            return;   // 押すまでの間に閉じられた
        panes.EnsureVisible(PaneKind.Terminal);
        terminals.Activate(tabId);
        panes.Focus(PaneKind.Terminal);
    }

    private void OpenLspSettings()
    {
        vm.SettingsCategory = SettingsCategory.Lsp;
        vm.IsSettingsOverlayOpen = true;
    }

    /// <summary>IDE ペインの「停止」と同じ止め方（セッションを取り消してからアダプタへ止めを送る）。</summary>
    private static async Task StopDebugSessionAsync(DebugSessionViewModel session)
    {
        ((IDebugSession)session).CancelSession();
        try { await session.DebugService.StopAsync(); }
        catch (Exception ex) when (ex is InvalidOperationException or ObjectDisposedException or IOException) { }
    }

    /// <summary>ActivityBar のアイコンに、人の番の数を添える（面を開いていなくても気づけるように）。</summary>
    private void UpdateActivityMark()
    {
        if (vm.ActivityBar.ItemFor(SidebarPanel.Running) is { } item)
            item.Badge = vm.Running.AttentionCount > 0 ? vm.Running.AttentionCount.ToString() : null;
    }
}
