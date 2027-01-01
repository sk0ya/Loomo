using Terminal.Tabs;

namespace sk0ya.Loomo.App.Services;

/// <summary>OSC 7501 の申告を取り込んだ結果（§24.61）。<see cref="Claude"/> はタイトルの印と同じ後始末に回す。
/// <see cref="HumanTurnStarted"/> は Claude 以外のプログラムが見ていない間に人を待ち始めた（袖に印・タスクバーの点滅）。</summary>
internal readonly record struct ProgramStatusTransition(
    ClaudeCodeTitleTransition Claude, bool HumanTurnStarted, bool ProgramsChanged);

/// <summary>Terminal・IDE・AI の未確認活動状態と遷移を保持する。</summary>
internal sealed class PaneActivityTracker(Func<DateTime>? utcNow = null)
{
    private readonly Func<DateTime> _utcNow = utcNow ?? (() => DateTime.UtcNow);

    private sealed class TerminalState(Func<DateTime> utcNow)
    {
        private ClaudeAgentState? _phase;

        public bool Running;
        public int? UnseenExitCode;
        public ClaudeCodeStatus? Agent { get; set { field = value; TrackPhase(); } }
        public bool AgentUnseenTurn;
        public long AgentStamp;
        public bool AgentApproval;
        /// <summary>そのタブを見ていない間に終わったターン（タブ単位・§38.10）。<see cref="AgentUnseenTurn"/> は袖のバッジ用でペイン単位——
        /// ペインを見ていても、裏のタブで終わったことには気づけない。</summary>
        public bool TabUnseenTurn;
        /// <summary>そのタブが承認を待っている（タブ単位・§38.10）。申告（OSC 7501）があれば、見ても答えるまで残す。</summary>
        public bool TabApproval { get; set { field = value; TrackPhase(); } }
        /// <summary>待っているのが許可・認証でなく質問の答え（申告の kind・§38.12）。待っている間だけ意味を持つ。</summary>
        public bool AgentQuestion { get; set { field = value; TrackPhase(); } }
        public string? SessionId;
        public string? TranscriptPath;
        /// <summary>Claude Code が付けた題（印を外したタイトル）。一覧に出す。</summary>
        public string? AgentTitle;
        /// <summary>コマンドが OSC 9;4 で出している進捗（§24.35）。</summary>
        public TerminalProgress Progress;
        /// <summary>見ていない間に鳴ったベル（§24.35）。</summary>
        public bool UnseenBell;
        /// <summary>Claude Code が OSC 7501 で状態を申告している（§24.61）。その間はタイトルの印で状態を動かさない。</summary>
        public bool AgentReportsStatus;
        /// <summary>Claude 以外のプログラムの、いま動いている申告（§24.61）。</summary>
        public IReadOnlyList<ProgramStatusRecord> Programs = [];
        /// <summary>シェルのコマンドが最後に終わった時刻（OSC 133 D）。これより前の Claude の申告（落ちた Claude の done）は数えない。</summary>
        public DateTimeOffset LastCommandDoneAt;
        /// <summary>Claude がいまの状態（作業中・承認待ち・質問あり・手が空いた）になった時刻（§38.10.1）。いつからか分からなければ null。</summary>
        public DateTime? AgentSinceUtc;

        /// <summary>状態が移った時刻を覚える。手が空いてからの「終わった（未読）」「返事待ちかも」「待機」は 1 つの状態として数える
        /// （見ただけで 0 に戻さない）。居ると初めて分かったとき、claude を打つところを見ていなければ（常駐のシェルに繋ぎ直した）、
        /// 状態はその前から続いているので時刻は分からないままにする。</summary>
        private void TrackPhase()
        {
            ClaudeAgentState? phase = Agent is { } status
                ? ClaudeAgentTab.StateOf(status, TabApproval, AgentQuestion, unseenTurn: false, asksReply: false) : null;
            if (phase == _phase)
                return;
            AgentSinceUtc = phase is null || (_phase is null && !Running) ? null : utcNow();
            _phase = phase;
        }
    }

