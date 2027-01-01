using System.IO;
using Terminal.Sessions;
using Terminal.Tabs;
using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.Services.ClaudeCode;

namespace sk0ya.Loomo.App.Services;

/// <summary>
/// ターミナルのセッション（§34）。タブの環境の設定、常駐シェルへのつなぎ、復元と引き取り、閉じたタブの開き直し、最初のプロンプトでのコマンド、殺す。
/// </summary>
internal sealed partial class TerminalSessions
{
    private readonly RoomTabs _tabs;
    private readonly ShellViewModel _vm;
    private readonly LoomoSettings _settings;
    private readonly TerminalService _terminal;
    private readonly PaneActivityTracker _paneActivity;
    private readonly ClaudeHooksFeature ClaudeHooks;
    private readonly IRoomPanes panes;
    private readonly IRoomWorkspace room;
    private readonly IRoomStatus status;
    private readonly IRoomTerminals terminals;
    private readonly IRoomWindow window;

    private readonly sk0ya.Loomo.Services.Terminal.PtyHostClient _ptyHost;
    private readonly PaneActivityMonitor PaneActivity;
    private readonly Func<Guid, IReadOnlyDictionary<string, string>> TerminalEnvironmentFor;
    private readonly Func<PaneSplitView?> terminalViews;
    private readonly Func<string, Guid, TerminalTab> createTerminalTab;

    /// <param name="environmentFor">そのタブのシェルへ渡す環境変数（Claude Code の IDE 連携・フックのパイプ・EDITOR）。</param>
    /// <param name="terminalViews">ターミナルのペインの分割（タブの並びを記録・復元する）。</param>
    /// <param name="createTerminalTab">ターミナルのタブを作る（部屋のタブの作り方・開始フォルダーと ID）。</param>
    public TerminalSessions(sk0ya.Loomo.Services.Terminal.PtyHostClient ptyHost, PaneActivityMonitor paneActivity,
        Func<Guid, IReadOnlyDictionary<string, string>> environmentFor, Func<PaneSplitView?> terminalViews,
        Func<string, Guid, TerminalTab> createTerminalTab, RoomTabs tabs, ShellViewModel vm, LoomoSettings settings, TerminalService terminal, PaneActivityTracker paneactivity, ClaudeHooksFeature claudeHooks, IRoomPanes panes, IRoomWorkspace room, IRoomStatus status, IRoomTerminals terminals, IRoomWindow window)
    {
        _ptyHost = ptyHost;
        PaneActivity = paneActivity;
        TerminalEnvironmentFor = environmentFor;
        this.terminalViews = terminalViews;
        this.createTerminalTab = createTerminalTab;
        _tabs = tabs;
        _vm = vm;
        _settings = settings;
        _terminal = terminal;
        _paneActivity = paneactivity;
        ClaudeHooks = claudeHooks;
        this.panes = panes;
        this.room = room;
        this.status = status;
        this.terminals = terminals;
        this.window = window;
    }

    private System.Windows.Threading.Dispatcher Dispatcher => window.Window.Dispatcher;
    private List<TerminalTab> _terminalTabs => _tabs.Terminals;
    private TerminalWorkspaceTabs CurrentTerminalWorkspace => _tabs.CurrentTerminalWorkspace;
    private PaneSplitView? _terminalViews => terminalViews();
    private TerminalTab CreateTerminalTab(string cwd, Guid id) => createTerminalTab(cwd, id);

