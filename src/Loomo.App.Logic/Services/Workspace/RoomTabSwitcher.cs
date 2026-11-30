using sk0ya.Loomo.App.ViewModels;

namespace sk0ya.Loomo.App.Services;

/// <summary>
/// 部屋のタブを最近使った順に巡る（Ctrl+Tab・§24.65）。エディタ・ターミナル・ブラウザを区別せずに 1 本に並べ、コマンドパレットに出す
/// （ファイルのタブは右の欄に中身が出る）。Ctrl を押したまま Tab で進み（Shift で戻る）、Ctrl を離したところでそのタブへ移る。Esc でやめる。
/// パレットの中で打てば絞り込める——そのときは Enter で決める。
/// </summary>
/// <param name="openEntry">TABS で選んだときと同じ経路でそのタブを出す（ペインを出す・エディタは EditorSupport の都合を見る）。</param>
internal sealed class RoomTabSwitcher(
    RoomTabs tabs,
    TabsViewModel sidebar,
    IWorkspaceService workspace,
    CommandPaletteController palette,
    Action<TabEntryViewModel> openEntry,
    IRoomPanes panes)
{
    private readonly RoomTabMru _mru = new();

    /// <summary>いまパレットに出している巡回の一覧。パレットが別の一覧に替わったら、Ctrl を離しても何もしない。</summary>
    private IReadOnlyList<PaletteCommand>? _items;

    /// <summary>修飾キーを押したまま開いた（離したら決める）。修飾キーの無いキーへ割り当て直したなら Enter で決める。</summary>
    private bool _holding;

    private bool IsShown => palette.IsShowing(_items);

    /// <summary>そのタブを使った（並びの先頭へ）。</summary>
    public void Touch(TabEntryKind kind, Guid id) => _mru.Touch(new RoomTabRef(kind, id));

    /// <summary>焦点がタブを持つペインへ入った＝そのペインの今のタブを使った。</summary>
    public void TouchForPane(PaneKind pane)
    {
        switch (pane)
        {
            case PaneKind.Terminal when tabs.ActiveTerminal is { } terminal:
                Touch(TabEntryKind.Terminal, terminal.Id);
                break;
            case PaneKind.Editor when tabs.ActiveEditor is { } editor:
                Touch(TabEntryKind.Editor, editor.Id);
                break;
            case PaneKind.Browser when tabs.ActiveBrowser is { } browser:
                Touch(TabEntryKind.Browser, browser.Id);
                break;
        }
    }

    /// <summary>巡回を開く。開いている最中なら選択を 1 つ動かす。1 行目は今のタブなので、開いたときは 2 行目（直前のタブ）を選ぶ。</summary>
    public void Cycle(int direction)
    {
        if (IsShown)
        {
            palette.MoveSelection(direction);
            return;
        }
        var items = BuildItems();
        if (items.Count == 0)
            return;
        _items = items;
        _holding = (Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Windows)) != 0;
        palette.Open(PaletteMode.Command, items);
        if (items.Count > 1)
            palette.MoveSelection(direction);
    }

    /// <summary>修飾キーを全部離したら、選んでいるタブへ移る。扱ったら true。</summary>
    public bool OnKeyUp(KeyEventArgs e)
    {
        if (!_holding)
            return false;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key is not (Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin))
            return false;
        if ((Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Windows)) != 0)
            return false;
        _holding = false;
        if (!IsShown)
            return false;
        palette.ExecuteSelection();
        return true;
    }

    private IReadOnlyList<PaletteCommand> BuildItems()
    {
        var live = new List<(RoomTabRef Ref, DateTime Seen, PaletteCommand Item)>();
        foreach (var tab in tabs.Terminals)
            if (sidebar.TerminalTabs.FirstOrDefault(t => t.Id == tab.Id) is { } entry)
                live.Add((new(TabEntryKind.Terminal, tab.Id), tab.LastSeenUtc, RoomTabSwitcherItems.Terminal(entry, tab.View.WorkingDirectory, Activate(entry))));
        foreach (var tab in tabs.Editors)
            if (sidebar.EditorTabs.FirstOrDefault(t => t.Id == tab.Id) is { } entry)
                live.Add((new(TabEntryKind.Editor, tab.Id), tab.LastSeenUtc,
                    RoomTabSwitcherItems.Editor(entry, tab.PeekFilePath, workspace.ToDisplayPath, Activate(entry))));
        foreach (var tab in tabs.Browsers)
            if (sidebar.BrowserTabs.FirstOrDefault(t => t.Id == tab.Id) is { } entry)
                live.Add((new(TabEntryKind.Browser, tab.Id), tab.LastSeenUtc, RoomTabSwitcherItems.Browser(entry, Activate(entry))));
        return _mru.Order(live, x => x.Ref, x => x.Seen).Select(x => x.Item).ToList();

        // TABS で選んだときと同じ経路に流し、焦点もそのペインへ。
        Action Activate(TabEntryViewModel entry) => () =>
        {
            openEntry(entry);
            panes.Focus(entry.Kind switch
            {
                TabEntryKind.Terminal => PaneKind.Terminal,
                TabEntryKind.Browser => PaneKind.Browser,
                _ => PaneKind.Editor,
            });
        };
    }
}