    private readonly Dictionary<Guid, TerminalState> _terminals = new();
    private long _agentClock;

    public bool TerminalCommandChanged(
        Guid tabId, bool commandExecuted, bool commandDone, int? exitCode, bool paneWatched)
    {
        if (!_terminals.TryGetValue(tabId, out var state))
            _terminals[tabId] = state = new TerminalState(_utcNow);
        var next = PaneActivityPresentation.TerminalCommandChanged(
            state.Running, state.UnseenExitCode, commandExecuted, commandDone, exitCode, paneWatched);
        if (!next.ShouldRefresh)
            return false;
        state.Running = next.Running;
        state.UnseenExitCode = next.UnseenExitCode;
        if (commandDone)
        {
            // 進捗を 0 に戻さずに終わるコマンドがある（途中で Ctrl+C など）。終わったら捨てる。
            state.Progress = default;
            // claude が終わればシェルのプロンプトに戻る。タイトルが戻るのを待たずに捨てる。
            state.Agent = null;
            state.AgentUnseenTurn = false;
            state.AgentApproval = false;
            state.TabUnseenTurn = false;
            state.TabApproval = false;
            state.AgentTitle = null;
            state.AgentReportsStatus = false;
            state.LastCommandDoneAt = DateTimeOffset.Now;
            _agentReplies.Remove(tabId);   // 次に起こした claude へ前の会話の「返事待ちかも」を持ち越さない
        }
        return true;
    }

    /// <summary>タイトル変化を Claude Code の状態として取り込む。戻り値の <c>TurnEnded</c> は
    /// 作業中→待機の遷移（ウィンドウが裏にあるときの呼び戻しに使う）。</summary>
    /// <param name="tabWatched">そのタブ自体が見えているか（省くとペインと同じ）。一覧・TABS の印はこちらで決める。</param>
    public ClaudeCodeTitleTransition TerminalTitleChanged(Guid tabId, string? title, bool paneWatched, bool? tabWatched = null)
    {
        var status = ClaudeCodeTitle.Parse(title);
        // 申告（OSC 7501）がある間は、状態は申告から決める。タイトルからは題だけ拾う（§24.61）。申告できる端末だと
        // Claude Code はタイトルに印を付けないので、印が無くてもタイトルそのものを題にする。
        if (_terminals.TryGetValue(tabId, out var reporting) && reporting.AgentReportsStatus)
        {
            reporting.AgentTitle = ClaudeCodeTitle.Subject(title)
                ?? (string.IsNullOrWhiteSpace(title) ? null : title.Trim());
            return default;
        }
        if (!_terminals.TryGetValue(tabId, out var state))
        {
            if (status is null)
                return default;
            _terminals[tabId] = state = new TerminalState(_utcNow);
        }
        // claude がまだ実行中（OSC133 の C を見て D を見ていない）なのに印の無いタイトルが来たら、終了ではない
        // （claude の中で動いた別のプログラムがタイトルを書いた等）ので今の状態を保つ。終了は D で捨てる
        // （TerminalCommandChanged）。
        if (status is null && state.Running)
            return default;
        var next = PaneActivityPresentation.ClaudeTitleChanged(
            state.Agent, state.AgentUnseenTurn, status, paneWatched);
        var tabChanged = ApplyTabTurn(state, next, tabWatched ?? paneWatched);
        state.Agent = next.Agent;
        state.AgentUnseenTurn = next.AgentUnseenTurn;
        if (status is not null)
            state.AgentTitle = ClaudeCodeTitle.Subject(title);
        if (next.Agent is not null)
            state.AgentStamp = ++_agentClock;
        // 承認したら作業が再開する（印が回り出す）。終了したら当然いらない。
        if (next.Agent is not ClaudeCodeStatus.Idle && (state.AgentApproval || state.TabApproval))
        {
            state.AgentApproval = false;
            state.TabApproval = false;
            return next with { ShouldRefresh = true };
        }
        return tabChanged ? next with { ShouldRefresh = true } : next;
    }

