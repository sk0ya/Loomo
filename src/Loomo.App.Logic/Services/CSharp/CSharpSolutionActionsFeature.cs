using System.IO;
using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.CSharp.Debug;
using sk0ya.Loomo.CSharp.Projects;
using sk0ya.Loomo.CSharp.Refactoring;
using sk0ya.Loomo.CSharp.Testing;

namespace sk0ya.Loomo.App.Services;

/// <summary>
/// ソリューション エクスプローラーの操作（ビルド・実行・テスト・プロジェクトの追加と参照）を部屋へつなぐ。
/// </summary>
internal sealed partial class CSharpSolutionActionsFeature
{
    private readonly ShellViewModel _vm;
    private readonly TerminalService _terminal;
    private readonly sk0ya.Loomo.CSharp.Projects.ISolutionModelService? _solutionModel;
    private readonly IRoomStatus status;

    private readonly CSharpBulkCleanupFeature bulkCleanup;
    private readonly CSharpFixAllFeature fixAll;

    public CSharpSolutionActionsFeature(CSharpBulkCleanupFeature bulkCleanup, CSharpFixAllFeature fixAll, ShellViewModel vm, TerminalService terminal, sk0ya.Loomo.CSharp.Projects.ISolutionModelService? solutionmodel, IRoomStatus status)
    {
        this.bulkCleanup = bulkCleanup;
        this.fixAll = fixAll;
        _vm = vm;
        _terminal = terminal;
        _solutionModel = solutionmodel;
        this.status = status;
    }

    private void ShowRefactorStatus(string message) => status.Show(message);

    /// <summary>Solution ExplorerのBuild／Test。対象は選択ノードのsln／csproj、出力は可視ターミナルへ流し、
    /// 同じ全文をProblemsのBuild診断へ渡す。デバッグ起動とは別タスクとして扱う。</summary>
    public async void OnCSharpSolutionActionRequested(
        object? sender,
        CSharpSolutionActionEventArgs e)
    {
        if (e.Node.FullPath is not { Length: > 0 } target)
            return;
        if (_terminal.IsExecuting || _vm.Debug.IsTaskRunning)
        {
            ShowRefactorStatus("別のBuild／Testが実行中です。");
            return;
        }

        target = Path.GetFullPath(target);

        if (e.Action is CSharpSolutionAction.CleanupProject or CSharpSolutionAction.CleanupSolution)
        {
            await bulkCleanup.RunCSharpBulkCleanupAsync(target,
                e.Action == CSharpSolutionAction.CleanupProject
                    ? CSharpFixAllScope.Project : CSharpFixAllScope.Solution);
            return;
        }

        if (e.Action is CSharpSolutionAction.FixAllProject or CSharpSolutionAction.FixAllSolution)
        {
            var model = _solutionModel?.Current;
            var project = e.Action == CSharpSolutionAction.FixAllProject
                ? model?.Projects.FirstOrDefault(candidate =>
                    string.Equals(Path.GetFullPath(candidate.FullPath), target,
                        StringComparison.OrdinalIgnoreCase))
                : model?.Projects.FirstOrDefault(candidate => candidate.State == ProjectLoadState.Ready);
            if (project is null)
            {
                ShowRefactorStatus("Fix all対象のC#プロジェクトが見つかりません。");
                return;
            }

            await fixAll.RunCSharpFixAllAsync(project.FullPath,
                e.Action == CSharpSolutionAction.FixAllProject
                    ? CSharpFixAllScope.Project : CSharpFixAllScope.Solution);
            return;
        }

        if (!File.Exists(target))
        {
            ShowRefactorStatus($"対象が見つかりません: {target}");
            return;
        }

        if (e.Action == CSharpSolutionAction.DebugTests)
        {
            await _vm.Debug.Tests.DebugProjectTestsAsync(
                target, e.Node.Kind == CSharpSolutionNodeKind.Solution);
            return;
        }

        await RunTargetAsync(target, e.Action, e.Node.Kind == CSharpSolutionNodeKind.Project, e.Node.CanRunTests);
    }

    /// <summary>フォルダーツリーの「C# プロジェクト（名前）」「F# プロジェクト（名前）」から。
    /// ソリューション エクスプローラーのプロジェクト行と同じ経路で実行する。</summary>
    public async Task OnFolderTreeProjectActionRequested(DotNetProjectActionRequest request)
    {
        if (_terminal.IsExecuting || _vm.Debug.IsTaskRunning)
        {
            ShowRefactorStatus("別のBuild／Testが実行中です。");
            return;
        }
        var target = Path.GetFullPath(request.ProjectPath);
        if (!File.Exists(target))
        {
            ShowRefactorStatus($"対象が見つかりません: {target}");
            return;
        }
        var action = request.Action switch
        {
            DotNetProjectAction.Test => CSharpSolutionAction.Test,
            DotNetProjectAction.Run => CSharpSolutionAction.Run,
            DotNetProjectAction.Debug => CSharpSolutionAction.Debug,
            _ => CSharpSolutionAction.Build,
        };
        try
        {
            await RunTargetAsync(target, action, isProject: true, request.IsTestProject);
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or InvalidOperationException or UnauthorizedAccessException)
        {
            // メニューの1項目の失敗で部屋ごと落とさない。何が起きたかはステータスに出す。
            ShowRefactorStatus($"{Path.GetFileName(target)} を操作できませんでした: {ex.Message}");
        }
    }

