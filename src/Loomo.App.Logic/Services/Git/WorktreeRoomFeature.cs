using System.IO;
using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.Core.Files;

namespace sk0ya.Loomo.App.Services;

/// <summary>
/// Git ペインのワークツリーを<b>部屋のどこへ</b>開くか。ワークスペース（部屋）ごと移る／今の部屋にフォルダーとして足す／
/// 表示ターミナルをそこへ移す／エクスプローラー／決まったコマンドを回す。どれも部屋の配置に関わるので VM ではなくここが決める
/// （§24.5.2 の「行き先はホストが持つ」と同じ）。ほかのワークツリーでの同じファイル（§24.80）と、Claude Code が動いている印（§24.17.2）も。
/// <para>決まったコマンド（§24.104・GitLens 19.2.0 の Run Default Task）：<b>新しい</b>ターミナルのタブ（既存のタブには打たない・§24.3.1）で
/// そのワークツリーを場所にコマンドを回し、終了コード（OSC 133;D）を Git ペインの行に「✓ dotnet test」「✗ dotnet test」として戻す。
/// 回っている間は「▶」。コマンドはリポジトリ（メインのワークツリー）ごとに 1 つ覚え、次は入力欄に入れて出す（<see cref="WorktreeRuns.Remember"/>）。
/// 勝手には回さない。</para>
/// </summary>
/// <param name="agentSightings">この部屋のターミナルで動いている Claude Code（状態・記録・場所）。</param>
internal sealed class WorktreeRoomFeature(
    ShellViewModel vm,
    IWorkspaceService workspace,
    Func<IEnumerable<WorktreeAgentSighting>> agentSightings,
    IRoomWorkspace room,
    IRoomWindow window,
    IRoomEditors editors,
    IRoomTerminals terminals,
    IRoomDiff diff,
    IRoomPanes panes)
{
    /// <summary>シェルの最初のプロンプトを待つ長さ。シェル統合の無いシェルでは来ないので、そこで諦めて知らせる。</summary>
    private static readonly TimeSpan RunPromptTimeout = TimeSpan.FromSeconds(20);

    /// <summary>ワークツリーのパス → そこで最後に回したもの（このセッションの間だけ）。</summary>
    private readonly Dictionary<string, WorktreeRun> _runs = new(StringComparer.OrdinalIgnoreCase);

    private GitSessionViewModel Git => vm.GitSession;

    public void Start()
    {
        Git.WorktreeOpenRequested += (_, request) => Open(request);
        Git.WorktreeRemoving += (_, path) => DetachFolders(path);
        Git.WorktreeRemoved += (_, path) => vm.Workspaces.RemoveWorktreeRoom(path);
        Git.WorktreeMoved += (_, moved) => vm.Workspaces.MoveWorktreeRoom(
            moved.OldPath, moved.NewPath, p => File.Exists(p) || Directory.Exists(p));
        Git.WorktreeRoomLastUsed = vm.Workspaces.LastUsedOfRoot;
        vm.Tabs.WorktreeCounterpartsFor = CounterpartsForAsync;
        // 変更を別のワークツリーへ運ぶ先（§24.81）。Git ペインをまだ開いていなくて一覧が空なら、ここで読む。
        vm.GitPanel.WorktreesProvider = async () =>
        {
            if (Git.Worktrees.Count <= 1 && Git.IsRepository)
                await Git.RefreshWorktreesAsync();
            return Git.Worktrees;
        };
        vm.Tabs.WorktreeCounterpartRequested += (_, request) => _ = OpenCounterpartAsync(request);
        Git.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(GitSessionViewModel.Worktrees)) RefreshAgentMarks();
        };
    }

    /// <summary>ワークツリー一覧の「そこで Claude Code が動いている」印を、この部屋のターミナルの状態から
    /// 入れ直す（§24.17.2）。ターミナルの印が動いたときと一覧を読み直したときに呼ぶ。</summary>
    public void RefreshAgentMarks()
    {
        var worktrees = Git.Worktrees;
        var marks = worktrees.Count <= 1 && Git.WorktreeAgentMarks.Count == 0
            ? Git.WorktreeAgentMarks
            : WorktreeAgentMarks.For(worktrees, agentSightings());
        var current = Git.WorktreeAgentMarks;
        if (marks.Count == current.Count && marks.All(p => current.TryGetValue(p.Key, out var v) && v == p.Value))
            return;   // 同じなら差し替えない（行の再描画を起こさない）
        Git.WorktreeAgentMarks = marks;
    }

    private void Open(GitWorktreeOpenRequest request)
    {
        var path = request.Path;
        switch (request.Mode)
        {
            case GitWorktreeOpenMode.Workspace:
                SwitchTo(path);
                break;
            case GitWorktreeOpenMode.AddFolder:
                if (workspace.Folders.Any(f => WorkspacePaths.IsWithin(f, path) && WorkspacePaths.IsWithin(path, f)))
                    return;   // もう入っている
                if (!vm.FolderTree.AddFolderToWorkspace(path))
                    Dialogs.Message(window.Window,
                        "このワークツリーはワークスペースのフォルダーと親子関係にあるため、フォルダーとして追加できません。\n" +
                        "（リポジトリの中に置いたワークツリーは「ワークスペースとして開く」を使ってください）",
                        "フォルダーとして追加", MessageBoxButton.OK, MessageBoxImage.Information);
                break;
            case GitWorktreeOpenMode.Terminal:
                // エクスプローラーの「ターミナルでここへ」と同じ道（表示ターミナルへ送るのは移動だけ）。
                terminals.SetLocation(new TerminalSetRequest(path, IsDirectory: true));
                break;
            case GitWorktreeOpenMode.Explorer:
                FileExplorerLauncher.OpenInExplorer(path);
                break;
            case GitWorktreeOpenMode.RunCommand:
                _ = RunCommandAsync(path);
                break;
        }
    }

    /// <summary>
    /// ブランチを切り替えるようにワークツリーへ移る（§24.17.1）。部屋が無ければ今の部屋を写して作る
    /// ——写し元は<b>いまこの瞬間</b>の状態なので、先に捕まえてから渡す（定期保存は間引かれていて古い）。
    /// 切替の途中に押されたら、捨てずに終わるのを待つ（途中で写すと、半分入れ替わった部屋が写し元になる）。
    /// </summary>
    private async void SwitchTo(string path)
    {
        try
        {
            await room.Transition.WhenSettledAsync();
            room.Save(immediate: true);
            var request = new WorktreeSwitchRequest(
                path,
                Git.CurrentWorktree?.Path ?? workspace.PrimaryFolder ?? path,
                Git.MainWorktreePath ?? path,
                Git.Worktrees.Select(w => w.Path).ToList());
            vm.Workspaces.ActivateWorktree(request, room.Active, p => File.Exists(p) || Directory.Exists(p));
        }
        catch (Exception ex)
        {
            ToastService.Error($"ワークツリーへ切り替えられませんでした: {ex.Message}");
        }
    }

    /// <summary>ファイルの、ほかのワークツリーでの同じ相対パス（§24.80）。Git ペインをまだ開いていなくて一覧が空なら、ここで読む。</summary>
    private async Task<IReadOnlyList<WorktreeCounterpart>> CounterpartsForAsync(string filePath)
    {
        if (Git.Worktrees.Count <= 1 && Git.IsRepository)
            await Git.RefreshWorktreesAsync();
        return WorktreeCounterparts.For(filePath,
            Git.Worktrees.Where(w => !w.IsBare).Select(w => (w.Path, w.Branch)),
            File.Exists);
    }

    /// <summary>TABS の「ほかのワークツリーで ▸」（§24.80）。開くときは、いま見ている行へ合わせる——
    /// 「本線ではこの関数はどうなっていたか」を見たいので、ファイルの頭から探し直させない。</summary>
    private async Task OpenCounterpartAsync(WorktreeCounterpartRequest request)
    {
        var target = request.Target;
        if (!File.Exists(target.FilePath))
        {
            ToastService.Error($"{target.Label} にこのファイルはありません");
            return;
        }
        var line = editors.Tabs.FirstOrDefault(t => t.Id == request.Tab.Id) is { IsRealized: true } tab
            ? tab.Control.Caret.Line + 1 : 0;
        switch (request.Action)
        {
            case WorktreeCounterpartAction.OpenHere:
                await editors.OpenAtAsync(target.FilePath, line, 0);
                break;
            case WorktreeCounterpartAction.Compare when request.Tab.FilePath is { } current:
                // 左＝相手（比べる元）、右＝いまのファイル（行から飛ぶ先を手元の側にそろえる）。
                diff.CompareFiles(new FileCompareRequest(target.FilePath, current));
                break;
            case WorktreeCounterpartAction.OpenInRoom:
                try
                {
                    // 切替は列に積まれて Background で走るので、始まる（世代が進む）のを待ってから終わるのを待つ。
                    // 行き先がいまの部屋そのもの等で切替が起きなければ、待ち切ってそのまま開く。
                    var transition = room.Transition;
                    await transition.WhenSettledAsync();
                    var epoch = transition.Epoch;
                    SwitchTo(target.WorktreePath);
                    for (var i = 0; i < 100 && !transition.HasSwitchedSince(epoch); i++)
                        await Task.Delay(50);
                    await transition.WhenSettledAsync();
                    await editors.OpenAtAsync(target.FilePath, line, 0);
                }
                catch (Exception ex)
                {
                    ToastService.Error($"その部屋で開けませんでした: {ex.Message}");
                }
                break;
        }
    }

    /// <summary>
    /// 消すワークツリーを（フォルダーとして足してあれば）今のワークスペースから先に外す。言語サーバー・
    /// ファイル監視・ツリーが握ったまま消すと、Windows では「使用中」で削除が失敗する。
    /// プライマリは外せない（そもそも「いま開いているワークツリー」は削除できないようにしてある）。
    /// 写して作ったそのワークツリーの部屋は、ここではなく<b>消し終えてから</b>片付ける（<c>WorktreeRemoved</c>）。
    /// </summary>
    private void DetachFolders(string worktreePath)
    {
        var inside = workspace.Folders
            .Where(f => WorkspacePaths.IsWithin(worktreePath, f)
                        && !string.Equals(f, workspace.PrimaryFolder, StringComparison.OrdinalIgnoreCase))
            .ToList();
        foreach (var folder in inside)
            vm.FolderTree.RemoveFolderFromWorkspace(folder);
    }

    /// <summary>ワークツリーの行から決まったコマンドを回す（§24.104）。</summary>
    private async Task RunCommandAsync(string worktreePath)
    {
        var repository = Git.MainWorktreePath ?? worktreePath;
        var store = WorktreeRuns.DefaultStorePath;
        var remembered = WorktreeRuns.RememberedCommand(store, repository);
        var folder = Path.GetFileName(Path.TrimEndingDirectorySeparator(worktreePath));
        if (Dialogs.Prompt(window.Window, "このワークツリーでコマンドを実行",
                $"「{folder}」を場所にした新しいターミナルのタブで回します（コマンドはこのリポジトリ用に覚えます）",
                remembered ?? "") is not { Length: > 0 } command)
            return;
        try { WorktreeRuns.Remember(store, repository, command); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* 覚えられなくても回す */ }

        var tab = terminals.OpenAt(worktreePath, $"▶ {folder}");
        if (!await TerminalPrompt.WaitForFirstAsync(tab, RunPromptTimeout))
        {
            ToastService.Error("ターミナルの準備が間に合わなかったので、コマンドは回しませんでした。");
            return;
        }

        var key = Path.TrimEndingDirectorySeparator(worktreePath);
        _runs[key] = new WorktreeRun(key, command, DateTime.UtcNow);
        RefreshRunMarks();

        // 打った 1 回だけを見る（そのあと人がこのタブで打ったものは、このワークツリーの「決まったコマンド」ではない）。
        var executed = false;
        var dispatcher = window.Window.Dispatcher;
        void OnActivity(object? sender, ShellCommandActivityEventArgs e)
        {
            if (e.Phase == ShellCommandPhase.CommandExecuted)
            {
                executed = true;
                return;
            }
            if (e.Phase != ShellCommandPhase.CommandDone || !executed)
                return;
            tab.View.ShellCommandActivity -= OnActivity;
            var exitCode = e.ExitCode;
            dispatcher.BeginInvoke(() =>
            {
                if (_runs.TryGetValue(key, out var run) && run.Command == command && run.IsRunning)
                    _runs[key] = run with { ExitCode = exitCode, FinishedUtc = DateTime.UtcNow };
                RefreshRunMarks();
            });
        }
        tab.View.ShellCommandActivity += OnActivity;
        tab.View.SendTerminalInput(command + "\r");
        panes.Focus(PaneKind.Terminal);
    }

    private void RefreshRunMarks()
        => Git.WorktreeRunMarks = WorktreeRuns.Marks(_runs.Values);
}