    /// <summary>
    /// ターミナルの中のプログラムが OSC 7501 で状態を申告した（§24.61）。Claude Code の申告は承認待ち・作業中・ターンの終わりの
    /// 正本にし（タイトルの印・フックより正確）、Claude 以外の申告は動いているもののために持つ。
    /// 承認待ちは、フックと同じく見ているペインでは残さない（ダイアログが目の前にある）。
    /// </summary>
    public ProgramStatusTransition TerminalProgramStatusChanged(
        Guid tabId, IReadOnlyList<ProgramStatusRecord> records, bool paneWatched, bool? tabWatched = null)
    {
        _terminals.TryGetValue(tabId, out var state);
        var claude = ProgramStatusPresentation.Claude(records, state?.LastCommandDoneAt ?? default);
        var others = ProgramStatusPresentation.Others(records);
        if (state is null)
        {
            if (claude is null && others.Count == 0)
                return default;
            _terminals[tabId] = state = new TerminalState(_utcNow);
        }

        var wasWaiting = state.Programs.Any(r => r.State == ProgramStatusState.Blocked);
        var programsChanged = !ProgramStatusPresentation.SameShape(state.Programs, others);
        state.Programs = others;
        var humanTurnStarted = !paneWatched && !wasWaiting && others.Any(r => r.State == ProgramStatusState.Blocked);

        ClaudeCodeTitleTransition transition = default;
        if (claude is { } c)
        {
            state.AgentReportsStatus = true;
            var next = PaneActivityPresentation.ClaudeTitleChanged(state.Agent, state.AgentUnseenTurn, c.Status, paneWatched);
            var tabChanged = ApplyTabTurn(state, next, tabWatched ?? paneWatched);
            state.Agent = next.Agent;
            state.AgentUnseenTurn = next.AgentUnseenTurn;
            if (next.ShouldRefresh)
                state.AgentStamp = ++_agentClock;   // 同じ申告の繰り返しでは並びを動かさない
            if (c.Title is { } subject)
                state.AgentTitle = subject;
            var refresh = next.ShouldRefresh || tabChanged;
            // 申告は正確なので、タブ単位の印は見ていても残し、答えたら解く（答えずに離れたタブを見失わない）。
            var question = c.Blocked && c.Kind == ProgramStatusKind.Question;
            if (state.AgentQuestion != question)
                (state.AgentQuestion, refresh) = (question, true);
            if (state.TabApproval != c.Blocked)
                (state.TabApproval, refresh) = (c.Blocked, true);
            if (c.Blocked && !paneWatched && !state.AgentApproval)
                (state.AgentApproval, refresh) = (true, true);
            else if (!c.Blocked && state.AgentApproval)
                (state.AgentApproval, refresh) = (false, true);   // 申告は正確なので、待ちが解けたら印も解く
            transition = next with { ShouldRefresh = refresh };
        }
        else if (state.AgentReportsStatus)
        {
            // 申告が消えた（clear・次のプロンプト・プロセスの終了）＝ Claude は居なくなった。
            state.AgentReportsStatus = false;
            state.Agent = null;
            state.AgentUnseenTurn = false;
            state.AgentApproval = false;
            state.TabUnseenTurn = false;
            state.TabApproval = false;
            state.AgentTitle = null;
            state.AgentQuestion = false;
            _agentReplies.Remove(tabId);
            transition = new ClaudeCodeTitleTransition(null, false, true, false);
        }
        return new ProgramStatusTransition(transition, humanTurnStarted, programsChanged);
    }

