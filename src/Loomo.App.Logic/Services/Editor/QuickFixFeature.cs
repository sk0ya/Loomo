using System.Diagnostics;
using System.IO;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.CSharp.Editor;
using sk0ya.Loomo.CSharp.Projects;

namespace sk0ya.Loomo.App.Services;

/// <summary>
/// Quick Fix（§32）。言語サーバーの codeAction（quickfix）と C# の手元の修正を、右クリックと電球から出して当てる。
/// </summary>
internal sealed partial class QuickFixFeature
{
    private readonly RoomTabs _tabs;
    private readonly sk0ya.Loomo.Services.Lsp.LspWorkspaceService _lspWorkspace;
    private readonly sk0ya.Loomo.CSharp.Projects.ISolutionModelService? _solutionModel;
    private readonly sk0ya.Loomo.Services.Lsp.LspManagementService _lspManagement;
    private readonly IRoomEditors editors;
    private readonly IRoomStatus status;

    private readonly CSharpDiagnosticsFeature CSharpDiagnostics;
    private readonly CSharpEditorCommands CSharpCommands;
    private readonly KeybindingService _keybindings;

    public QuickFixFeature(CSharpDiagnosticsFeature diagnostics, CSharpEditorCommands commands, KeybindingService keybindings, RoomTabs tabs, sk0ya.Loomo.Services.Lsp.LspWorkspaceService lspworkspace, sk0ya.Loomo.CSharp.Projects.ISolutionModelService? solutionmodel, sk0ya.Loomo.Services.Lsp.LspManagementService lspmanagement, IRoomEditors editors, IRoomStatus status)
    {
        CSharpDiagnostics = diagnostics;
        CSharpCommands = commands;
        _keybindings = keybindings;
        _tabs = tabs;
        _lspWorkspace = lspworkspace;
        _solutionModel = solutionmodel;
        _lspManagement = lspmanagement;
        this.editors = editors;
        this.status = status;
    }

    private List<EditorTab> _editorTabs => _tabs.Editors;
    private VimEditorControl? ActiveCSharpEditor(VimEditorControl? requested = null) => CSharpCommands.ActiveEditor(requested);
    private string GestureFor(string commandId) => _keybindings.Describe(commandId) is { Length: > 0 } effective ? effective : sk0ya.Loomo.CSharp.Editor.CSharpEditorMenu.GestureFor(commandId) ?? "";
    private WorkspaceEditOutcome ApplyLspWorkspaceEdit(IReadOnlyDictionary<string, IReadOnlyList<Editor.Core.Lsp.LspTextEdit>> changes, IReadOnlyDictionary<string, int?>? documentVersions, IReadOnlyList<Editor.Core.Lsp.LspFileOperation>? fileOperations, WorkspaceEditCurrentDocument? currentDocument = null, IReadOnlyDictionary<string, string>? expectedTexts = null) => editors.ApplyWorkspaceEdit(changes, documentVersions, fileOperations, currentDocument, expectedTexts);
    private void ShowRefactorStatus(string message) => status.Show(message);

    /// <summary>エディタ右クリックの「Quick Fix」。
    ///
    /// <para>ライブラリのネイティブ項目（「この位置で使える修正」）と置き換わる項目
    /// （<c>ShellWindow.EditorNativeMenu</c>）。ネイティブ側は候補を<b>キャンバスに描くポップアップ</b>で
    /// 見せるので、j/k と Enter でしか選べない——右クリックから入ったのにマウスでは 1 件も適用できず、
    /// 「押しても何も起きない」ように見えていた。ここではリファクタリング（設計書 §32）と同じく
    /// <b>サブメニューに候補を並べ、クリックで適用する</b>。</para>
    ///
    /// <para>候補は診断を返した言語サーバーへ <c>only: ["quickfix"]</c> で先に問い合わせ、
    /// 無い場合だけホスト（Roslyn／StyleCop の <see cref="CSharpEditorQuickFixCoordinator"/>）へフォールバックする。
    /// 適用は
    /// <see cref="ApplyLspWorkspaceEdit"/> に集約されるので、編集プレビューも取り消しも同じ道を通る。</para></summary>
    /// <summary>開き直しの競合で古い応答が新しいメニューを上書きしないようにする番兵。</summary>
    private object? _quickFixMenuToken;

    private QuickFixApplicationCoordinator? _quickFixApplication;
    private QuickFixApplicationCoordinator QuickFixApplication => _quickFixApplication ??= new(
        ShowRefactorStatus,
        edit => ApplyLspWorkspaceEdit(edit.Changes, edit.DocumentVersions, edit.FileOperations,
            expectedTexts: edit.ExpectedTexts));

    /// <summary>「Quick Fix」項目。中身は<b>開いたときに</b>詰める——右クリックしただけで
    /// Roslyn や言語サーバーへ問い合わせが飛ばないようにする（§32 のリファクタリングと同じ作法）。</summary>
    public MenuItem BuildQuickFixMenuItem(VimEditorControl control)
    {
        var root = new MenuItem
        {
            Header = "Quick Fix",
            // キー表記は .cs のときだけ出す。Alt+Enter は C# 専用の結線なので、
            // 他言語で見せると押せないキーを案内することになる。
            InputGestureText = ActiveCSharpEditor(control) is not null
                ? GestureFor(CSharpEditorCommandCatalog.QuickFix)
                : "",
        };
        System.Windows.Automation.AutomationProperties.SetAutomationId(root, "EditorQuickFix");
        System.Windows.Automation.AutomationProperties.SetName(root, "Quick Fix");
        root.Items.Add(new MenuItem { Header = "候補を取得しています…", IsEnabled = false });
        root.SubmenuOpened += (_, _) => _ = PopulateQuickFixMenuAsync(root, control);
        return root;
    }