    /// <summary>ビルド／テスト／実行／デバッグの共通部。<paramref name="target"/> は実在する .sln／プロジェクトファイル。</summary>
    private async Task RunTargetAsync(string target, CSharpSolutionAction action, bool isProject, bool isTestProject)
    {
        if (action == CSharpSolutionAction.Run)
        {
            // Solution ExplorerのRunもDebugペインと同じ起動プロジェクト文脈を使う。
            // 既に選択中のプロジェクトなら、ユーザーが選んだlaunchSettingsプロファイルを保持できる。
            // 一覧の先頭の「自動検出」は FullPath が空（GetFullPath に渡すと例外で落ちる）。対象が一覧に無い
            // とき（フォルダーツリーから頼んだソリューション外のプロジェクト等）は最後まで見るので必ず除く。
            var selected = _vm.Debug.Profiles.AvailableProjects.FirstOrDefault(project =>
                !string.IsNullOrEmpty(project.FullPath)
                && string.Equals(Path.GetFullPath(project.FullPath), target,
                    StringComparison.OrdinalIgnoreCase));
            if (selected is not null)
                _vm.Debug.Profiles.SelectedProject = selected;
        }

        if (action == CSharpSolutionAction.Debug)
        {
            var project = new DebugProjectDiscovery.ProjectEntry(
                Path.GetFileNameWithoutExtension(target), target, Path.GetFileName(target),
                isTestProject);
            if (_vm.Debug.Launch.RunProjectCommand.CanExecute(project))
                await _vm.Debug.Launch.RunProjectCommand.ExecuteAsync(project);
            else
                ShowRefactorStatus("デバッグを開始できません。");
            return;
        }

        var tfm = isProject
            ? CSharpSolutionExplorerPolicy.SelectedTargetFrameworkFor(_solutionModel?.Current, target)
            : null;
        await ExecuteCSharpTargetAsync(target, action, tfm);
    }

    /// <summary>C# 対象（.sln／.csproj）のビルド／テスト／実行そのもの。出力は可視ターミナルへ流し、
    /// 同じ全文を Problems のビルド診断へ渡す。Solution Explorer とタイトルバーのデバッグメニュー
    /// （<see cref="DebugSwitcherView"/> の ▶）が<b>同じ</b>ここを通る——実行の仕方が2通りに分かれると、
    /// launchSettings／IIS Express／TFM の扱いが片方だけ直る。</summary>
    public async Task ExecuteCSharpTargetAsync(string target, CSharpSolutionAction action, string? tfm)
    {
        var configuration = _solutionModel?.Current.ConfigurationForTarget(target) ?? "Debug";
        var launchProfile = action == CSharpSolutionAction.Run
            ? _vm.Debug.Profiles.SelectedRunLaunchProfileFor(target)
            : null;
        var actionName = action switch
        {
            CSharpSolutionAction.Test => "テスト",
            CSharpSolutionAction.Run => "実行",
            _ => "ビルド",
        };
        // IDE ペインのヘッダーと Solution Explorer の見出しは同じ文言を出す。片方だけ
        // 更新し忘れると「テスト中…」のまま止まって見えるので、必ず両方をここから書く。
        void SetStatus(string message)
        {
            _vm.Debug.StatusMessage = message;
            if (_vm.CSharpSolutionExplorer is { } target)
                target.ExecutionStatusText = message;
        }

        _vm.Debug.RequestOutput();
        _vm.Debug.IsTaskRunning = true;
        SetStatus(action == CSharpSolutionAction.Test
            ? "テスト中…" : action == CSharpSolutionAction.Run ? "実行中…" : "ビルド中…");
        CSharpTestExecutionResult? testExecution = null;
        try
        {
            var execution = await CSharpTargetExecutionCoordinator.ExecuteAsync(
                _terminal, target, action, configuration, tfm, launchProfile);
            testExecution = execution.TestExecution;
            if (execution.Error is { } executionError)
            {
                SetStatus($"{actionName}失敗");
                ShowRefactorStatus(executionError);
                return;
            }
            var result = execution.Command;
            if (result is null)
                throw new InvalidOperationException("実行結果がありません。");
            if (testExecution is not null)
                _vm.Debug.Tests.ApplyExternalExecutionResult(testExecution);

            _vm.Debug.WriteConsole(result.Output);
            _vm.Debug.ReportBuildOutput(result.Output, Path.GetDirectoryName(target));
            SetStatus(result.Success
                ? $"{actionName}成功"
                : $"{actionName}失敗（{result.ExitCode}）");
            ShowRefactorStatus(result.Success
                ? $"{actionName}が完了しました: {Path.GetFileName(target)}"
                : $"{actionName}に失敗しました: {Path.GetFileName(target)}");
        }
        catch (Exception ex)
        {
            SetStatus($"{actionName}失敗");
            ShowRefactorStatus($"{actionName}を実行できませんでした: {ex.Message}");
        }
        finally
        {
            if (testExecution is not null)
                CSharpTestExecutionService.CleanupResults(testExecution);
            _vm.Debug.IsTaskRunning = false;
        }
    }
}