    /// <summary>タブの見出しに付け直す Claude の状態（§24.61）。OSC 7501 で申告している間だけ——申告しない Claude Code は
    /// 自分でタイトルに印を付けている。</summary>
    public ClaudeCodeStatus? TerminalAgentHeaderStatus(Guid tabId)
        => _terminals.TryGetValue(tabId, out var state) && state.AgentReportsStatus ? state.Agent : null;

    /// <summary>そのタブの、Claude 以外のプログラムのいま動いている申告（§24.61）。</summary>
    public IReadOnlyList<ProgramStatusRecord> ProgramsOf(Guid tabId)
        => _terminals.TryGetValue(tabId, out var state) ? state.Programs : [];

    /// <summary>Claude Code のフックが「承認を待っている」と知らせてきた（§24.1.1）。見ているなら残さない。
    /// 状態が変わったら true。</summary>
    public bool TerminalAgentNeedsApproval(Guid tabId, bool paneWatched, bool? tabWatched = null)
    {
        var markTab = !(tabWatched ?? paneWatched);
        if (paneWatched && !markTab)
            return false;
        if (!_terminals.TryGetValue(tabId, out var state))
            _terminals[tabId] = state = new TerminalState(_utcNow);
        if ((paneWatched || state.AgentApproval) && (!markTab || state.TabApproval))
            return false;
        if (!state.AgentReportsStatus)
            state.AgentQuestion = false;   // フックの permission_prompt は質問と区別できない。種類は申告だけから決める
        state.AgentApproval |= !paneWatched;
        state.TabApproval |= markTab;
        state.Agent ??= ClaudeCodeStatus.Idle;
        return true;
    }

    /// <summary>そのタブで動いている Claude Code のセッション（SessionStart フックで分かる）。</summary>
    public void TerminalAgentSessionStarted(Guid tabId, string sessionId, string? transcriptPath)
    {
        if (!_terminals.TryGetValue(tabId, out var state))
            _terminals[tabId] = state = new TerminalState(_utcNow);
        state.SessionId = sessionId;
        state.TranscriptPath = transcriptPath;
    }

    /// <summary>
    /// 常駐のシェルに繋ぎ直したタブで、シェルの下に動いている claude を見つけた（§45.3 P0e）。セッションを結び、状態がまだ
    /// 分からなければ（タイトルの印も申告もまだ来ていない）Claude Code の書いた状態で始める——復元の直後、待機中の claude は
    /// 次にタイトルが変わるまで見えなかった（§38.7）。タイトルか申告がもう来ていれば、状態はそちらのまま。
    /// </summary>
    /// <param name="statusSince">その状態になった時刻（Claude Code の記録）。こちらで時刻が分かっていないときだけ使う（§38.10.1）。</param>
    public ClaudeCodeTitleTransition TerminalAgentDiscovered(
        Guid tabId, string sessionId, string? transcriptPath, ClaudeCodeStatus? status, DateTimeOffset? statusSince = null)
    {
        if (!_terminals.TryGetValue(tabId, out var state))
            _terminals[tabId] = state = new TerminalState(_utcNow);
        var changed = state.SessionId != sessionId;
        state.SessionId = sessionId;
        state.TranscriptPath = transcriptPath;
        if (status is { } known && state.Agent is null && !state.AgentReportsStatus)
        {
            state.Agent = known;
            state.AgentStamp = ++_agentClock;
            changed = true;
        }
        if (statusSince is { } since && state.AgentSinceUtc is null && state.Agent == status && !state.TabApproval)
        {
            state.AgentSinceUtc = since.UtcDateTime;
            changed = true;
        }
        return new ClaudeCodeTitleTransition(state.Agent, state.AgentUnseenTurn, changed, false);
    }

    public (string SessionId, string? TranscriptPath)? AgentSessionOf(Guid tabId)
        => _terminals.TryGetValue(tabId, out var state) && state.SessionId is { } id ? (id, state.TranscriptPath) : null;

