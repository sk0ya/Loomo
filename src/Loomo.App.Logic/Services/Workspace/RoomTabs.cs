using sk0ya.Loomo.Core.Files;

namespace sk0ya.Loomo.App.Services;

/// <summary>
/// 部屋のタブ（ターミナル／エディタ／ブラウザ）の持ち主。ワークスペースごとのタブ集合と、いま前に出ている集合・タブを持つ。
/// ワークスペースを開く前は仮の集合（scratch）を使い、開いたらそのワークスペースの集合へ付け替える——付け替えても裏の集合は
/// メモリに残るので、戻ったときに同じタブ（とシェル）へ繋ぎ直せる（§34）。
/// <para>タブの並びに対する操作（番号で選ぶ・左右へ動かす・順に回す・パスで探す）もここ。タブを前に出したときの見た目や
/// 他の機能への知らせ（ペインの表示・軌跡・Claude の文脈…）は部屋（ShellWindow）が受け持つ。</para>
/// </summary>
internal sealed class RoomTabs
{
    public Dictionary<Guid, TerminalWorkspaceTabs> TerminalWorkspaces { get; } = new();
    public Dictionary<Guid, EditorWorkspaceTabs> EditorWorkspaces { get; } = new();
    public Dictionary<Guid, BrowserWorkspaceTabs> BrowserWorkspaces { get; } = new();

    private readonly TerminalWorkspaceTabs _scratchTerminal = new();
    private readonly EditorWorkspaceTabs _scratchEditor = new();
    private readonly BrowserWorkspaceTabs _scratchBrowser = new();

    private TerminalWorkspaceTabs? _terminalWorkspace;
    private EditorWorkspaceTabs? _editorWorkspace;
    private BrowserWorkspaceTabs? _browserWorkspace;

    /// <summary>いまのターミナルのタブ集合（ワークスペースを開く前は仮の集合）。</summary>
    public TerminalWorkspaceTabs CurrentTerminalWorkspace => _terminalWorkspace ?? _scratchTerminal;
    public EditorWorkspaceTabs CurrentEditorWorkspace => _editorWorkspace ?? _scratchEditor;
    public BrowserWorkspaceTabs CurrentBrowserWorkspace => _browserWorkspace ?? _scratchBrowser;

    /// <summary>いまのタブ（並び順）。</summary>
    public List<TerminalTab> Terminals => CurrentTerminalWorkspace.Tabs;
    public List<EditorTab> Editors => CurrentEditorWorkspace.Tabs;
    public List<BrowserTab> Browsers => CurrentBrowserWorkspace.Tabs;

    /// <summary>前に出ているタブ。</summary>
    public TerminalTab? ActiveTerminal { get; set; }
    public EditorTab? ActiveEditor { get; set; }
    public BrowserTab? ActiveBrowser { get; set; }

    /// <summary>プレビュータブ（ツリーで選んだものを覗くために使い回すタブ）。</summary>
    public EditorTab? PreviewEditor { get; set; }

    /// <summary>そのターミナルのタブが前に出た（最近使った順・棚の判定・Claude の文脈などが受ける）。</summary>
    public event Action<TerminalTab>? TerminalActivated;
    /// <summary>そのエディタのタブが前に出た。</summary>
    public event Action<EditorTab>? EditorActivated;
    /// <summary>そのブラウザのタブが前に出た。</summary>
    public event Action<BrowserTab>? BrowserActivated;

    /// <summary>そのターミナルのタブを前に出したことにする：見た時刻・いまのタブ・ワークスペースで選んでいたタブを更新して知らせる。</summary>
    public void MarkActive(TerminalTab tab)
    {
        tab.LastSeenUtc = DateTime.UtcNow;   // 閉じたときの戻り先（§24.44）
        ActiveTerminal = tab;
        CurrentTerminalWorkspace.ActiveTabId = tab.Id;
        TerminalActivated?.Invoke(tab);
    }

    /// <summary>そのエディタのタブを前に出したことにする。</summary>
    public void MarkActive(EditorTab tab)
    {
        tab.LastSeenUtc = DateTime.UtcNow;   // 見た（棚の判定・§24.29）
        ActiveEditor = tab;
        CurrentEditorWorkspace.ActiveTabId = tab.Id;
        EditorActivated?.Invoke(tab);
    }

    /// <summary>そのブラウザのタブを前に出したことにする。</summary>
    public void MarkActive(BrowserTab tab)
    {
        tab.LastSeenUtc = DateTime.UtcNow;
        ActiveBrowser = tab;
        CurrentBrowserWorkspace.ActiveTabId = tab.Id;
        BrowserActivated?.Invoke(tab);
    }

    /// <summary>そのワークスペースのターミナルのタブ集合へ付け替える（無ければ作る）。</summary>
    public TerminalWorkspaceTabs UseTerminalWorkspace(Guid workspaceId)
        => _terminalWorkspace = WorkspaceSessionCoordinator.GetOrCreateWorkspace(
            TerminalWorkspaces, workspaceId, () => new TerminalWorkspaceTabs { WorkspaceId = workspaceId });

