using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.Services.ClaudeCode;

namespace sk0ya.Loomo.App.Services;

/// <summary>
/// ペインの活動の見張り（袖＝周辺視野・§24.1）。ターミナルのコマンド・進捗・ベル・通知・プログラムの申告（OSC 7501）・Claude Code の状態（§24.1.1・§38.6）と、
/// IDE / TS IDE の長い処理を <see cref="PaneActivityTracker"/> へ流し、見え方が変わったら <see cref="BadgeChanged"/> で知らせる。
/// 見ていない間に終わった・人を待ち始めたときは通知欄へ出し、Loomo が裏ならタスクバーの点滅を頼む（<see cref="FlashRequested"/>）。
/// バッジやタスクバーを描くのは部屋（ShellWindow）。
/// </summary>
/// <param name="isPaneWatched">そのペインが画面に出ているか（ドックなら出ている面、タイルなら見えている葉）。</param>
internal sealed class PaneActivityMonitor(
    PaneActivityTracker tracker,
    LoomoSettings settings,
    TerminalStatusBoard terminalStatus,
    Func<PaneKind, bool> isPaneWatched,
    IRoomWindow window,
    IRoomTerminals terminals)
{
    /// <summary>そのペインのバッジ（袖のカード・ドックの帯・タスクバーの進捗）を描き直す。</summary>
    public event Action<PaneKind>? BadgeChanged;
    /// <summary>Loomo が裏にいる：前に出るまでタスクバーを点滅させる。</summary>
    public event Action? FlashRequested;
    /// <summary>Claude Code が起きた・終わった・状態が変わった（そのタブの見出しの印を付け直す・「Claude Code へ渡す」を出し入れする）。</summary>
    public event Action<Guid>? ClaudeStateChanged;
    /// <summary>そのタブの Claude Code のターンが終わった（開いたままのタブを読み直す・動きを録る・§44.3）。</summary>
    public event Action<Guid>? ClaudeTurnEnded;
    /// <summary>ターミナルで動いているプログラムが変わった（動いているもの面・§24.54）。</summary>
    public event Action? ProgramsChanged;

    /// <summary>ターミナルのどれかで最後に終わったコマンド（コマンド行・終了コード）。Git ペインの bisect が判定に使う（§24.100）。</summary>
    public (string Command, int? ExitCode)? LastTerminalCommand { get; private set; }

    private bool IsTerminalWatched => isPaneWatched(PaneKind.Terminal);

    /// <summary>そのタブ自体が見えているか（ペインが出ていて、分割のどれかに立っている・§38.10）。</summary>
    private bool IsTabWatched(Guid tabId)
        => terminals.IsDetached(tabId) ? terminals.IsDetachedShown(tabId) : IsTerminalWatched && terminals.IsShown(tabId);

    /// <summary>そのタブの置き場が目に入っているか（ペインに居るならペイン、別ウィンドウに居るならその窓・§21.4.1）。</summary>
    private bool IsPlaceWatched(Guid tabId)
        => terminals.IsDetached(tabId) ? terminals.IsDetachedShown(tabId) : IsTerminalWatched;

    /// <summary>可視ターミナルへ cd やインストールを打ち込む経路（TerminalService）に、前面が埋まっているかを教える。
    /// Claude Code が居るタブへ cd を打てば、それが Claude への頼みごととして送信される。</summary>
    public void WireForegroundBusy(TerminalService terminal)
        => terminal.IsForegroundBusy = view =>
            terminals.Tabs.FirstOrDefault(t => ReferenceEquals(t.View, view)) is { } tab && tracker.IsTerminalBusy(tab.Id);

    /// <summary>ターミナルのタブを見張る。</summary>
    public void HookTerminal(TerminalTab tab)
    {
        tab.View.ShellCommandActivity += (_, e) => OnShellActivity(tab.Id, e);
        // 見出し（HeaderTitleChanged）ではなく生のタイトル：見出しは / \ を含む部分を捨てるので「◐ Fix src/foo.cs」が読めなくなる（§38.6）。
        tab.View.WindowTitleChanged += (_, title) => ApplyClaudeTransition(tab.Id, tracker.TerminalTitleChanged(tab.Id, title, IsPlaceWatched(tab.Id), IsTabWatched(tab.Id)));
        // コマンドが出す進捗（OSC 9;4）とベル（BEL）も袖へ（§24.35）。
        tab.View.TaskbarProgressChanged += (_, e) => OnProgressChanged(tab.Id, e);
        tab.View.BellRang += (_, _) => OnBellRang(tab.Id);
        // プログラムが自分で言う状態（OSC 7501）。Claude Code は承認待ち・質問・作業中・ターンの終わりを申告する（§24.61）。
        tab.View.ProgramStatusChanged += (_, e) => OnProgramStatusChanged(tab.Id, e.Records);
        // コマンドが出す通知（OSC 9・OSC 777）はタブの中の 5 秒のトーストではなく、部屋の通知欄へ（§24.49）。
        tab.View.NotificationReceived += (_, e) => OnNotification(tab.Id, e);
    }

    /// <summary>タブを閉じた。</summary>
    public void Forget(Guid tabId)
    {
        if (tracker.ForgetTerminal(tabId))
        {
            BadgeChanged?.Invoke(PaneKind.Terminal);
            ClaudeStateChanged?.Invoke(tabId);
        }
    }

    /// <summary>そのペインが目に入った：未確認の印を流す。</summary>
    public void MarkSeen(PaneKind kind)
    {
        if (tracker.MarkSeen(kind))
            BadgeChanged?.Invoke(kind);
        if (kind == PaneKind.Terminal)
            MarkShownTabsSeen();
    }

    /// <summary>いま見えているタブの「終わった（未読）」を流す（タブを切り替えた・分割が変わった・ペインが出た・§38.10）。</summary>
    public void MarkShownTabsSeen()
    {
        var changed = false;
        foreach (var tab in terminals.AllTabs)
        {
            if (IsTabWatched(tab.Id))
                changed |= tracker.MarkTabSeen(tab.Id);
        }
        if (changed)
            BadgeChanged?.Invoke(PaneKind.Terminal);
    }

    /// <summary>Claude Code のセッションを見つけた・状態が変わった（フック・記録から）。</summary>
    public void ApplyClaudeTransition(Guid tabId, ClaudeCodeTitleTransition transition)
    {
        if (transition.ShouldRefresh)
        {
            BadgeChanged?.Invoke(PaneKind.Terminal);
            ClaudeStateChanged?.Invoke(tabId);
        }
        if (!transition.TurnEnded)
            return;
        ClaudeTurnEnded?.Invoke(tabId);
        if (!window.IsActive)
            FlashRequested?.Invoke();
    }

    /// <summary>Claude Code が承認を待ち始めた（フック）。見ていなければ印を残す。</summary>
    public void AgentNeedsApproval(Guid tabId)
    {
        if (tracker.TerminalAgentNeedsApproval(tabId, IsPlaceWatched(tabId), IsTabWatched(tabId)))
            BadgeChanged?.Invoke(PaneKind.Terminal);
    }

    /// <summary>ターミナルのコマンドが出した通知を、出所（タブ名）と「そのタブへ」付きで通知欄に載せる（§24.49）。
    /// 見ていないタブからならベルと同じく袖に印を残し、Loomo が裏ならタスクバーを点滅させる。</summary>
    private void OnNotification(Guid tabId, TerminalNotificationEventArgs e)
    {
        e.Handled = true;
        NotificationService.Post(
            TerminalNotificationPresentation.Message(e.Title, e.Body), NotificationKind.Info,
            TerminalNotificationPresentation.Source(terminalStatus.Title(tabId)),
            new NotificationAction("そのタブへ", () => terminals.GoTo(tabId)));
        OnBellRang(tabId);
    }

    private void OnProgressChanged(Guid tabId, TaskbarProgressChangedEventArgs e)
    {
        var progress = new TerminalProgress(e.State switch
        {
            TaskbarProgressState.Normal => TerminalProgressKind.Normal,
            TaskbarProgressState.Error => TerminalProgressKind.Error,
            TaskbarProgressState.Indeterminate => TerminalProgressKind.Indeterminate,
            TaskbarProgressState.Warning => TerminalProgressKind.Warning,
            _ => TerminalProgressKind.None,
        }, Math.Clamp(e.Progress, 0, 100));
        if (tracker.TerminalProgressChanged(tabId, progress))
            BadgeChanged?.Invoke(PaneKind.Terminal);
    }

    /// <summary>ベル・通知・人を待ち始めた申告（§24.35）。見ていないタブなら袖に印を残す。Loomo が裏なら、<b>見えているタブで鳴っても</b>
    /// タスクバーを点滅させる——ペインが見えていても、人がほかのアプリにいるなら誰も見ていない。</summary>
    private void OnBellRang(Guid tabId)
    {
        var watched = IsPlaceWatched(tabId);
        var marked = tracker.TerminalBellRang(tabId, watched);
        if (marked)
            BadgeChanged?.Invoke(PaneKind.Terminal);
        if (!window.IsActive && TerminalBellFlash.ShouldFlash(marked, watched))
            FlashRequested?.Invoke();
    }

    /// <summary>プログラムが OSC 7501 で状態を申告した（§24.61）。Claude Code の申告はタイトルの印と同じ後始末へ。
    /// Claude 以外のプログラムが見ていない間に人を待ち始めたら、ベルと同じく袖に印を残す。</summary>
    private void OnProgramStatusChanged(Guid tabId, IReadOnlyList<ProgramStatusRecord> records)
    {
        var transition = tracker.TerminalProgramStatusChanged(tabId, records, IsPlaceWatched(tabId), IsTabWatched(tabId));
        if (transition.ProgramsChanged)
            ProgramsChanged?.Invoke();
        if (transition.HumanTurnStarted)
            OnBellRang(tabId);
        ApplyClaudeTransition(tabId, transition.Claude);
    }

    private void OnShellActivity(Guid tabId, ShellCommandActivityEventArgs e)
    {
        if (e.Phase == ShellCommandPhase.CommandDone)
        {
            NotifyLongCommandIfUnwatched(tabId, e);
            if (!string.IsNullOrWhiteSpace(e.CommandLine))
                LastTerminalCommand = (e.CommandLine.Trim(), e.ExitCode);   // bisect の判定に使う（§24.100）
        }
        if (tracker.TerminalCommandChanged(tabId,
                e.Phase == ShellCommandPhase.CommandExecuted, e.Phase == ShellCommandPhase.CommandDone, e.ExitCode, IsPlaceWatched(tabId)))
            BadgeChanged?.Invoke(PaneKind.Terminal);   // PromptStart / CommandStart と実行中でない CommandDone は表示に影響しない
    }

    /// <summary>時間のかかったコマンドが見ていない間に終わったら、通知欄へ（「そのタブへ」付き）。Loomo が裏ならタスクバーも点滅させる（§24.97）。</summary>
    private void NotifyLongCommandIfUnwatched(Guid tabId, ShellCommandActivityEventArgs e)
    {
        var watched = terminals.IsDetached(tabId) ? terminals.IsDetachedShown(tabId, windowActive: true)
            : window.IsActive && IsTerminalWatched && terminals.ActiveTab?.Id == tabId;
        if (!LongCommandNotice.ShouldNotify(settings.NotifyLongTerminalCommands, e.Duration, watched))
            return;
        NotificationService.Post(
            LongCommandNotice.Message(e.CommandLine, e.ExitCode, e.Duration!.Value),
            LongCommandNotice.Kind(e.ExitCode),
            TerminalNotificationPresentation.Source(terminalStatus.Title(tabId)),
            new NotificationAction("そのタブへ", () => terminals.GoTo(tabId)));
        if (!window.IsActive)
            FlashRequested?.Invoke();
    }
}