    /// <summary>そのタブの前面で<b>いま</b>動いている Claude Code のセッション ID（§34.13）。フックで結び付いていて、
    /// まだ居なくなっていない（タイトルの印か OSC 7501 の申告がある）ときだけ。抜けた後の ID は返さない。</summary>
    public string? RunningAgentSessionOf(Guid tabId)
        => _terminals.TryGetValue(tabId, out var state) && state.Agent is not null ? state.SessionId : null;

    /// <summary>そのセッションの Claude Code が<b>いま</b>動いているタブ（<see cref="RunningAgentSessionOf"/> の逆引き）。無ければ null。</summary>
    public Guid? TabOfRunningSession(string sessionId)
    {
        foreach (var (id, state) in _terminals)
        {
            if (state.Agent is not null && string.Equals(state.SessionId, sessionId, StringComparison.OrdinalIgnoreCase))
                return id;
        }
        return null;
    }

    public bool ForgetTerminal(Guid tabId)
    {
        _agentReplies.Remove(tabId);
        return _terminals.Remove(tabId);
    }

    /// <summary>タブ → そのタブの Claude の最後の返事の書き出し（ターンの終わりに読む・次の頼みごとで消す）。</summary>
    private readonly Dictionary<Guid, Loomo.Services.ClaudeCode.ClaudeReplyPreview> _agentReplies = new();

    /// <summary>Claude の最後の返事の書き出しを覚える（null で消す）。変わったら true。</summary>
    public bool SetAgentReply(Guid tabId, Loomo.Services.ClaudeCode.ClaudeReplyPreview? reply)
    {
        if (reply is null)
            return _agentReplies.Remove(tabId);
        if (_agentReplies.TryGetValue(tabId, out var old) && old == reply)
            return false;
        _agentReplies[tabId] = reply;
        return true;
    }

    /// <summary>そのタブの Claude の最後の返事の書き出し。読んでいなければ null。</summary>
    public Loomo.Services.ClaudeCode.ClaudeReplyPreview? AgentReplyOf(Guid tabId)
        => _agentReplies.TryGetValue(tabId, out var reply) ? reply : null;

    /// <summary>最後の返事が人の答えを待っているか。見ても消えず、次の頼みごと（返事を消す）まで残る。</summary>
    private bool AsksReply(Guid tabId) => AgentReplyOf(tabId)?.Question is not null;

    /// <summary>コマンドが進捗を知らせてきた（OSC 9;4・§24.35）。表示が変わるなら true
    /// （同じ種類で % だけ動いたときも true——バッジの数字を書き換える）。</summary>
    public bool TerminalProgressChanged(Guid tabId, TerminalProgress progress)
    {
        if (!_terminals.TryGetValue(tabId, out var state))
        {
            if (!progress.IsActive)
                return false;
            _terminals[tabId] = state = new TerminalState(_utcNow);
        }
        if (state.Progress == progress)
            return false;
        state.Progress = progress;
        return true;
    }

    /// <summary>ベルが鳴った（§24.35）。ペインを見ているなら残さない（見えているタブの帯には Terminal 自身が印を出す）。
    /// 状態が変わったら true。</summary>
    public bool TerminalBellRang(Guid tabId, bool paneWatched)
    {
        if (paneWatched)
            return false;
        if (!_terminals.TryGetValue(tabId, out var state))
            _terminals[tabId] = state = new TerminalState(_utcNow);
        if (state.UnseenBell)
            return false;
        state.UnseenBell = true;
        return true;
    }

