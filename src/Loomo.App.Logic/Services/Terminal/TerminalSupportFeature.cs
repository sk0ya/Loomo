using System.IO;
using System.Windows.Threading;
using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.Services.ClaudeCode;

namespace sk0ya.Loomo.App.Services;

/// <summary>
/// ターミナルサポートの「会話・出力」（§39）。前に出ているターミナルのタブを追従元にして、その様子
/// （前面のコマンド・Claude の状態・実行し終えたコマンド）を <see cref="TerminalSupportViewModel"/> へ流す。
/// <para><b>新しく見張るものは無い</b>——材料はタブの様子の表（§24.53 <see cref="TerminalStatusBoard"/>）・袖の活動
/// （§24.1.1 <see cref="PaneActivityTracker.AgentTabs"/>）・コマンドの出力の置き場（§24.21）と同じ。
/// 引き直しは合図をまとめて 1 回にし、<b>ペインが見えていないときは何もしない</b>（見えた瞬間に追いつく）。</para>
/// <para>Claude の記録は作業中だけ数秒おきに読み直す。長さと更新時刻が変わっていなければ開きもしない。</para>
/// </summary>
/// <param name="pane">「会話・出力」の置き場（見えているときだけ引き直す）。</param>
/// <param name="previewFolder">会話・出力の画像を置く一時フォルダー（EditorSupport のページと同じ置き場）。</param>
internal sealed class TerminalSupportFeature(
    TerminalSupportViewModel model,
    FrameworkElement pane,
    string previewFolder,
    IWorkspaceService workspace,
    PaneActivityTracker activity,
    TerminalStatusBoard status,
    TerminalOutputsFeature outputs,
    ClaudeInputSender claudeInput,
    ClaudeProvenanceFeature provenance,
    IRoomWindow window,
    IRoomEditors editors,
    IRoomTerminals terminals,
    IRoomEditorSupport editorSupport)
{
    private bool _refreshQueued;
    private DispatcherTimer? _claudeTimer;

    /// <summary>作業中の Claude の記録を読み直す間隔。ターンの終わり・承認待ちは合図で即座に読むので、
    /// これは「作業の途中経過（いま何を書き換えているか）」のための間隔。</summary>
    private static readonly TimeSpan TerminalSupportClaudeInterval = TimeSpan.FromSeconds(4);

    /// <summary>tasks.json のタスクとして打ち込んだ1行 → その読み方（§39.5.1）。出力の置き場はコマンド行で引くので、同じ鍵で持つ。
    /// どのタスクの出力かは、タスクの実行が打ち込んだ行（<see cref="sk0ya.Loomo.Core.Tasks.TaskInvocation.TerminalLine"/>）で分かる。</summary>
    private readonly Dictionary<string, TerminalOutputMatching> _taskOutputMatching = new(StringComparer.Ordinal);

    /// <summary>タスクの1段が終わった：打ち込んだ行とそのタスクの matcher を覚え、見せている回を読み直す。</summary>
    public void RememberTaskOutputMatching(sk0ya.Loomo.Core.Tasks.TaskRunStep step) {
        if (step.Task.Matchers.Count == 0 || RecentTerminalCommands.Normalize(step.Invocation.TerminalLine) is not { } line)
            return;
        _taskOutputMatching[line] = new TerminalOutputMatching(
            new sk0ya.Loomo.Core.Tasks.ProblemMatchContext(step.Task.WorkspaceFolder, step.Invocation.Cwd), step.Task.Matchers);
        model.RepresentOutput();
    }

    public void Start() {
        // Claude Code へ渡した一時ファイルの掃除（一日より前のもの）。ファイル I/O なので UI スレッドの外で。
        _ = Task.Run(() => ClaudeHandoffFiles.PruneOld(TimeSpan.FromDays(1)));
        model.SetDisplayPath(path => workspace.ToDisplayPath(path));
        model.SetWorkspaceFilter(path => workspace.Contains(path));
        // 画像はページと同じ一時フォルダーの下に置く（§39.10）。古いものの片付けは裏で。
        var images = new TerminalSupportImageStore(previewFolder);
        _ = Task.Run(images.CleanStale);
        model.SetImageStore(images);
        // 出力の中の相対パス（ビルドの診断）は、その回を実行した場所と、そこを持つワークスペースのフォルダーから解く。
        // tasks.json のタスクから打ち込んだ行なら、そのタスクの matcher と基準（§31.17）。
        model.SetOutputMatching(output => {
            if (_taskOutputMatching.TryGetValue(output.Command, out var task))
                return task;
            var cwd = output.WorkingDirectory;
            var folder = workspace.FolderForOrPrimary(cwd) ?? cwd ?? "";
            return new TerminalOutputMatching(new sk0ya.Loomo.Core.Tasks.ProblemMatchContext(folder, cwd ?? folder));
        });

        model.FileOpenRequested += (_, path) => _ = editors.OpenAtAsync(path, 0, 0);
        model.OutputOpenRequested += (_, output) => _ = outputs.OpenInEditorAsync(output);
        model.OutputToClaudeRequested += (_, output) => _ = claudeInput.HandTextAsync(TerminalCommandOutputs.DocumentName(output), output.Text, ReportNotice);
        model.OutputCompareRequested += (_, output) => {
            if (outputs.Active?.PreviousOf(output) is { } previous)
                outputs.Compare(previous, output);
        };
        model.PinnedRecordClosed += (_, _) => RequestRefresh();
        // ターンの右クリック →「この頼みごとの差分を開く」（§43.6 A3）。
        model.RequestDiffRequested += (_, turn) => provenance.OpenTurnDiff(turn.SessionId, turn.PromptLine);
        model.CommandInsertRequested += (_, command) => terminals.SendToPrompt(command);
        model.GoToTerminalRequested += (_, _) => {
            if (terminals.ActiveTab is { } tab)
                terminals.GoTo(tab.Id);
        };

        status.Changed += RequestRefresh;
        status.Ticked += now => {
            if (pane.IsVisible)
                model.Tick(now);
        };
        // 隠れている間は引き直さないので、見えた瞬間に追いつく。
        pane.IsVisibleChanged += (_, e) => {
            if (e.NewValue is true)
                RequestRefresh();
            UpdateClaudeTimer();
        };
    }

    /// <summary>Claude Code へ渡せなかった理由などを知らせる。面が隠れていれば、その欄に書いても誰も見ないのでトーストで。</summary>
    public void ReportNotice(string message) {
        if (pane.IsVisible)
            model.ReportNotice(message);
        else if (message.Length > 0)
            ToastService.Info(message);
    }

    /// <summary>引き直しを予約する（すでに予約があれば何もしない）。タブの切り替え・Claude の状態・
    /// コマンドの始まりと終わり・出力の切り出しから呼ばれる。</summary>
    public void RequestRefresh() {
        if (_refreshQueued || !pane.IsVisible)
            return;
        _refreshQueued = true;
        window.Window.Dispatcher.BeginInvoke(DispatcherPriority.Background, RefreshTerminalSupport);
    }

    private void RefreshTerminalSupport() {
        _refreshQueued = false;
        var subject = BuildTerminalSupportSubject();
        var store = outputs.Active;
        IReadOnlyList<TerminalCommandOutput> runs = subject is not null && store is not null ? store.ForTab(subject.TabId) : [];
        model.Update(subject, runs, run => store?.PreviousOf(run) is not null, DateTime.UtcNow);
        if (subject?.Mode == TerminalSupportMode.ClaudeCode)
            _ = RefreshTerminalSupportClaudeAsync(subject);
        UpdateClaudeTimer();
    }

    private TerminalSupportSubject? BuildTerminalSupportSubject() {
        if (terminals.ActiveTab is not { } tab)
            return null;
        var tabStatus = status.StatusOf(tab.Id);
        var agent = activity.AgentTabs().FirstOrDefault(a => a.TabId == tab.Id);
        var cwd = tabStatus.WorkingDirectory is { Length: > 0 } known ? known : tab.View.WorkingDirectory;
        return new TerminalSupportSubject(tab.Id, status.Title(tab.Id) ?? "Terminal", cwd,
            tabStatus.RunningCommand, tabStatus.RunningSinceUtc, agent);
    }

    /// <summary>
    /// このタブの Claude の記録を決めて読み直す（§39.4.2）。SessionStart のフックで結び付いていればそれ（タブ ID 付きで
    /// 届くので確定）。無ければ<b>動いている claude のプロセスから確かめる</b>（<see cref="ClaudeLiveSessions.Match"/>：
    /// タブのシェルの PID が分かればその子孫、分からなければこの Loomo の端末の中・同じ場所・ほかのタブのものでない）。確かめられなければ何も出さない——
    /// 場所の記録フォルダーの最新を当て推量すると、Loomo の外で動いている別の claude の会話を出してしまう。
    /// </summary>
    private async Task RefreshTerminalSupportClaudeAsync(TerminalSupportSubject subject) {
        // 記録を留めている間（§43.6 A4）は、タブのセッションで上書きしない。
        if (model.IsPinnedRecord)
            return;
        if (activity.AgentSessionOf(subject.TabId) is { TranscriptPath: { Length: > 0 } hooked }) {
            await model.RefreshClaudeAsync(hooked, unresolvedReason: null);
            return;
        }
        var claimed = terminals.AllTabs
            .Where(t => t.Id != subject.TabId)
            .Select(t => activity.AgentSessionOf(t.Id)?.SessionId)
            .OfType<string>()
            .ToHashSet(StringComparer.Ordinal);
        var typedAt = TerminalProgramCatalog.Match(subject.RunningCommand)?.Id == TerminalProgramCatalog.ClaudeId
            ? subject.RunningSinceUtc : null;
        var clue = new ClaudeTabClue(subject.WorkingDirectory, typedAt);
        var loomoPid = Environment.ProcessId;
        var shellPid = terminals.ShellProcessId(subject.TabId);
        ClaudeSessionMatch match;
        try {
            match = await Task.Run(() => {
                var processes = ClaudeLiveSessions.SnapshotParents();
                Func<int, bool>? underShell = shellPid is { } shell && processes.ContainsKey(shell)
                    ? pid => ClaudeLiveSessions.IsDescendantOf(pid, shell, processes)
                    : null;   // シェルの PID が分からない・もう居ない（PID は再利用されうる）なら場所と時刻で
                return ClaudeLiveSessions.Match(ClaudeLiveSessions.Read(),
                    pid => ClaudeLiveSessions.IsInsideLoomoTerminal(pid, processes, loomoPid), clue, claimed, underShell);
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception) {
            match = new ClaudeSessionMatch(null, $"Claude Code のセッションを確かめられませんでした: {ex.Message}");
        }
        if (terminals.ActiveTab?.Id != subject.TabId || model.IsPinnedRecord)
            return;
        await model.RefreshClaudeAsync(
            match.Session is { } session ? ClaudeLiveSessions.TranscriptPath(session) : null, match.Reason);
    }

    /// <summary>Claude が作業中で、ペインが見えている間だけ回す。</summary>
    private void UpdateClaudeTimer() {
        var working = pane.IsVisible
            && terminals.ActiveTab is { } tab
            && activity.AgentTabs().FirstOrDefault(a => a.TabId == tab.Id) is { State: ClaudeAgentState.Working };
        if (!working) {
            _claudeTimer?.Stop();
            return;
        }
        if (_claudeTimer is null) {
            _claudeTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TerminalSupportClaudeInterval };
            _claudeTimer.Tick += (_, _) => {
                if (BuildTerminalSupportSubject() is { Mode: TerminalSupportMode.ClaudeCode } subject)
                    _ = RefreshTerminalSupportClaudeAsync(subject);
                UpdateClaudeTimer();
            };
        }
        if (!_claudeTimer.IsEnabled)
            _claudeTimer.Start();
    }

    /// <summary>ページ（会話・出力）の本文のリンク（ファイル・URL）。振り分けは EditorSupport のプレビューと同じ口。相対パスは
    /// タブの cwd から解く——Claude は自分の作業フォルダーからの相対で書き、出力の file:line は絶対パスにしてある。</summary>
    public void OnConversationLink(string href) {
        var cwd = BuildTerminalSupportSubject()?.WorkingDirectory;
        var source = cwd is { Length: > 0 } ? Path.Combine(cwd, "claude-conversation.md") : null;
        _ = editorSupport.OpenLinkAsync(href, source);
    }
}
