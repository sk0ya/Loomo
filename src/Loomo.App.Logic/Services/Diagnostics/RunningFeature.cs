using System.IO;
using System.Windows.Threading;
using sk0ya.Loomo.Services.Terminal;

namespace sk0ya.Loomo.App.Services;

/// <summary>
/// 動いているもの（§24.54）の部屋の側。いま走っているもの——ターミナルの前面のコマンド、Claude Code——を集め、箱の一覧からの頼み（その出所へ行く・止める・画面を見る・1 行送る）を受ける。材料は袖のバッジ（§24.1）と
/// TABS の要約（§24.53・<see cref="TerminalStatusBoard"/>）と同じもので、新しく見張るものは無い。引き直しはまとめて 1 回にする
/// （合図は短い間に何度も来る）。
/// </summary>
/// <param name="persistentTerminals">ターミナルを常駐ホストで動かしているか（覗き窓の画面は常駐ホストの画面モデルから取る）。</param>
internal sealed class RunningFeature(
    ShellViewModel vm, TerminalStatusBoard terminalStatus, PaneActivityTracker paneActivity,
    PtyHostClient ptyHost, Func<bool> persistentTerminals,
    IRoomTerminals terminals, IRoomPanes panes, Dispatcher dispatcher)
{
    private bool _refreshQueued;

    public void Start()
    {
        vm.Tabs.TerminalPeekRequested += (_, entry) => vm.Tabs.Peek = CreateTerminalPeek(entry.Id);
        terminalStatus.Changed += RequestRefresh;
        RequestRefresh();
    }

    /// <summary>
    /// 行のタブを切り替えずに覗く（§24.108）。画面はホストの画面モデルから取り（表示中のタブでも、まだ表示していないタブでも同じ）、
    /// 送るのはそのタブのビューへ。タブを前に出さず、ペインも動かさない。
    /// </summary>
    private TerminalPeekViewModel? CreateTerminalPeek(Guid tabId)
    {
        if (terminals.AllTabs.All(t => t.Id != tabId))
            return null;
        return new TerminalPeekViewModel(
            tabId,
            terminalStatus.Title(tabId) ?? "Terminal",
            fetch: () => PeekAsync(tabId),
            send: text => Task.FromResult(Send(tabId, text)));
    }

    /// <summary>そのタブの画面の末尾。取れなければ null。</summary>
    public Task<string?> PeekAsync(Guid tabId)
        => persistentTerminals() ? ptyHost.TailAsync(tabId, TerminalPeekViewModel.Lines) : Task.FromResult<string?>(null);

    /// <summary>そのタブへ文字列か Enter を送る。制御文字（Ctrl+C など）は送らない。</summary>
    public bool Send(Guid tabId, string text)
        => IsSendable(text) && terminals.AllTabs.FirstOrDefault(t => t.Id == tabId) is { } tab && tab.View.SendTerminalInput(text);

    internal static bool IsSendable(string text) => text == "\r" || text.Length > 0 && !text.Any(c => char.IsControl(c) && c != '\t');

    /// <summary>箱の一覧の行への操作。</summary>
    public void Do(RunningOrder order)
    {
        if (order.Action == RunningOrder.Snooze)
            vm.Running.Snooze(order.Key);
        else if (order.Action == RunningOrder.Unsnooze)
            vm.Running.Unsnooze(order.Key);
        else if (TerminalTabIdOf(order.Key) is not { } tabId)
            return;
        else if (order.Action == RunningOrder.Go)
            terminals.GoTo(tabId);
        else if (order.Action == RunningOrder.Stop && vm.Running.Entries.Any(e => e.Key == order.Key && e.CanStop))
            terminals.AllTabs.FirstOrDefault(t => t.Id == tabId)?.View.SendTerminalInput("\u0003");
    }

    /// <summary>動いているものの行の鍵（terminal:／claude:／program:）からタブの ID を引く。</summary>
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

        var agents = paneActivity.AgentTabs().ToDictionary(a => a.TabId);
        var terminalSources = new List<RunningTerminalSource>();
        foreach (var tab in terminals.AllTabs)
        {
            var id = tab.Id;
            var agent = agents.GetValueOrDefault(id);
            var status = terminalStatus.StatusOf(id);
            var programs = paneActivity.ProgramsOf(id);
            if (agent is null && !status.IsRunning && programs.Count == 0)
                continue;
            terminalSources.Add(new RunningTerminalSource(id, terminalStatus.Title(id) ?? "Terminal", status, agent?.State, programs,
                paneActivity.AgentReplyOf(id), agent?.Unseen == true));
        }
        vm.Running.Apply(RunningEntries.Build(terminalSources), DateTime.UtcNow);
    }

    /// <summary>そのペインを見えるようにして焦点を移す。</summary>
    public void ShowPane(PaneKind kind)
    {
        panes.EnsureVisible(kind);
        panes.Focus(kind);
    }
}
