using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Editor.Controls;
using Editor.Core.Lsp;
using sk0ya.Loomo.App.Input;
using sk0ya.Loomo.Services.Lsp;
using sk0ya.Loomo.Services.Refactoring;

namespace sk0ya.Loomo.App.Services;

/// <summary>リファクタリング候補を遅延取得し、名前の変更と LSP 候補のメニューを表示する。</summary>
internal sealed class RefactoringMenuPresenter
{
    private readonly LspManagementService _lspManagement;
    private readonly Func<IReadOnlyList<LspServerRuntimeStatus>> _serverStatuses;
    private readonly Func<string, string> _gestureFor;
    private readonly Action<VimEditorControl> _rename;
    private readonly Func<VimEditorControl, RefactoringItem, Task> _apply;
    private object? _menuToken;

    public RefactoringMenuPresenter(
        LspManagementService lspManagement,
        Func<IReadOnlyList<LspServerRuntimeStatus>> serverStatuses,
        Func<string, string> gestureFor,
        Action<VimEditorControl> rename,
        Func<VimEditorControl, RefactoringItem, Task> apply)
    {
        _lspManagement = lspManagement;
        _serverStatuses = serverStatuses;
        _gestureFor = gestureFor;
        _rename = rename;
        _apply = apply;
    }

    public MenuItem? BuildMenuItem(VimEditorControl? control)
    {
        if (RefactorDebugLog.IsEnabled)
            RefactorDebugLog.Write(
                $"menu: file={control?.FilePath ?? "(null)"} " +
                $"lspDoc={(control?.LspDocument is null ? "null" : $"connected={control.LspDocument.IsConnected} ready={control.LspDocument.IsReady}")} " +
                $"hasSelection={control?.HasSelection} range={Describe(control?.SelectionAsLspRange())}");

        if (control?.FilePath is not { Length: > 0 } filePath)
            return null;
        if (control.LspDocument is not { IsConnected: true })
            return null;

        var root = new MenuItem { Header = "リファクタリング" };
        AutomationProperties.SetAutomationId(root, "EditorRefactoring");
        AutomationProperties.SetName(root, root.Header.ToString());
        root.Items.Add(new MenuItem { Header = "候補を取得しています…", IsEnabled = false });
        root.SubmenuOpened += (_, _) => _ = PopulateAsync(root, control);
        return root;
    }

    private async Task PopulateAsync(MenuItem root, VimEditorControl control)
    {
        var token = new object();
        _menuToken = token;

        // Selection/Caret は UI スレッド上で読み取ってから LSP へ問い合わせる。
        var filePath = control.FilePath;
        var caret = control.Caret;
        var actions = await RefactoringRequestController.RequestRefactoringsAsync(
            control.LspDocument, control.SelectionAsLspRange(), caret.Line, caret.Column);
        if (!ReferenceEquals(_menuToken, token))
            return;

        root.Items.Clear();
        root.Items.Add(BuildRenameMenuItem(control));

        var groups = RefactoringMenu.Build(actions);
        if (RefactorDebugLog.IsEnabled)
            RefactorDebugLog.Write(
                $"populate: actions={actions.Count} " +
                $"[{string.Join(" | ", actions.Select(action => $"{action.Kind ?? "-"}:{action.Title}"))}] " +
                $"menuItems={groups.Sum(group => group.Items.Count)}");

        foreach (var (_, _, items) in groups)
        {
            root.Items.Add(new Separator());
            foreach (var refactoring in items)
            {
                var item = new MenuItem
                {
                    Header = MenuHeaderText.Escape(refactoring.Title),
                    ToolTip = refactoring.ServerTitle,
                };
                AutomationProperties.SetAutomationId(item, $"EditorRefactorAction.{root.Items.Count}");
                AutomationProperties.SetName(item, item.Header.ToString());
                item.Click += (_, _) => _ = _apply(control, refactoring);
                root.Items.Add(item);
            }
        }

        if (groups.Count == 0)
        {
            root.Items.Add(new Separator());
            root.Items.Add(new MenuItem
            {
                Header = RefactoringRequestController.NoActionsMessage(
                    filePath, _lspManagement, _serverStatuses()),
                IsEnabled = false,
            });
        }
    }

    private MenuItem BuildRenameMenuItem(VimEditorControl control)
    {
        var item = new MenuItem
        {
            Header = "名前を変更…",
            InputGestureText = _gestureFor(LspEditorCommandCatalog.Rename) is { Length: > 0 } key
                ? key
                : "LSP",
            Tag = LspEditorCommandCatalog.Rename,
        };
        AutomationProperties.SetAutomationId(item, LspEditorCommandCatalog.Rename);
        AutomationProperties.SetName(item, item.Header.ToString());
        item.Click += (_, _) => _rename(control);
        return item;
    }

    private static string Describe(LspRange? range) => range is { } value
        ? $"{value.Start.Line},{value.Start.Character}-{value.End.Line},{value.End.Character}"
        : "(none)";
}