    /// <summary>Claude Code が居るタブ（§38.8 の一覧）。人間の番が先：承認待ち → 質問あり → 返事待ちかも →
    /// 終わった（未読）→ 待機 → 作業中（<see cref="ClaudeAgentState"/> の並び）。同じ段の中は最後に印が動いた順。</summary>
    public IReadOnlyList<ClaudeAgentTab> AgentTabs()
        => _terminals
            .Where(pair => pair.Value.Agent is not null)
            .Select(pair => new ClaudeAgentTab(
                pair.Key, ClaudeAgentTab.StateOf(pair.Value.Agent!.Value, pair.Value.TabApproval, pair.Value.AgentQuestion,
                    pair.Value.TabUnseenTurn, AsksReply(pair.Key)),
                pair.Value.AgentTitle, pair.Value.SessionId, pair.Value.TranscriptPath, pair.Value.AgentStamp,
                pair.Value.TabUnseenTurn, pair.Value.AgentSinceUtc))
            .OrderBy(tab => tab.State)
            .ThenByDescending(tab => tab.Stamp)
            .ToList();

    /// <summary>そのタブの前面でシェル以外が動いているか（OSC133 の C を見て D 未着、または Claude Code）。
    /// 動いている間に打ち込んだ行はシェルでなくそのプログラムに届く。</summary>
    public bool IsTerminalBusy(Guid tabId)
        => _terminals.TryGetValue(tabId, out var state) && (state.Running || state.Agent is not null);

    /// <summary>素材を Claude Code へ送るときの宛先タブ。いま前に出ているタブが Claude なら
    /// それ、でなければ最後に Claude の印が動いたタブ。Claude が居なければ null。</summary>
    public Guid? AgentTabFor(Guid? activeTabId)
    {
        if (activeTabId is { } active && _terminals.TryGetValue(active, out var current) && current.Agent is not null)
            return active;
        Guid? best = null;
        long bestStamp = -1;
        foreach (var (id, state) in _terminals)
        {
            if (state.Agent is not null && state.AgentStamp > bestStamp)
                (best, bestStamp) = (id, state.AgentStamp);
        }
        return best;
    }

    /// <summary>ターンの終わりをタブ単位の印に写す。変わったら true。</summary>
    private static bool ApplyTabTurn(TerminalState state, ClaudeCodeTitleTransition next, bool tabWatched)
    {
        var unseen = next.Agent == ClaudeCodeStatus.Idle && (next.TurnEnded ? !tabWatched : state.TabUnseenTurn);
        if (unseen == state.TabUnseenTurn)
            return false;
        state.TabUnseenTurn = unseen;
        return true;
    }

    /// <summary>そのタブが目に入った（§38.10）：終わったターンの印を流す。承認待ちは、申告があれば答えるまで残す
    /// （フックだけだと断ったことが分からず残り続けるので、見たら流す）。変わったら true。</summary>
    public bool MarkTabSeen(Guid tabId)
    {
        if (!_terminals.TryGetValue(tabId, out var state))
            return false;
        var clearApproval = state.TabApproval && !state.AgentReportsStatus;
        if (!state.TabUnseenTurn && !clearApproval)
            return false;
        state.TabUnseenTurn = false;
        if (clearApproval)
            state.TabApproval = false;
        return true;
    }

    /// <summary>そのペインが目に入った：袖のバッジの印を流す。タブ単位の印は <see cref="MarkTabSeen"/>。</summary>
    public bool MarkSeen(PaneKind kind)
    {
        if (kind == PaneKind.Terminal)
        {
            foreach (var state in _terminals.Values)
            {
                state.UnseenExitCode = null;
                state.AgentUnseenTurn = false;
                state.AgentApproval = false;
                state.UnseenBell = false;
            }
            return true;
        }
        return false;
    }

    public PaneActivityKind AggregateTerminal(out int exitCode) => AggregateTerminal(out exitCode, out _);

    public PaneActivityKind AggregateTerminal(out int exitCode, out TerminalProgress progress)
        => PaneActivityPresentation.AggregateTerminal(
            _terminals.Select(pair => new TerminalActivitySource(
                pair.Value.Running, pair.Value.UnseenExitCode, pair.Value.Agent, pair.Value.AgentUnseenTurn, pair.Value.AgentApproval,
                pair.Value.AgentQuestion, AsksReply(pair.Key), pair.Value.Progress, pair.Value.UnseenBell)), out exitCode, out progress);
}
