using System.Windows.Threading;
using sk0ya.Loomo.Services;

namespace sk0ya.Loomo.App.Services;

/// <summary>
/// ターミナルタブごとのいまの様子（§24.53）。場所・ブランチ・前面のコマンド・最後に終わったコマンドをタブ ID ごとに持ち、
/// TABS の行の 2 行目へ流す。動いているもの（§24.54）も同じ表を読む。
/// <para>材料はシェル統合の合図だけ：OSC 133 の A（プロンプト＝cwd が確定した）・C（走り始め）・D（終わり）と、
/// OSC 633;E（コマンド行）。ブランチは cwd から <c>.git/HEAD</c> を裏で読む（git は起こさない）。</para>
/// </summary>
internal sealed class TerminalStatusBoard(TabsViewModel tabs, IWorkspaceService workspace, IRoomTerminals terminals)
{
    private readonly Dictionary<Guid, TerminalTabStatus> _status = new();
    private DispatcherTimer? _timer;

    /// <summary>あるタブの様子が変わった（動いているものが引き直す合図）。</summary>
    public event Action? Changed;

    /// <summary>時計が進んだ（経過時間だけを引き直す合図）。</summary>
    public event Action<DateTime>? Ticked;

    /// <summary>タブの見出し（TABS に出ている名前。人が付けた名前があればそれを含む）。閉じたタブは null。</summary>
    public string? Title(Guid tabId)
        => tabs.TerminalTabs.FirstOrDefault(t => t.Id == tabId)?.Title
           ?? (terminals.AllTabs.FirstOrDefault(t => t.Id == tabId) is { } tab
               ? TabsViewModel.TerminalTitle(tab.CustomName, tab.View.HeaderTitle) : null);

    /// <summary>タブを作ったら、そのシェル統合の合図を聞き始める。</summary>
    public void Hook(TerminalTab tab)
    {
        var id = tab.Id;
        string? pendingCommand = null;
        tab.View.CommandHistoryRecorded += (_, command) => pendingCommand = RecentTerminalCommands.Normalize(command);
        tab.View.ShellCommandActivity += (_, e) =>
        {
            var current = StatusOf(id);
            switch (e.Phase)
            {
                case ShellCommandPhase.PromptStart:
                    pendingCommand = null;
                    // 走っている途中でプロンプトが来た＝D を取りこぼした。走っていない扱いへ戻す。
                    Update(id, current with { RunningCommand = null, RunningSinceUtc = null });
                    RefreshLocation(tab);
                    break;
                case ShellCommandPhase.CommandExecuted:
                    Update(id, current with
                    {
                        RunningCommand = RecentTerminalCommands.Normalize(e.CommandLine) ?? pendingCommand,
                        RunningSinceUtc = DateTime.UtcNow,
                    });
                    break;
                case ShellCommandPhase.CommandDone when current.IsRunning:
                    var command = RecentTerminalCommands.Normalize(e.CommandLine) ?? current.RunningCommand;
                    Update(id, current with
                    {
                        RunningCommand = null,
                        RunningSinceUtc = null,
                        LastRun = command is null ? current.LastRun
                            : new RecentTerminalCommandRun(command, e.ExitCode, DateTime.UtcNow),
                    });
                    pendingCommand = null;
                    break;
            }
        };
        RefreshLocation(tab);
    }

    public TerminalTabStatus StatusOf(Guid id)
        => _status.TryGetValue(id, out var status) ? status : TerminalTabStatus.Empty;

    /// <summary>どれかのターミナルの前面で、遠隔の参照を書く git（fetch・pull・push）が走っているか。
    /// 裏の取得（§24.92）が譲る合図。UI スレッドから呼ぶ。</summary>
    public bool IsRemoteGitRunning()
        => _status.Values.Any(status => status.IsRunning && TerminalTabSummary.IsRemoteGit(status.RunningCommand));

    private void Update(Guid id, TerminalTabStatus status)
    {
        if (_status.TryGetValue(id, out var old) && old == status)
            return;
        _status[id] = status;
        tabs.SetTerminalStatus(id, status, workspace.Folders, DateTime.UtcNow);
        EnsureTimer();
        Changed?.Invoke();
    }

    /// <summary>cwd を読み直し、ブランチは裏で <c>.git/HEAD</c> から。プロンプトのたびに呼ぶ
    /// （<c>git checkout</c> の直後もプロンプトで拾える）。</summary>
    private void RefreshLocation(TerminalTab tab)
    {
        var id = tab.Id;
        var cwd = tab.View.WorkingDirectory;
        if (string.IsNullOrWhiteSpace(cwd))
            return;
        Update(id, StatusOf(id) with { WorkingDirectory = cwd });
        _ = Task.Run(() => GitHeadReader.Read(cwd)).ContinueWith(t =>
        {
            if (t.IsFaulted || !_status.ContainsKey(id))
                return;
            var now = StatusOf(id);
            if (string.Equals(now.WorkingDirectory, cwd, StringComparison.OrdinalIgnoreCase))
                Update(id, now with { Head = t.Result });
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    /// <summary>タブを閉じた。</summary>
    public void Forget(Guid id)
    {
        if (_status.Remove(id))
            Changed?.Invoke();
    }

    /// <summary>ワークスペースを切り替えると TABS の行は作り直されるので、覚えている様子を新しい行へ入れ直す。</summary>
    public void WireRows()
    {
        tabs.AgentsChanged += EnsureTimer;
        tabs.TerminalTabs.CollectionChanged += (_, e) =>
        {
            if (e.NewItems is null)
                return;
            var now = DateTime.UtcNow;
            foreach (TabEntryViewModel row in e.NewItems)
            {
                if (_status.TryGetValue(row.Id, out var status))
                    tabs.SetTerminalStatus(row.Id, status, workspace.Folders, now);
            }
        };
    }

    /// <summary>「3分前」「1分23秒」を進める時計。走っているタブか作業中の Claude Code があれば 1 秒ごと、無ければ 30 秒ごと。
    /// 何も分かっていないうちは回さない。</summary>
    private void EnsureTimer()
    {
        var interval = _status.Values.Any(s => s.IsRunning) || tabs.HasWorkingAgent ? TimeSpan.FromSeconds(1) : TimeSpan.FromSeconds(30);
        if (_timer is null)
        {
            _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = interval };
            _timer.Tick += (_, _) => Tick();
            _timer.Start();
            return;
        }
        if (_timer.Interval != interval)
            _timer.Interval = interval;
    }

    private void Tick()
    {
        var now = DateTime.UtcNow;
        foreach (var (id, status) in _status)
            tabs.SetTerminalStatus(id, status, workspace.Folders, now);
        tabs.TickAgents(now);
        Ticked?.Invoke(now);
        EnsureTimer();
    }
}
