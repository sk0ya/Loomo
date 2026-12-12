using System.IO;
using sk0ya.Loomo.App.ViewModels;

namespace sk0ya.Loomo.App.Services;

/// <summary>
/// 「問題」（§30・§31.17）。LSP の診断とタスクの結果を問題の集計へ流し、エディタの印とそろえる。
/// </summary>
internal sealed partial class ProblemsFeature
{
    private readonly RoomTabs _tabs;
    private readonly ShellViewModel _vm;
    private readonly IWorkspaceService _workspace;
    private readonly sk0ya.Loomo.Services.Lsp.LspWorkspaceService _lspWorkspace;
    private readonly IRoomEditors editors;
    private readonly IRoomStatus status;
    private readonly IRoomWindow window;

    private readonly WorkspaceTasksFeature tasks;

    public ProblemsFeature(WorkspaceTasksFeature tasks, RoomTabs tabs, ShellViewModel vm, IWorkspaceService workspace, sk0ya.Loomo.Services.Lsp.LspWorkspaceService lspworkspace, IRoomEditors editors, IRoomStatus status, IRoomWindow window)
    {
        this.tasks = tasks;
        _tabs = tabs;
        _vm = vm;
        _workspace = workspace;
        _lspWorkspace = lspworkspace;
        this.editors = editors;
        this.status = status;
        this.window = window;
    }

    private System.Windows.Threading.Dispatcher Dispatcher => window.Window.Dispatcher;
    private EditorTab? _activeEditorTab => _tabs.ActiveEditor;
    private Task OpenPathInEditorAsync(string path, int line, int column, bool alignTop = false) => editors.OpenAtAsync(path, line, column, alignTop);
    private void ShowRefactorStatus(string message) => status.Show(message);

    /// <summary>問題の集計（<see cref="ViewModels.ProblemsViewModel"/>）とエディタの橋渡し。中身は集計側で完結しており、
    /// ここは開く・クイックフィックス・抜粋の依頼と、エディタの印の付け直しを配線する。</summary>
    public void InitializeProblemsWiring()
    {
        _vm.Problems.OpenRequested += OnProblemOpenRequested;
        _vm.Problems.QuickFixRequested += OnProblemQuickFixRequested;
        _vm.Problems.ExcerptRequested += OnProblemExcerptRequested;
        _lspWorkspace.DiagnosticsPublished += OnLspDiagnosticsPublished;
        _workspace.FoldersChanged += OnProblemWorkspaceFoldersChanged;
        _vm.Problems.Changed += ScheduleProblemMarks;
        // コミットの前に、そのファイルのエラーを確かめる（§24.34）。押した時点の数で見る（印の更新を待たない）。
        _vm.GitPanel.ProblemLookup = path => CurrentProblemCounts().For(path);
        // パッチを当てる前の確認（§24.38.1）。
        _vm.GitPanel.ConfirmPatch = (title, message) =>
            Dialogs.Message(window.Window, message, title, MessageBoxButton.OKCancel, MessageBoxImage.Question) == MessageBoxResult.OK;
    }

    private bool _problemMarksPending;

    /// <summary>いまの問題の数（§24.33）。コミット前の確認（§24.34）も引く。</summary>
    private ProblemFileCounts CurrentProblemCounts()
        => ProblemFileCounts.From(_vm.Problems.AllProblems());

    /// <summary>ツリーとタブの問題の印を付け直す（§24.33）。診断はキー入力ごとに届くので、続けて来た分は
    /// 1 回にまとめ、入力と描画より後（Background）で数える。</summary>
    private void ScheduleProblemMarks()
    {
        if (_problemMarksPending) return;
        _problemMarksPending = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => {
            _problemMarksPending = false;
            var counts = CurrentProblemCounts();
            _vm.FolderTree.ApplyProblemCounts(counts);
            _vm.Tabs.ApplyProblemCounts(counts);
        }));
    }

    public void OnLspDiagnosticsPublished(string uri, IReadOnlyList<Editor.Core.Lsp.LspDiagnostic> diagnostics)
        => Dispatcher.BeginInvoke(new Action(() => PublishLspDiagnosticsToProblems(uri, diagnostics)));

    private void PublishLspDiagnosticsToProblems(
        string uri, IReadOnlyList<Editor.Core.Lsp.LspDiagnostic> diagnostics)
    {
        _vm.Problems.SetLspDiagnostics(uri, diagnostics);
    }

    public void OnProblemWorkspaceFoldersChanged(object? sender, EventArgs e)
        => Dispatcher.BeginInvoke(new Action(() => {
            _vm.Problems.ClearLspDiagnostics();
            // タスクの結果（§31.17）は前のワークスペースのファイルを指しているので捨てる。走り続けている watch の
            // 出力も前のワークスペースのものなので、追うのをやめる（コマンドそのものは人間の端末に残す）。
            tasks.ForgetWorkspace();
        }));

    private async void OnProblemOpenRequested(ProblemItemViewModel item)
    {
        await OpenPathInEditorAsync(item.FilePath, item.Line1, item.Column1);
        SelectProblemRange(item);
    }

    private async void OnProblemQuickFixRequested(ProblemItemViewModel item)
    {
        await OpenPathInEditorAsync(item.FilePath, item.Line1, item.Column1);
        SelectProblemRange(item);
        if (_activeEditorTab is { IsRealized: true } tab &&
            string.Equals(tab.Control.FilePath, item.FilePath, StringComparison.OrdinalIgnoreCase))
            tab.Control.ExecuteCommand("QuickFix");
    }

    /// <summary>問題一覧から抜粋タブ（§35.3）を開く。どの行を流すか（表示中・同じコード・1ファイル）は
    /// <see cref="ProblemExcerpts"/> が決めており、ここは開くだけ。</summary>
    private void OnProblemExcerptRequested(ProblemExcerptPlan plan)
    {
        if (plan.Requests.Count == 0)
        {
            ShowRefactorStatus(plan.OutsideCount > 0
                ? $"抜粋にできる問題がありません（ワークスペースの外の {plan.OutsideCount} 件は抜粋にしません）。"
                : "抜粋にできる問題がありません。");
            return;
        }
        editors.OpenExcerpts(plan.Title, plan.Requests,
            plan.OutsideCount > 0 ? $"ワークスペースの外の {plan.OutsideCount} 件は除きました。" : null);
    }

    private void SelectProblemRange(ProblemItemViewModel item)
    {
        if (_activeEditorTab is not { IsRealized: true } tab ||
            !string.Equals(tab.Control.FilePath, item.FilePath, StringComparison.OrdinalIgnoreCase)) return;
        tab.Control.SelectRange(item.Line1 - 1, item.Column1 - 1,
            item.EndLine1 - 1, item.EndColumn1 - 1);
    }
}
