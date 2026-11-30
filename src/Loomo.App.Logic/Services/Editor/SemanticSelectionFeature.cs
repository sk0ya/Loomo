using System.IO;
using sk0ya.Loomo.App.ViewModels;

namespace sk0ya.Loomo.App.Services;

/// <summary>
/// 意味の単位で選択を広げる・狭める（構文木のノード単位・§35.1）。
/// </summary>
internal sealed partial class SemanticSelectionFeature
{
    private readonly RoomTabs _tabs;
    private readonly KeybindingService _keybindings;
    private readonly IRoomEditorViews editors;
    private readonly IRoomPanes panes;
    private readonly IRoomStatus status;

    public SemanticSelectionFeature(RoomTabs tabs, KeybindingService keybindings, IRoomEditorViews editors, IRoomPanes panes, IRoomStatus status)
    {
        _tabs = tabs;
        _keybindings = keybindings;
        this.editors = editors;
        this.panes = panes;
        this.status = status;
    }

    private List<EditorTab> _editorTabs => _tabs.Editors;
    private EditorTab? _activeEditorTab => _tabs.ActiveEditor;
    private PaneSplitView? _editorViews => editors.Views;
    private PaneKind? FocusedPane => panes.Focused;

    /// <summary>意味的な選択のWPF入口。選択範囲の連鎖と拡大・縮小はServices側へ委譲する。</summary>
    private readonly SemanticSelectionController _semanticSelection = new();

    public void ExpandSemanticSelection() => _ = RunSemanticSelectionAsync(expand: true);
    public void ShrinkSemanticSelection() => _ = RunSemanticSelectionAsync(expand: false);

    private Task RunSemanticSelectionAsync(bool expand)
        => _semanticSelection.RunAsync(
            expand, () => editors.FocusedControl,
            message => status.Show(message));

    /// <summary>右クリックメニューへ拡大／縮小を足す。「縮小」は戻れる段があるときだけ出す。</summary>
    public void AddSemanticSelectionMenuItems(ContextMenu menu, VimEditorControl? control)
    {
        if (control?.LspDocument is not { IsReady: true, ServerSupportsSelectionRange: true } document) return;

        var canShrink = _semanticSelection.CanShrink(control, document);
        var expand = new MenuItem
        {
            Header = "選択を意味的に広げる",
            InputGestureText = _keybindings.Describe("editor.selection.expand"),
        };
        expand.Click += (_, _) => _ = RunSemanticSelectionAsync(expand: true);
        menu.Items.Add(expand);

        if (!canShrink) return;
        var shrink = new MenuItem
        {
            Header = "選択を1段戻す",
            InputGestureText = _keybindings.Describe("editor.selection.shrink"),
        };
        shrink.Click += (_, _) => _ = RunSemanticSelectionAsync(expand: false);
        menu.Items.Add(shrink);
    }
}
