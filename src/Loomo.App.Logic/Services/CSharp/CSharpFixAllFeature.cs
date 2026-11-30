using Editor.Controls;
using System.IO;
using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.CSharp.Projects;
using sk0ya.Loomo.CSharp.Refactoring;
using sk0ya.Loomo.Services.Lsp;

namespace sk0ya.Loomo.App.Services;

/// <summary>
/// C# の「すべてを修正」（同じ診断をファイル・プロジェクト・ソリューションの全箇所でまとめて直す）。
/// </summary>
internal sealed partial class CSharpFixAllFeature
{
    private readonly RoomTabs _tabs;
    private readonly sk0ya.Loomo.Services.Lsp.LspWorkspaceService _lspWorkspace;
    private readonly sk0ya.Loomo.CSharp.Projects.ISolutionModelService? _solutionModel;
    private readonly IRoomEditors editors;
    private readonly IRoomStatus status;

    private readonly CSharpBulkCleanupFeature bulkCleanup;

    public CSharpFixAllFeature(CSharpBulkCleanupFeature bulkCleanup, RoomTabs tabs, sk0ya.Loomo.Services.Lsp.LspWorkspaceService lspworkspace, sk0ya.Loomo.CSharp.Projects.ISolutionModelService? solutionmodel, IRoomEditors editors, IRoomStatus status)
    {
        this.bulkCleanup = bulkCleanup;
        _tabs = tabs;
        _lspWorkspace = lspworkspace;
        _solutionModel = solutionmodel;
        this.editors = editors;
        this.status = status;
    }

    private List<EditorTab> _editorTabs => _tabs.Editors;
    private WorkspaceEditOutcome ApplyLspWorkspaceEdit(IReadOnlyDictionary<string, IReadOnlyList<Editor.Core.Lsp.LspTextEdit>> changes, IReadOnlyDictionary<string, int?>? documentVersions, IReadOnlyList<Editor.Core.Lsp.LspFileOperation>? fileOperations, WorkspaceEditCurrentDocument? currentDocument = null, IReadOnlyDictionary<string, string>? expectedTexts = null) => editors.ApplyWorkspaceEdit(changes, documentVersions, fileOperations, currentDocument, expectedTexts);
    private void ShowRefactorStatus(string message) => status.Show(message);

    /// <summary>C# の project／solution 範囲 Fix all。文書単位のUIはEditor側に置き、
    /// C#プロジェクトの列挙とLSPセッション共有はLoomo側で行う。</summary>
    /// <summary>「C#」サブメニューの末尾に、ファイルより広い範囲のまとめて修正を足す。
    /// ファイル単位（<c>gA</c>）はエディタのネイティブ項目が持つので、ここは
    /// プロジェクト／ソリューションだけ。文言もネイティブ側と同じ「〜をまとめて修正」で揃える。</summary>
    public void AddCSharpFixAllMenuItems(System.Windows.Controls.MenuItem root, string filePath)
    {
        if (_solutionModel?.Current is not { State: ProjectLoadState.Ready } model ||
            model.ProjectForFile(filePath) is not { State: ProjectLoadState.Ready } project)
            return;

        if (root.Items.Count > 0)
            root.Items.Add(new System.Windows.Controls.Separator());
        AddScopeItem(root, "プロジェクト全体をまとめて修正", project.FullPath, CSharpFixAllScope.Project);
        if (model.Projects.Count > 1)
            AddScopeItem(root, "ソリューション全体をまとめて修正", project.FullPath, CSharpFixAllScope.Solution);
        AddCleanupScopeItem(root, "プロジェクト全体にコードスタイルを適用", project.FullPath, CSharpFixAllScope.Project);
        if (model.Projects.Count > 1)
            AddCleanupScopeItem(root, "ソリューション全体にコードスタイルを適用", project.FullPath, CSharpFixAllScope.Solution);
    }

    private void AddCleanupScopeItem(System.Windows.Controls.MenuItem root, string title,
        string projectPath, CSharpFixAllScope scope)
    {
        var item = new System.Windows.Controls.MenuItem { Header = title };
        System.Windows.Automation.AutomationProperties.SetAutomationId(item, $"CSharpCleanup.{scope}");
        System.Windows.Automation.AutomationProperties.SetName(item, title);
        item.Click += (_, _) => _ = bulkCleanup.RunCSharpBulkCleanupAsync(Path.GetFullPath(projectPath), scope);
        root.Items.Add(item);
    }

    private void AddScopeItem(System.Windows.Controls.MenuItem root, string title,
        string projectPath, CSharpFixAllScope scope)
    {
        var item = new System.Windows.Controls.MenuItem { Header = title };
        System.Windows.Automation.AutomationProperties.SetAutomationId(
            item, $"CSharpFixAll.{scope}");
        System.Windows.Automation.AutomationProperties.SetName(item, title);
        item.Click += (_, _) => _ = RunCSharpFixAllAsync(projectPath, scope);
        root.Items.Add(item);
    }

    public async Task RunCSharpFixAllAsync(string projectPath, CSharpFixAllScope scope)
    {
        var model = _solutionModel?.Current;
        if (model is null)
        {
            ShowRefactorStatus("C#プロジェクトがまだ読み込まれていません。");
            return;
        }

        var plan = CSharpFixAllPlanner.Create(model, projectPath, scope);
        if (!plan.IsValid)
        {
            ShowRefactorStatus(plan.Error ?? "Fix Allの対象を決められません。");
            return;
        }

        var files = plan.Files;

        ShowRefactorStatus(scope == CSharpFixAllScope.Solution
            ? $"Fix all (solution): {files.Count} ファイルを解析中…"
            : $"Fix all (project): {files.Count} ファイルを解析中…");
        try
        {
            var openTexts = _editorTabs.Where(tab => tab.IsRealized && tab.Control.FilePath is not null)
                .Select(tab => (Path: Path.GetFullPath(tab.Control.FilePath!), Text: tab.Control.Text))
                .Where(item => files.Contains(item.Path, StringComparer.OrdinalIgnoreCase))
                .GroupBy(item => item.Path, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(group => group.Key, group => group.First().Text, StringComparer.OrdinalIgnoreCase);
            var result = await CSharpFixAllLspRequestController.ExecuteAsync(
                model, plan, openTexts, TimeSpan.FromSeconds(15),
                (paths, texts, token) => _lspWorkspace.RequestSourceFixAllAsync(paths, texts, token));
            if (result.Error is { Length: > 0 } resultError)
            {
                ShowRefactorStatus($"Fix allを統合できませんでした: {resultError}");
                return;
            }
            if (result.Edit is null)
            {
                ShowRefactorStatus(
                    $"Fix all: 候補がありません（{result.DocumentsScanned} ファイルを確認）。");
                return;
            }

            var outcome = ApplyLspWorkspaceEdit(
                result.Edit.Changes, result.Edit.DocumentVersions, result.Edit.FileOperations,
                expectedTexts: result.Edit.ExpectedTexts);
            ShowRefactorStatus(DescribeFixAll(
                outcome, $"Fix all: {result.ActionsFound} 件の修正を適用しました。"));
        }
        catch (OperationCanceledException)
        {
            ShowRefactorStatus("Fix allをキャンセルしました。");
        }
        catch (Exception ex)
        {
            ShowRefactorStatus($"Fix allを適用できませんでした: {ex.Message}");
        }
    }

    /// <summary>Fix all の結果文。</summary>
    private static string DescribeFixAll(sk0ya.Loomo.App.Services.WorkspaceEditOutcome outcome, string applied) =>
        outcome.Error is { } error ? $"Fix allを適用できませんでした: {error}"
        : applied;
}
