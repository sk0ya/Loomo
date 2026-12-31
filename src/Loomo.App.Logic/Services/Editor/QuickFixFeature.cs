using System.Diagnostics;
using System.IO;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.App.Input;

namespace sk0ya.Loomo.App.Services;

/// <summary>
/// Quick Fix（§32）。言語サーバーの codeAction（quickfix）を、右クリックと電球から出して当てる。
/// </summary>
internal sealed partial class QuickFixFeature
{
    private readonly RoomTabs _tabs;
    private readonly sk0ya.Loomo.Services.Lsp.LspWorkspaceService _lspWorkspace;
    private readonly sk0ya.Loomo.Services.Lsp.LspManagementService _lspManagement;
    private readonly IRoomEditors editors;
    private readonly IRoomStatus status;

    private readonly KeybindingService _keybindings;

    public QuickFixFeature(KeybindingService keybindings, RoomTabs tabs, sk0ya.Loomo.Services.Lsp.LspWorkspaceService lspworkspace, sk0ya.Loomo.Services.Lsp.LspManagementService lspmanagement, IRoomEditors editors, IRoomStatus status)
    {
        _keybindings = keybindings;
        _tabs = tabs;
        _lspWorkspace = lspworkspace;
        _lspManagement = lspmanagement;
        this.editors = editors;
        this.status = status;
    }

    private string GestureFor(string commandId) => _keybindings.Describe(commandId) is { Length: > 0 } effective ? effective : CommandCatalog.Find(commandId)?.DefaultBinding ?? "";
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
    /// <para>候補は言語サーバーへ <c>only: ["quickfix"]</c> で問い合わせる。適用は
    /// <see cref="ApplyLspWorkspaceEdit"/> に集約されるので、編集プレビューも取り消しも同じ道を通る。</para></summary>
    /// <summary>開き直しの競合で古い応答が新しいメニューを上書きしないようにする番兵。</summary>
    private object? _quickFixMenuToken;

    private QuickFixApplicationCoordinator? _quickFixApplication;
    private QuickFixApplicationCoordinator QuickFixApplication => _quickFixApplication ??= new(
        ShowRefactorStatus,
        edit => ApplyLspWorkspaceEdit(edit.Changes, edit.DocumentVersions, edit.FileOperations,
            expectedTexts: edit.ExpectedTexts));

    /// <summary>「Quick Fix」項目。中身は<b>開いたときに</b>詰める——右クリックしただけで
    /// 言語サーバーへ問い合わせが飛ばないようにする（§32 のリファクタリングと同じ作法）。</summary>
    public MenuItem BuildQuickFixMenuItem(VimEditorControl control)
    {
        var root = new MenuItem
        {
            Header = "Quick Fix",
            InputGestureText = control.LspDocument is { IsConnected: true }
                ? GestureFor(LspEditorCommandCatalog.QuickFix)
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

        // 適用には、候補を返した言語サーバー文書の版が要る。
        if (control.LspDocument is not { IsReady: true, IsConnected: true } document
            || !string.Equals(document.Text, actionText, StringComparison.Ordinal))
            return;
        var version = document.Version;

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
                control, captured, filePath ?? "", actionText, version);
            root.Items.Add(item);
        }
    }

    /// <summary>いまの本文と同じ版の言語サーバー文書へ quickfix を問い合わせる。</summary>
    public Task<IReadOnlyList<LspCodeAction>> RequestQuickFixesAsync(VimEditorControl control, LspRange range)
        => QuickFixRequestController.RequestAsync(
            control, range, RefactoringRequestController.RequestTimeout, RefactorDebugLog.Write);

    /// <summary>候補 0 件の理由を、分かる範囲で言い分ける（言語サーバーの準備中か、本当に無いか）。</summary>
    private string DescribeNoQuickFixes(string? filePath)
        => RefactoringRequestController.IsLanguageServerReadyFor(filePath, _lspManagement, _lspWorkspace.ServerStatuses) is false
            ? "言語サーバーの準備中です（プロジェクトの読み込みが終わると使えます）"
            : "この位置に適用できる修正はありません";

    /// <summary>選ばれた修正を適用する。未解決なら <c>codeAction/resolve</c>、command 型なら
    /// <c>workspace/executeCommand</c>——どちらも編集は <see cref="ApplyLspWorkspaceEdit"/> へ落ちる。</summary>
    private Task ApplyQuickFixAsync(
        VimEditorControl control,
        LspCodeAction action,
        string documentPath,
        string documentText,
        int? languageServerVersion)
        => QuickFixApplication.ApplyAsync(
            control, action, documentPath, documentText, languageServerVersion);
}