    private static TerminalSessionRequest WithEnvironment(TerminalSessionRequest request, IReadOnlyDictionary<string, string> extra)
    {
        var merged = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in request.EnvironmentVariables)
            merged[key] = value;
        foreach (var (key, value) in extra)
            merged[key] = value;
        return request with { EnvironmentVariables = merged };
    }
    private TerminalTab? _activeTerminalTab => _tabs.ActiveTerminal;
    private Dictionary<Guid, TerminalWorkspaceTabs> _terminalWorkspaces => _tabs.TerminalWorkspaces;
    private WorkspaceSnapshot? _activeWorkspace => room.Active;
    private void SaveActiveWorkspaceSnapshot(bool immediate = false) => room.Save(immediate);
    private void FocusPane(PaneKind kind) => panes.Focus(kind);
    private void ShowRefactorStatus(string message) => status.Show(message);
    private void ActivateTerminalTab(Guid id, bool focusView = true) => terminals.Activate(id, focusView);

    /// <summary>ターミナルの常駐セッション（§34）。シェルは常駐ホストが持ち、タブ ID がその鍵。
    /// ここは「どのタブを常駐させるか」「スナップショットへ何を書くか・どう立て直すか」「いつ殺すか」の配線。</summary>
    public bool PersistentTerminalsEnabled => _settings.PersistentTerminalSessions && _ptyHost.IsAvailable;

    /// <summary>タブのシェルの起こし方を決める。常駐させるなら常駐ホストで起こし（あれば繋ぎ直す）、どちらでも
    /// Loomo の環境変数（タブ ID・Claude Code の IDE 連携とフックの宛先、§38）を足す。ワークスペースを開く前の
    /// 仮のタブは持ち主がおらず、次回どこにも戻らないので常駐させない。</summary>
    public void ConfigureTerminalSession(TerminalTabView view, Guid tabId, Guid? workspaceId) {
        var owner = workspaceId is { } id && PersistentTerminalsEnabled ? id : (Guid?)null;
        var environment = TerminalEnvironmentFor(tabId);
        var scroll = TraceScroll(view, tabId);
        view.SessionFactory = original => {
            var request = WithEnvironment(original, environment);
            if (owner is null)
                return RememberShell(tabId, new ConPtySession(request.Columns, request.Rows, request.LaunchCommandLine,
                    request.WorkingDirectory, request.EnvironmentVariables));
            try {
                var session = _ptyHost.OpenSession(tabId, owner.Value, request);
                session.ScrollTrace = scroll;
                _localTerminalTabs.TryRemove(tabId, out _);
                _remoteTerminalSessions[tabId] = session;   // 閉じるときに預ける相手（§24.41）
                return RememberShell(tabId, session);
            } catch (Exception ex) {
                // 同じシェルは先勝ち（§34.5）：別の Loomo が繋いでいるなら奪わない。ホストが起きない・答えない
                // ときも端末が使えなくなるよりはよい。どちらもこのタブには常駐しない新しいシェルを立て、
                // 閉じても同じ ID の向こうのシェルを殺さないよう覚えておく。
                if (ex is not sk0ya.Loomo.Services.Terminal.PtySessionInUseException)
                    System.Diagnostics.Trace.WriteLine($"端末の常駐ホストを使えないため自前のシェルで開きます: {ex.Message}");
                _localTerminalTabs[tabId] = 0;
                return RememberShell(tabId, new ConPtySession(request.Columns, request.Rows, request.LaunchCommandLine,
                    request.WorkingDirectory, request.EnvironmentVariables));
            }
        };
    }

    /// <summary>タブを前に出した直後のスクロールが遅れたとき、どこで遅れたかを残す（§34.14）。</summary>
    private static sk0ya.Loomo.Services.Terminal.TerminalScrollTrace? TraceScroll(TerminalTabView view, Guid tabId) {
        if (sk0ya.Loomo.Services.Terminal.TerminalTraceLog.Current is not { } log)
            return null;
        // 端末の描画は Normal・Render で走る。Loaded はその後なので、届いた出力が描かれてから呼ばれる。
        var trace = new sk0ya.Loomo.Services.Terminal.TerminalScrollTrace(tabId, log,
            done => view.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, done));
        view.IsVisibleChanged += (_, e) => {
            if (e.NewValue is true) trace.Shown();
        };
        // Timestamp は OS がメッセージに付けた時刻（Environment.TickCount と同じ刻み）。
        view.PreviewMouseWheel += (_, e) => trace.WheelArrived(unchecked(Environment.TickCount - e.Timestamp));
        return trace;
    }

    /// <summary>タブ ID → いまのシェルの接続。シェルの PID を引くためだけに持つ（§39.4.2）。端末ビューの
    /// バックグラウンドスレッドから書かれる。タブを閉じたら外す。</summary>
    private readonly System.Collections.Concurrent.ConcurrentDictionary<Guid, ITerminalSession> _terminalShells = new();

    /// <summary>シェルを持っているタブ。</summary>
    public IEnumerable<Guid> ShellTabIds => _terminalShells.Keys;
    /// <summary>そのタブが常駐ホストのシェルにつながっているか（まだ表示していないタブは、ホストに探してもらう・§24.67）。</summary>
    public bool IsAttached(Guid tabId) => _remoteTerminalSessions.ContainsKey(tabId);
    /// <summary>タブを閉じた：シェルの記憶を捨てる。</summary>
    public void ForgetShell(Guid tabId) => _terminalShells.TryRemove(tabId, out _);

    private ITerminalSession RememberShell(Guid tabId, ITerminalSession session) {
        _terminalShells[tabId] = session;
        if (session is sk0ya.Loomo.Services.Terminal.RemotePtySession)
            DiscoverRestoredClaude(tabId);
        return session;
    }

    /// <summary>
    /// 常駐のシェルに繋いだタブで claude が動いていれば、そのセッションと状態を拾う（§45.3 P0e）。SessionStart のフックは
    /// Loomo が居なかった間に済んでいて二度と来ず、待機中の claude はタイトルを書き直さないので、復元の直後は見えなかった。
    /// シェルの子孫の対話の claude（<c>~/.claude/sessions/&lt;pid&gt;.json</c>）が 1 つだけのときに結ぶ。新しく立てたシェルでは
    /// 何も見つからないだけ。繋いだ直後はシェルの PID がまだ来ていないことがあるので少し待ち、裏で調べる。
    /// </summary>
    /// <summary>繋ぎ直したタブで動いている Claude Code を見つけた（タブ・会話の記録・ターンの途中か。UI スレッド）。
    /// Loomo のメモリにだけあったもの（Claude の変更の札）を、記録から出し直すのに使う。</summary>
    public event Action<Guid, string, bool>? RestoredClaudeFound;

    private void DiscoverRestoredClaude(Guid tabId) => _ = Task.Run(async () => {
        try {
            await Task.Delay(TimeSpan.FromSeconds(2));
            if (TerminalShellProcessId(tabId) is not { } shell)
                return;
            var processes = ClaudeLiveSessions.SnapshotParents();
            var found = ClaudeLiveSessions.Read().Where(s => ClaudeLiveSessions.IsDescendantOf(s.Pid, shell, processes)).ToList();
            if (found is not [var session])
                return;
            ClaudeCodeStatus? status = session.Status switch {
                "idle" => ClaudeCodeStatus.Idle,
                "busy" => ClaudeCodeStatus.Working,
                _ => null,
            };
            var transcript = ClaudeLiveSessions.TranscriptPath(session);
            await Dispatcher.InvokeAsync(() => {
                if (_tabs.CurrentTerminalWorkspace.AllTabs.All(tab => tab.Id != tabId))
                    return;
                PaneActivity.ApplyClaudeTransition(tabId, _paneActivity.TerminalAgentDiscovered(tabId, session.SessionId, transcript, status, session.StatusSince));
                if (_activeTerminalTab?.Id == tabId)
                    ClaudeHooks.RefreshContext();
                if (transcript is { Length: > 0 })
                    RestoredClaudeFound?.Invoke(tabId, transcript, status == ClaudeCodeStatus.Working);
            });
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception
                                     or InvalidOperationException or TaskCanceledException) {
            System.Diagnostics.Trace.WriteLine($"復元したタブの Claude Code を確かめられませんでした: {ex.Message}");
        }
    });

    /// <summary>
    /// タブのシェルの PID（分からなければ null）。自前の ConPTY なら起動したプロセス、常駐ならホストが開いたときに返したもの。
    /// タブの中で動いている Claude Code がこのタブのものかを、親をたどって確かめるのに使う——同じ場所で claude が
    /// 二つ動いていても、打った時刻に頼らずに決まる。
    /// </summary>
    public int? TerminalShellProcessId(Guid tabId)
        => _terminalShells.TryGetValue(tabId, out var session)
            ? session switch {
                ConPtySession local when local.ProcessId > 0 => local.ProcessId,
                sk0ya.Loomo.Services.Terminal.RemotePtySession { ShellProcessId: > 0 } remote => remote.ShellProcessId,
                _ => null,
            }
            : null;

    /// <summary>先勝ちに負けて自前のシェルで立てたタブ。端末ビューのバックグラウンドスレッドから書かれる。</summary>
    private readonly System.Collections.Concurrent.ConcurrentDictionary<Guid, byte> _localTerminalTabs = new();

    /// <summary>常駐ホストのシェルへの接続（タブ ID → 接続）。端末ビューのバックグラウンドスレッドから書かれる。</summary>
    private readonly System.Collections.Concurrent.ConcurrentDictionary<Guid, sk0ya.Loomo.Services.Terminal.RemotePtySession>
        _remoteTerminalSessions = new();

    /// <summary>手で閉じたターミナル（§24.41）。シェルはホストが期限まで預かっている。</summary>
    private readonly ClosedTerminalTabs _closedTerminalTabs = new();

    /// <summary>
    /// 手で閉じるタブのシェルを、殺さずにホストへ預ける（§24.41）。預けたら true（呼び手は殺さない）。
    /// 常駐でないタブ・まだ一度も繋いでいないタブ（復元しただけで表示していない）は預けない——繋がっていない
    /// シェルは中身を見ていないので、戻す価値より「閉じたのに残る」害の方が大きい。
    /// </summary>
    public async Task<bool> TryParkTerminalAsync(TerminalTab tab) {
        if (!PersistentTerminalsEnabled || CurrentTerminalWorkspace.WorkspaceId is not { } workspaceId
            || !_remoteTerminalSessions.TryRemove(tab.Id, out var session))
            return false;
        var entry = new ClosedTerminalTab(tab.Id, workspaceId, tab.CustomName, tab.View.WorkingDirectory, DateTime.UtcNow, tab.ColorKey, tab.Note);
        // Park はホストが読み終えるまで待つ（ふつうは数 ms）。UI スレッドでは待たない。
        await Task.Run(() => session.Park(ClosedTerminalTabs.KeepFor));
        _closedTerminalTabs.Push(entry);
        return true;
    }

    /// <summary>このワークスペースで最後に閉じたターミナルを、同じタブ ID で開き直す（§24.41）。ホストが預かっていた
    /// シェルへ繋ぎ直すので、画面・スクロールバック・動いていたプロセスごと戻る。</summary>
    public void ReopenClosedTerminalTab() {
        if (CurrentTerminalWorkspace.WorkspaceId is not { } workspaceId
            || _closedTerminalTabs.TakeLatest(workspaceId, DateTime.UtcNow) is not { } closed) {
            ShowRefactorStatus("開き直せるターミナルはありません（閉じてから 3 分たったものは戻せません）。");
            return;
        }
        var cwd = Directory.Exists(closed.WorkingDirectory) ? closed.WorkingDirectory!
            : _activeWorkspace?.RootPath ?? _terminal.CurrentDirectory;
        AddRestoredTerminalTab(cwd, closed.Id, closed.CustomName, closed.ColorKey, closed.Note);
        panes.Show(PaneKind.Terminal);   // 出ていれば何もしない
        ActivateTerminalTab(closed.Id);
        FocusPane(PaneKind.Terminal);
    }

    public int ClosedTerminalCount()
        => CurrentTerminalWorkspace.WorkspaceId is { } id ? _closedTerminalTabs.Count(id, DateTime.UtcNow) : 0;

    /// <summary>今のワークスペースのターミナルタブをスナップショットへ書く。切替の途中などで、いま見えている
    /// タブ集合がこのスナップショットの持ち物でないときは触らない（前に書いた内容を残す）。</summary>
    public void CaptureTerminalTabs(WorkspaceSnapshot snapshot) {
        if (CurrentTerminalWorkspace.WorkspaceId != snapshot.Id)
            return;
        snapshot.TerminalTabs = _terminalTabs.Select(CaptureTab).ToList();
        snapshot.ActiveTerminalTabId = _activeTerminalTab?.Id;
        snapshot.TerminalViewLayout = _terminalViews?.Capture();
    }

    public TerminalTabSnapshot CaptureTab(TerminalTab tab) => new() {
        Id = tab.Id, CustomName = tab.CustomName, WorkingDirectory = tab.View.WorkingDirectory, ColorKey = tab.ColorKey,
        Note = tab.Note, ResumeClaudeSessionId = _paneActivity.RunningAgentSessionOf(tab.Id),
    };

    /// <summary>復元のときに常駐ホストが持っていたシェル（聞けていなければ null）。別ウィンドウのタブは窓を戻すときに立てるので覚えておく。</summary>
    private IReadOnlyCollection<Guid>? _hostSessionsAtRestore;

    /// <summary>
    /// 別ウィンドウに居たタブを立て直す（§21.4.1）。ワークスペースを切り替えて戻っただけなら同じ実体、Loomo を起こし直したなら
    /// 同じ ID のタブ（常駐ホストのシェルへ繋ぎ直る）。シェルが残っていなくても、窓は残すので新しいシェルで立てる。
    /// </summary>
    public TerminalTab RestoreDetachedTab(TerminalTabSnapshot? saved, string? directory) {
        var workspace = CurrentTerminalWorkspace;
        if (saved is not null && workspace.Detached.FirstOrDefault(t => t.Id == saved.Id) is { } alive)
            return alive;
        var cwd = Directory.Exists(directory) ? directory! : _activeWorkspace?.RootPath ?? _terminal.CurrentDirectory;
        // ID を持たない古い保存と、同じ ID がもうペインに居るときは、新しいタブとして立てる。
        var reuse = saved is not null && saved.Id != Guid.Empty && workspace.Tabs.All(t => t.Id != saved.Id);
        var tab = CreateTerminalTab(cwd, reuse ? saved!.Id : Guid.NewGuid());
        tab.CustomName = saved?.CustomName;
        tab.ColorKey = TerminalTabColors.Normalize(saved?.ColorKey);
        tab.Note = TabsViewModel.NormalizeNote(saved?.Note);
        workspace.Detached.Add(tab);
        if (reuse && PersistentTerminalsEnabled && WorkspaceSessionCoordinator.ClaudeResumeCommand(saved!, _hostSessionsAtRestore) is { } resume)
            RunAtFirstPrompt(tab, resume);
        return tab;
    }

    /// <summary>
    /// 復元の前に、常駐ホストに残っているシェルの ID を聞いておく。聞く必要が無い（このワークスペースのタブを
    /// もう立ててある・常駐が切ってある・前回のタブが無い）か、ホストが答えなければ null。
    /// </summary>
    public async Task<IReadOnlyCollection<Guid>?> QueryRestorableTerminalSessionsAsync(WorkspaceSnapshot workspace)
        => _hostSessionsAtRestore = await QueryHostSessionsAsync(workspace);

    private async Task<IReadOnlyCollection<Guid>?> QueryHostSessionsAsync(WorkspaceSnapshot workspace) {
        if (!PersistentTerminalsEnabled || workspace.TerminalTabs.Count == 0 ||
            _terminalWorkspaces.TryGetValue(workspace.Id, out var existing) && existing.IsInitialized)
            return null;
        try {
            var sessions = await _ptyHost.TryListAsync();
            return sessions?.Select(s => s.SessionId).ToHashSet();
        } catch (Exception) {
            return null;
        }
    }

    /// <summary>前回のタブを同じ ID で立て直す。立てたら true。シェルへの接続はタブが表示されたとき
    /// （端末ビューの Loaded）に起きるので、ここで待つものは無い。常駐ホストにシェルが残っていないタブは
    /// 戻せないので立て直さず、スナップショットからも消える（次の保存で）。</summary>
    public bool RestorePersistentTerminalTabs(
        WorkspaceSnapshot workspace, TerminalWorkspaceTabs terminalWorkspace, string fallbackDirectory,
        IReadOnlyCollection<Guid>? hostSessions) {
        if (!PersistentTerminalsEnabled) {
            // 常駐を切ったなら、前に常駐させたシェルはもうどのタブにも戻らない。残すと見えないまま生き続ける。
            if (_ptyHost.IsAvailable && terminalWorkspace.WorkspaceId is { } owner)
                _ = _ptyHost.KillWorkspaceAsync(owner);
            return false;
        }
        // 別ウィンドウに居たタブは、窓を戻すとき（このあと）に立てる。持ち主のいないシェルとして拾わない。
        var detached = workspace.DetachedWindows.SelectMany(w => w.Items).Select(i => i.Terminal?.Id).OfType<Guid>().ToHashSet();
        _ = AdoptOrphanTerminalSessionsAsync(terminalWorkspace, detached);
        var savedScreens = sk0ya.Loomo.Core.Pty.TerminalScreenRestore.SavedIds(sk0ya.Loomo.Core.Pty.TerminalScreenRestore.DefaultDirectory);
        var restorable = WorkspaceSessionCoordinator.ResolveRestorableTerminalTabs(workspace.TerminalTabs, hostSessions, savedScreens);
        if (restorable.Count == 0)
            return false;
        foreach (var saved in restorable) {
            var cwd = Directory.Exists(saved.WorkingDirectory) ? saved.WorkingDirectory! : fallbackDirectory;
            var tab = AddRestoredTerminalTab(cwd, saved.Id, saved.CustomName, saved.ColorKey, saved.Note);
            if (WorkspaceSessionCoordinator.ClaudeResumeCommand(saved, hostSessions) is { } resume)
                RunAtFirstPrompt(tab, resume);
        }
        terminalWorkspace.NextTabNumber = _terminalTabs.Count + 1;
        var active = workspace.ActiveTerminalTabId is { } id && _terminalTabs.Any(t => t.Id == id)
            ? id : _terminalTabs[0].Id;
        ActivateTerminalTab(active, focusView: false);
        _terminalViews?.Restore(workspace.TerminalViewLayout, _terminalTabs.Select(t => t.Id));
        return true;
    }

    /// <summary>
    /// ホストには生きているのに、スナップショットにタブが無いシェルを拾う。保存の前に Loomo が落ちると
    /// こうなる——タブを閉じたなら殺してあるので、残っているのは失ってはいけないものだけ（§34.6）。
    /// </summary>
    private async Task AdoptOrphanTerminalSessionsAsync(TerminalWorkspaceTabs terminalWorkspace, IReadOnlySet<Guid> detached) {
        if (terminalWorkspace.WorkspaceId is not { } workspaceId)
            return;
        IReadOnlyList<sk0ya.Loomo.Core.Pty.PtyProtocol.SessionInfo> sessions;
        try {
            sessions = await _ptyHost.ListAsync();
        } catch (Exception) {
            return;
        }
        // 待っている間にワークスペースが切り替わっていたら、拾ったタブは別のワークスペースへ紛れ込む。
        if (!ReferenceEquals(_tabs.CurrentTerminalWorkspace, terminalWorkspace))
            return;
        var orphans = sessions
            // 閉じたタブとして預かっているシェル（§24.41）は持ち主のいないシェルではない——拾うと閉じたタブが勝手に戻る。
            .Where(s => s.WorkspaceId == workspaceId && !s.Attached && s.ParkedUntilUtc is null
                && !detached.Contains(s.SessionId)
                && terminalWorkspace.AllTabs.All(t => t.Id != s.SessionId))
            .OrderBy(s => s.CreatedUtc)
            .ToList();
        if (orphans.Count == 0)
            return;
        foreach (var orphan in orphans) {
            var cwd = Directory.Exists(orphan.WorkingDirectory)
                ? orphan.WorkingDirectory!
                : _activeWorkspace?.RootPath ?? _terminal.CurrentDirectory;
            AddRestoredTerminalTab(cwd, orphan.SessionId, customName: null);
        }
        SaveActiveWorkspaceSnapshot();
    }

    private TerminalTab AddRestoredTerminalTab(string cwd, Guid id, string? customName, string? colorKey = null, string? note = null) {
        var tab = CreateTerminalTab(cwd, id);
        tab.CustomName = customName;
        tab.ColorKey = TerminalTabColors.Normalize(colorKey);
        tab.Note = TabsViewModel.NormalizeNote(note);
        _terminalTabs.Add(tab);
        _vm.Tabs.AddTerminalTab(tab.Id, tab.View.HeaderTitle, false, customName, tab.ColorKey, tab.Note);
        return tab;
    }

    /// <summary>
    /// 画面だけ戻したタブの、新しいシェルの最初のプロンプト（OSC 133;A）で 1 行打つ（§34.13 の Claude Code の再開）。
    /// ClaudeHooksFeature の再開 と違って時間切れで打たない——戻したタブはタブを見るまでシェルが起きないので、
    /// 時間で打つとまだ居ないシェルへ捨てることになる。前回の画面の中の印は再生として届くので、ここへは来ない。
    /// </summary>
    private void RunAtFirstPrompt(TerminalTab tab, string command) {
        void OnActivity(object? sender, ShellCommandActivityEventArgs e) {
            if (e.Phase != ShellCommandPhase.PromptStart)
                return;
            tab.View.ShellCommandActivity -= OnActivity;
            Dispatcher.BeginInvoke(() => tab.View.SendTerminalInput(command + "\r"));
        }
        tab.View.ShellCommandActivity += OnActivity;
    }

    /// <summary>
    /// 閉じたタブのシェルを確実に殺す。表示されたことのあるタブはビューの Dispose で殺しているが、
    /// 復元しただけで一度も表示していないタブはまだ繋がっておらず、ビューからは届かない——放っておくと
    /// 次の復元で「拾う」側に回って生き返る。
    /// </summary>
    public void KillPersistentTerminal(Guid tabId) {
        // 設定は今の値で、このタブが常駐で作られたかとは限らないので見ない（居なければ何も起きない）。
        // 先勝ちに負けたタブの同じ ID のシェルは、別の Loomo の持ち物。
        // 前回の画面を残したまま一度も表示しなかったタブ（§34.13）：閉じたのだから次の起動で戻さない。
        sk0ya.Loomo.Core.Pty.TerminalScreenRestore.Discard(sk0ya.Loomo.Core.Pty.TerminalScreenRestore.DefaultDirectory, tabId);
        if (_localTerminalTabs.TryRemove(tabId, out _))
            return;
        if (_ptyHost.IsAvailable)
            _ = _ptyHost.KillAsync(tabId);
    }
}
