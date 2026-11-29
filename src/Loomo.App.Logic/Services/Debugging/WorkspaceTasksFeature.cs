using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.Core.Files;
using sk0ya.Loomo.Core.Tasks;

namespace sk0ya.Loomo.App.Services;

/// <summary>
/// 汎用タスクランナー（設計書 §31.17）。ワークスペース各フォルダーの <c>.vscode/tasks.json</c> を読み、選んだタスクを
/// <b>可視ターミナル</b>で実行して、出力を problem matcher で「問題」（Build・LSP と並ぶ発生源 Task）へ変換する。
/// 読み取り・実行順・照合は <see cref="Core.Tasks"/> の純粋部品で、ここは入口（パレット）と Problems への流し込みだけ。
/// tasks.json は実行のたびに読み直す——編集してすぐ試せることの方が、毎回の数ミリ秒より大事。
/// </summary>
internal sealed class WorkspaceTasksFeature(
    ITerminalService terminal,
    IWorkspaceService workspace,
    ShellViewModel vm,
    IRoomWorkspace room,
    IRoomWindow window,
    IRoomEditors editors,
    IRoomPanes panes,
    IRoomPalette palette,
    IRoomStatus status)
{
    private const string Category = "タスク";
    private WorkspaceTaskRunner? _runner;
    private WorkspaceTaskRunner Runner => _runner ??= new WorkspaceTaskRunner(terminal);

    /// <summary>タスクの1段が終わった（打ち込んだ行とその matcher を、ターミナルサポートが出力の読み方に使う・§39.5.1）。</summary>
    public event Action<TaskRunStep>? StepFinished;

    /// <summary>追っている watch タスク（無ければ null）。</summary>
    public WorkspaceTask? ActiveWatch => _runner?.ActiveWatch;

    private string? ActiveEditorFilePath
        => editors.ActiveTab is { } tab ? (tab.IsRealized ? tab.Control.FilePath : tab.PeekFilePath) : null;

    /// <summary>「タスクを実行…」。既定のビルドタスクを先頭に、tasks.json のタスクをパレットへ並べる。</summary>
    public void Open()
    {
        var file = WorkspaceTaskCatalog.Load(workspace.Folders);
        var preferred = workspace.FolderForOrPrimary(ActiveEditorFilePath);
        var items = WorkspaceTaskCatalog.Sort(file.Tasks, preferred)
            .Select(task => PaletteItem(task, file.Tasks))
            .ToList();
        if (items.Count == 0)
        {
            items.Add(new PaletteCommand(Category, "実行できるタスクはありません", () => { })
            {
                Detail = "ワークスペースのフォルダーに .vscode/tasks.json を置くと、ここから実行できます。"
                    + Environment.NewLine + "（label・command・args・options.cwd・group・problemMatcher・dependsOn・inputs に対応）"
                    + WarningsDetail(file.Warnings),
            });
        }
        else if (file.Warnings.Count > 0)
        {
            items.Add(new PaletteCommand(Category, $"tasks.json の警告（{file.Warnings.Count}件）", () => { })
            {
                Detail = string.Join(Environment.NewLine, file.Warnings),
            });
        }
        palette.ShowList(items);
    }

    /// <summary>「既定のビルドタスクを実行」。決められない（既定が無く build が複数／0）ならタスク一覧を開く。</summary>
    public void RunDefaultBuild()
    {
        var file = WorkspaceTaskCatalog.Load(workspace.Folders);
        var preferred = workspace.FolderForOrPrimary(ActiveEditorFilePath);
        if (WorkspaceTaskCatalog.DefaultBuild(file.Tasks, preferred) is { } task)
        {
            _ = RunAsync(task, file.Tasks);
            return;
        }
        status.Show(file.Tasks.Count == 0
            ? "tasks.json にタスクがありません。"
            : "既定のビルドタスクが決まっていません（group: { kind: \"build\", isDefault: true }）。一覧から選んでください。");
        Open();
    }

    /// <summary>watch の出力を追うのをやめる（コマンドは人間の端末で走り続ける）。シェル統合の無い端末では
    /// 終わりを検知できないので、次のタスクを打ち込めるようにする出口。</summary>
    public void StopWatching()
    {
        if (_runner?.ActiveWatch is not { } watch) return;
        _runner.StopWatching();
        status.Show($"watch タスク「{watch.Label}」の追跡をやめました（ターミナルでは走り続けています）。");
    }

    /// <summary>ワークスペースのフォルダーが変わった：タスクの結果（§31.17）は前のワークスペースのファイルを指しているので捨てる。
    /// 走り続けている watch の出力も前のワークスペースのものなので、追うのをやめる（コマンドそのものは人間の端末に残す）。</summary>
    public void ForgetWorkspace()
    {
        _runner?.StopWatching();
        vm.Debug.Problems.ClearTaskProblems();
        vm.TsIde.Problems.ClearTaskProblems();
    }

    private PaletteCommand PaletteItem(WorkspaceTask task, IReadOnlyList<WorkspaceTask> all)
    {
        var multiRoot = workspace.Folders.Count > 1;
        var title = multiRoot ? $"{task.Label}（{WorkspacePaths.FolderName(task.WorkspaceFolder)}）" : task.Label;
        return new PaletteCommand(Category, title, () => _ = RunAsync(task, all))
        {
            Badge = task.IsDefaultBuild ? "既定ビルド"
                : task.IsBackground ? "watch"
                : task.Group is { Length: > 0 } group ? group : null,
            Detail = Detail(task),
        };
    }

    private string Detail(WorkspaceTask task)
    {
        var lines = new List<string>();
        if (!string.IsNullOrWhiteSpace(task.Detail)) lines.Add(task.Detail!);
        if (task.Command is { } command)
            lines.Add("コマンド: " + string.Join(' ', new[] { command }.Concat(task.Args)));
        lines.Add("作業フォルダー: " + (task.Cwd ?? workspace.ToDisplayPath(task.WorkspaceFolder)));
        if (task.DependsOn.Count > 0) lines.Add("先に実行: " + string.Join("、", task.DependsOn));
        lines.Add(task.Matchers.Count > 0
            ? "問題への変換: " + string.Join("、", task.Matchers.Select(m => m.Owner))
            : "問題への変換: なし（problemMatcher 未指定）");
        if (task.IsBackground)
            lines.Add(task.Matchers.Any(m => m.Background is not null)
                ? "バックグラウンド（watch）：コンパイルが1回終わるたびに問題を差し替えます。Ctrl+C で止めるまで他のタスクは打ち込みません。"
                : "バックグラウンド（watch）：problemMatcher に background（beginsPattern / endsPattern）が無いので、問題へは止めたときに1回だけ変換します。");
        lines.Add("Enter で可視ターミナルで実行");
        return string.Join(Environment.NewLine, lines);
    }

    private static string WarningsDetail(IReadOnlyList<string> warnings)
        => warnings.Count == 0 ? "" : Environment.NewLine + Environment.NewLine + string.Join(Environment.NewLine, warnings);

    /// <summary>タスクを可視ターミナルで実行し、各タスクの終わりごとにその問題を差し替える。
    /// 途中でワークスペースを切り替えたら、結果は前のワークスペースのものなので流し込まない。</summary>
    private async Task RunAsync(WorkspaceTask task, IReadOnlyList<WorkspaceTask> all)
    {
        if (Runner.IsRunning)
        {
            status.Show("別のタスクを実行中です。終わってから実行してください。");
            return;
        }
        if (Runner.ActiveWatch is { } watch)
        {
            status.Show($"watch タスク「{watch.Label}」が可視ターミナルで実行中です。Ctrl+C で止めるか、"
                + "パレットの「追跡をやめる」を選んでから実行してください。");
            return;
        }
        var workspaceId = room.Active?.Id;
        panes.Show(PaneKind.Terminal);
        status.Show($"タスク「{task.Label}」を実行中…");
        try
        {
            var result = await Runner.RunAsync(task, all, ActiveEditorFilePath, step =>
            {
                StepFinished?.Invoke(step);
                if (room.Active?.Id == workspaceId)
                    PublishProblems(step);
            },
            onWatchProblems: (watched, problems) =>
            {
                if (room.Active?.Id != workspaceId) return;
                PublishProblems(watched, problems);
                var errors = problems.Count(p => p.Severity == TaskProblemSeverity.Error);
                var warnings = problems.Count(p => p.Severity == TaskProblemSeverity.Warning);
                status.Show(problems.Count == 0
                    ? $"watch「{watched.Label}」: 問題なし"
                    : $"watch「{watched.Label}」: エラー {errors} / 警告 {warnings}（「問題」タブ）");
            },
            onWatchFinished: (watched, exitCode) =>
            {
                if (room.Active?.Id != workspaceId) return;
                status.Show(exitCode is { } code
                    ? $"watch タスク「{watched.Label}」が終わりました（終了コード {code}）"
                    : $"watch タスク「{watched.Label}」の出力を追えなくなりました（ターミナルが閉じられました）");
            },
            askInput: AskInputAsync);
            status.Show(result.Summary());
        }
        catch (Exception ex)
        {
            status.Show($"タスク「{task.Label}」を実行できませんでした: {ex.Message}");
        }
    }

    /// <summary><c>${input:…}</c> の値を訊く（§31.17.6）。promptString は入力ダイアログ（<c>password</c> なら伏せ字）、
    /// pickString はパレット——タスクを選んだのと同じ場所で、同じキー操作のまま続けて選べる。
    /// 取り消し（キャンセル・Escape）は null。</summary>
    private Task<string?> AskInputAsync(TaskInput input, CancellationToken ct)
    {
        if (input.Kind != TaskInputKind.PickString)
            return Task.FromResult(Dialogs.Prompt(window.Window, "タスクの入力", input.Prompt, input.Default ?? "",
                allowEmpty: true, password: input.Password));

        var answer = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var items = TaskInputs.OrderedOptions(input)
            .Select(option => new PaletteCommand(input.Prompt, option.Label, () => answer.TrySetResult(option.Value))
            {
                Badge = option.Value == input.Default ? "既定" : null,
                Detail = input.Prompt + Environment.NewLine
                    + (option.Label == option.Value ? "" : "値: " + option.Value + Environment.NewLine)
                    + "Enter で決定・Escape で取り消し（タスクは実行しません）",
            })
            .ToList();
        palette.ShowChoice(items, () => answer.TrySetResult(null));
        ct.Register(() => answer.TrySetCanceled(ct));
        return answer.Task;
    }

    /// <summary>matcher を持つタスクだけが問題を書き換える（matcher の無いタスクを走らせても、
    /// 前回の結果を「0件＝きれい」と取り違えて消さない）。両方の IDE ペインへ同じものを流す（LSP と同じ）。</summary>
    private void PublishProblems(TaskRunStep step)
    {
        if (step.Detached || step.Task.Matchers.Count == 0) return;
        PublishProblems(step.Task, step.Problems);
    }

    private void PublishProblems(WorkspaceTask task, IReadOnlyList<TaskProblem> problems)
    {
        var key = $"{task.WorkspaceFolder}|{task.Label}";
        vm.Debug.Problems.SetTaskProblems(key, problems);
        vm.TsIde.Problems.SetTaskProblems(key, problems);
    }
}