    /// <summary>サブメニューが開かれた時点で候補を取り直す（キャレットや選択が動けば候補も変わる）。</summary>
    private async Task PopulateQuickFixMenuAsync(MenuItem root, VimEditorControl control)
    {
        var token = new object();
        _quickFixMenuToken = token;

        var filePath = control.FilePath;
        var range = control.SelectionAsLspRange() ?? new LspRange(
            new LspPosition(control.Caret.Line, control.Caret.Column),
            new LspPosition(control.Caret.Line, control.Caret.Column));
        var clock = Stopwatch.StartNew();
        var actions = await RequestQuickFixesAsync(control, range);
        var actionText = control.Text;
        RefactorDebugLog.Write(
            $"quickfix menu populated file={filePath ?? "(unknown)"} elapsed={clock.ElapsedMilliseconds}ms actions={actions.Count}");
        if (!ReferenceEquals(_quickFixMenuToken, token)) return;

        root.Items.Clear();
        if (actions.Count == 0)
        {
            root.Items.Add(new MenuItem { Header = DescribeNoQuickFixes(filePath), IsEnabled = false });
            return;
        }

        if (QuickFixActionSnapshotResolver.Resolve(
                control, filePath, actionText, CSharpDiagnostics.GetDiagnosticSession) is not { } snapshot)
            return;

        foreach (var action in actions)
        {
            var item = new MenuItem
            {
                Header = MenuHeaderText.Escape(action.Title),
                ToolTip = action.DisabledReason ?? action.Title,
                IsEnabled = action.DisabledReason is null,
            };
            System.Windows.Automation.AutomationProperties.SetAutomationId(
                item, $"EditorQuickFixAction.{root.Items.Count}");
            System.Windows.Automation.AutomationProperties.SetName(item, action.Title);
            var captured = action;
            item.Click += (_, _) => _ = ApplyQuickFixAsync(
                control, captured, snapshot.DiagnosticSession, snapshot.DocumentVersion,
                snapshot.DiagnosticSnapshotId, filePath ?? "", actionText, snapshot.LanguageServerVersion);
            root.Items.Add(item);
        }
    }

    /// <summary>Editor から来たホスト Code Action の要求が、quickfix だけを求めるもの（Alt+Enter・電球）か。
    /// Code Action 全般（only なし）と Fix all（source.fixAll）は Editor が LSP を先に訊いてから来るので含めない。</summary>
    public static bool IsQuickFixOnlyRequest(IReadOnlyList<string>? only)
        => only is { Count: > 0 } && only.All(kind => LspCodeActionKinds.Matches(kind, LspCodeActionKinds.QuickFix));

    /// <summary>Alt+Enter と同じ診断スナップショットを使い、文書版が一致する候補だけ返す。
    /// <paramref name="askLspWithoutSnapshot"/>：Editor 経由（Alt+Enter・電球）は Editor が LSP を投げ直さないので、
    /// スナップショットが揃っていなくても一度は LSP へ訊く。</summary>
    public Task<IReadOnlyList<LspCodeAction>> RequestQuickFixesAsync(
        VimEditorControl control, LspRange range, bool askLspWithoutSnapshot = false)
        => QuickFixRequestController.RequestAsync(
            control, range, RefactoringRequestController.RequestTimeout,
            CSharpDiagnostics.EnsureCSharpDiagnosticAnalysisScheduled,
            CSharpDiagnostics.QuickFixCoordinator.RequestAsync,
            RefactorDebugLog.Write,
            askLspWithoutSnapshot);

    /// <summary>候補 0 件の理由を、分かる範囲で言い分ける。C# の修正は<b>ソリューションの読み込み</b>が
    /// 終わるまで必ず 0 件になるので、そこで「ありません」と言い切ると嘘になる。</summary>
    private string DescribeNoQuickFixes(string? filePath)
        => QuickFixEmptyStatePresenter.Describe(
            filePath, _editorTabs, CSharpDiagnostics.Sessions, _solutionModel?.Current,
            _lspManagement, _lspWorkspace.ServerStatuses);

    /// <summary>選ばれた修正を適用する。未解決なら <c>codeAction/resolve</c>、command 型なら
    /// <c>workspace/executeCommand</c>——どちらも編集は <see cref="ApplyLspWorkspaceEdit"/> へ落ちる。</summary>
    private Task ApplyQuickFixAsync(
        VimEditorControl control,
        LspCodeAction action,
        EditorDiagnosticSession? diagnosticSession,
        int documentVersion,
        long diagnosticSnapshotId,
        string documentPath,
        string documentText,
        int? languageServerVersion)
        => QuickFixApplication.ApplyAsync(
            control, action, diagnosticSession, documentVersion, diagnosticSnapshotId,
            documentPath, documentText, languageServerVersion);
}