    public EditorWorkspaceTabs UseEditorWorkspace(Guid workspaceId)
        => _editorWorkspace = WorkspaceSessionCoordinator.GetOrCreateWorkspace(
            EditorWorkspaces, workspaceId, static () => new EditorWorkspaceTabs());

    public BrowserWorkspaceTabs UseBrowserWorkspace(Guid workspaceId)
        => _browserWorkspace = WorkspaceSessionCoordinator.GetOrCreateWorkspace(
            BrowserWorkspaces, workspaceId, static () => new BrowserWorkspaceTabs());

    /// <summary>そのタブを持っているワークスペース（どこにも属さなければ <see cref="Guid.Empty"/>）。</summary>
    public Guid OwnerOfTerminal(Guid tabId)
        => TerminalWorkspaces.FirstOrDefault(pair => pair.Value.Tabs.Any(t => t.Id == tabId)).Key;

    public TerminalTab? FindTerminal(Guid id) => Terminals.FirstOrDefault(t => t.Id == id);
    public EditorTab? FindEditor(Guid id) => Editors.FirstOrDefault(t => t.Id == id);
    public BrowserTab? FindBrowser(Guid id) => Browsers.FirstOrDefault(t => t.Id == id);

    /// <summary><paramref name="path"/> を開いているエディタのタブ（実体化はしない）。</summary>
    public EditorTab? FindEditorByPath(string path)
        => Editors.FirstOrDefault(tab => tab.PeekFilePath is { Length: > 0 } open && FilePathRelations.AreEqual(open, path));

    /// <summary>開いているタブが持つ最新の本文（未保存を含む）。開いていなければ null。</summary>
    public string? OpenText(string path)
        => Editors.FirstOrDefault(tab => tab.IsRealized && ViewportSplitPolicy.EditorPathMatches(tab.Control.FilePath, path))
            ?.Control.Text;

    /// <summary>意味モデルを作るときに、開いているC#タブの未保存本文をすべて渡す。対象ファイルだけを上書きすると、
    /// 別ファイルの未保存method group／呼び出しを古いディスク内容で安全確認してしまう。</summary>
    public IReadOnlyDictionary<string, string> OpenCSharpTexts()
        => Editors
            .Where(tab => tab.IsRealized &&
                string.Equals(System.IO.Path.GetExtension(tab.Control.FilePath ?? ""), ".cs", StringComparison.OrdinalIgnoreCase) &&
                tab.Control.FilePath is { Length: > 0 })
            .GroupBy(tab => System.IO.Path.GetFullPath(tab.Control.FilePath!), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First().Control.Text, StringComparer.OrdinalIgnoreCase);

    /// <summary>その種類のペインの N 番目のタブの ID（§24.47・ピン留めを先に数える）。無ければ null。</summary>
    public Guid? Numbered(PaneKind kind, int number) => kind switch
    {
        PaneKind.Editor => TabNumberPolicy.Pick(Editors, number, t => t.IsPinned) is >= 0 and var e ? Editors[e].Id : null,
        PaneKind.Terminal => TabNumberPolicy.Pick(Terminals, number, _ => false) is >= 0 and var t ? Terminals[t].Id : null,
        PaneKind.Browser => TabNumberPolicy.Pick(Browsers, number, t => t.IsPinned) is >= 0 and var b ? Browsers[b].Id : null,
        _ => null,
    };

    /// <summary>その種類のペインの、いま見ているタブを左右へ動かす（§24.77）。動いたら（動かした ID, 入れ替えた相手の ID）。
    /// 番号（§24.47）が数える並びと TABS の並びの両方を同じ相手と入れ替えるため、相手を返す。</summary>
    public (Guid Moved, Guid Target)? MoveActive(PaneKind kind, int delta) => kind switch
    {
        PaneKind.Editor => Move(Editors, ActiveEditor, delta, t => t.IsPinned, t => t.Id),
        PaneKind.Terminal => Move(Terminals, ActiveTerminal, delta, _ => false, t => t.Id),
        PaneKind.Browser => Move(Browsers, ActiveBrowser, delta, t => t.IsPinned, t => t.Id),
        _ => null,
    };

    private static (Guid, Guid)? Move<TTab>(List<TTab> tabs, TTab? active, int delta, Func<TTab, bool> isPinned, Func<TTab, Guid> idOf)
        where TTab : class
    {
        if (active is null || tabs.FindIndex(t => ReferenceEquals(t, active)) is not (>= 0 and var index))
            return null;
        if (TabMovePolicy.Target(tabs, index, delta, isPinned) is not (>= 0 and var target))
            return null;
        var targetId = idOf(tabs[target]);
        TabMovePolicy.Move(tabs, index, target);
        return (idOf(active), targetId);
    }

    /// <summary>エディタのタブを順に回したときの行き先（端で止まる・<see cref="ViewportSplitPolicy.NextTabIndex"/>）。無ければ null。</summary>
    public EditorTab? NextEditor(int step)
    {
        var index = ActiveEditor is { } active ? Editors.FindIndex(t => t.Id == active.Id) : 0;
        return ViewportSplitPolicy.NextTabIndex(index, Editors.Count, step) is { } next ? Editors[next] : null;
    }
}
