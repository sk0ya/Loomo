using sk0ya.Loomo.App.Input;

namespace sk0ya.Loomo.App.Views;
/// <summary>ShellWindow: キーボードショートカットの結線。<see cref="CommandCatalog"/> の各コマンド Id を 実体アクションへ結び、<see cref="KeyboardDispatcher"/> を組み立てる。ディスパッチャは <see cref="KeybindingService"/> から実効バインドを得るので、設定画面での再割り当てが即反映される。 新しいショートカットは、カタログに 1 行足してここへアクションを 1 行結ぶだけで有効になる。</summary>
public partial class ShellWindow {
    private KeyboardDispatcher BuildKeyboardDispatcher()
        => new(
            _keybindings,
            new CommandActionTable(CommandActions, BrowserRoom.BrowserScriptCommandAction, () => _settings.BrowserScripts.Select(c => c.Id)),
            onEnterMode: mode => { if (mode == CommandCatalog.ResizeMode) SetResizeMode(true); },
            onExitMode: mode => { if (mode == CommandCatalog.ResizeMode) SetResizeMode(false); },
            canExecute: CanExecuteKeyboardCommand,
            onPendingChanged: KeyChordHints.OnKeyChordPendingChanged);

    private Dictionary<string, Action>? _commandActions;
    /// <summary>カタログの ID → 実体。キーとコマンドパレット（<see cref="PaletteCatalogCommands"/>）が同じ表を引く。</summary>
    private Dictionary<string, Action> CommandActions => _commandActions ??= BuildCommandActions();

    private Dictionary<string, Action> BuildCommandActions() {
        var actions = new Dictionary<string, Action>(StringComparer.Ordinal) {
            ["palette.open"] = Palette.OpenOrCycle, ["palette.openFromPrefix"] = Palette.OpenOrCycle,
            ["palette.goToFile"] = () => OpenCommandPalette(PaletteMode.File),
            ["palette.goToText"] = () => OpenCommandPalette(PaletteMode.Text),
            ["palette.goToSymbol"] = () => OpenCommandPalette(PaletteMode.Symbol),
            ["palette.goToLine"] = () => OpenCommandPalette(PaletteMode.Line),
            ["palette.nextScope"] = () => Palette.CycleMode(+1),
            ["palette.previousScope"] = () => Palette.CycleMode(-1),
            ["terminal.recentCommands"] = TerminalRecentCommands.OpenRecentTerminalCommands,
            ["terminal.reopenClosed"] = TerminalSessions.ReopenClosedTerminalTab,
            ["terminal.copyMode"] = EnterTerminalCopyMode,
            ["terminal.quickSelect"] = EnterTerminalQuickSelect,
            ["git.toggleCaretLineBlame"] = ToggleCaretLineBlame,
            ["git.findDeletedFiles"] = DeletedFiles.Open,
            ["git.restoreWorktree"] = RemovedWorktrees.Open,
            ["workspace.restoreRemoved"] = RemovedWorkspaces.Open,
            ["terminal.compareOutput"] = TerminalOutputs.OpenComparisons,
            ["terminal.openOutput"] = TerminalOutputs.OpenOutputs,
            ["terminal.openArchive"] = TerminalArchiveView.Open,
            ["tasks.run"] = Tasks.Open,
            ["tasks.runDefaultBuild"] = Tasks.RunDefaultBuild,
            ["trail.bookmark"] = () => RoomTrail.BookmarkTrailEntry(_vm.Trail.CurrentEntry),
            ["trail.bookmarks"] = RoomTrail.OpenTrailBookmarks,
            ["trail.daySummary"] = Away.ShowTrailDay,
            ["trail.reshowAway"] = Away.Reshow,
            ["trail.toggleExpanded"] = RoomTrail.ToggleTrailExpanded,
            ["pane.focus.previous"] = FocusPreviousPane, ["pane.focus.left"] = () => FocusPaneInDirection(DropZone.Left), ["pane.focus.down"] = () => FocusPaneInDirection(DropZone.Below), ["pane.focus.up"] = () => FocusPaneInDirection(DropZone.Above), ["pane.focus.right"] = () => FocusPaneInDirection(DropZone.Right),
            ["pane.resize.left"] = () => ResizeFocusedPane(DropZone.Left), ["pane.resize.down"] = () => ResizeFocusedPane(DropZone.Below), ["pane.resize.up"] = () => ResizeFocusedPane(DropZone.Above), ["pane.resize.right"] = () => ResizeFocusedPane(DropZone.Right),
            ["pane.zoom"] = ToggleZoom, ["pane.fullscreen"] = TogglePaneFullscreen, ["pane.close"] = () => { if (!CloseFocusedViewport()) HideFocusedRegion(); }, ["pane.split.vertical"] = () => HandleViewportSplitKey(Key.V), ["pane.split.horizontal"] = () => HandleViewportSplitKey(Key.S), ["pane.split.closeView"] = () => HandleViewportSplitKey(Key.Q),
            ["pane.layout.rotateClockwise"] = () => TransformPaneLayout(PaneLayoutTransforms.RotateClockwise),
            ["pane.layout.rotateAnticlockwise"] = () => TransformPaneLayout(PaneLayoutTransforms.RotateAnticlockwise),
            ["pane.layout.flipLeftRight"] = () => TransformPaneLayout(PaneLayoutTransforms.FlipLeftRight),
            ["pane.layout.flipTopDown"] = () => TransformPaneLayout(PaneLayoutTransforms.FlipTopDown),
            ["pane.layout.transpose"] = () => TransformPaneLayout(PaneLayoutTransforms.Transpose),
            ["pane.layout.cycle"] = () => TransformPaneLayout(root => PaneLayoutTransforms.CyclePanes(root)),
            ["pane.layout.cycleBack"] = () => TransformPaneLayout(root => PaneLayoutTransforms.CyclePanes(root, forward: false)),
            ["pane.search"] = OpenOrCycleSearch,
            ["pane.files"] = () => { EnsurePaneVisibleOrSwapTopLeft(PaneKind.Files); FocusPane(PaneKind.Files); },
            ["pane.harness"] = () => { EnsurePaneVisibleOrSwapTopLeft(PaneKind.Harness); FocusPane(PaneKind.Harness); },
            ["pane.terminalSupport"] = () => { EnsurePaneVisibleOrSwapTopLeft(PaneKind.TerminalSupport); FocusPane(PaneKind.TerminalSupport); },
            ["pane.viewer"] = () => { EnsurePaneVisibleOrSwapTopLeft(PaneKind.Viewer); FocusPane(PaneKind.Viewer); },
            ["pane.grabble"] = OpenGrabble,
            ["pane.browserSupport"] = () => { EnsurePaneVisibleOrSwapTopLeft(PaneKind.BrowserSupport); FocusPane(PaneKind.BrowserSupport); },
            ["search.nextScope"] = () => CycleSearchScope(+1),
            ["search.previousScope"] = () => CycleSearchScope(-1),
            ["search.scope.text"] = () => OpenSearch(SearchScope.Text),
            ["search.scope.fileName"] = () => OpenSearch(SearchScope.FileName),
            ["search.scope.terminal"] = () => OpenSearch(SearchScope.Terminal),
            ["search.scope.class"] = () => OpenSearch(SearchScope.Class),
            ["search.scope.symbol"] = () => OpenSearch(SearchScope.Symbol),
            ["problems.next"] = () => CurrentProblems().NextCommand.Execute(null), ["problems.previous"] = () => CurrentProblems().PreviousCommand.Execute(null), ["problems.openAsExcerpts"] = () => CurrentProblems().OpenDisplayedAsExcerptsCommand.Execute(null),
            ["nav.back"] = () => { _ = Locations.NavigateEditorLocationAsync(back: true); }, ["nav.forward"] = () => { _ = Locations.NavigateEditorLocationAsync(back: false); },
            ["nav.lastEditLocation"] = Locations.GoToLastEditLocation,
            ["nav.recentFiles"] = Locations.OpenRecentFilesOrToggle, ["nav.recentLocations"] = () => { _ = Locations.OpenRecentLocationsAsync(); },
            ["nav.fileStructure"] = () => { _ = Locations.OpenFileStructureAsync(); },
            ["nav.relatedTest"] = () => { _ = Locations.GoToRelatedTestAsync(); },
            ["localHistory.show"] = LocalHistory.ShowHistory, ["localHistory.restore"] = LocalHistory.RestoreFromHistory,
            ["localHistory.label"] = LocalHistory.LabelVersion,
            ["localHistory.recent"] = LocalHistory.ShowRecent, ["localHistory.restoreDeleted"] = LocalHistory.RestoreDeletedFile,
            ["claude.sendLocation"] = () => ClaudeInput.SendLocationOf(_activeEditorTab?.Control),
            ["claude.browserScreen"] = () => { _ = BrowserScreen.HandBrowserScreenToClaudeAsync(); },
            ["claude.forkSession"] = ClaudeHooks.OpenSessionsToFork, ["claude.searchConversations"] = ClaudeConversations.Open,
            ["claude.agents"] = ClaudeAgents.Open, ["claude.nextWaiting"] = ClaudeAgents.GoToNextWaiting, ["github.pullRequests"] = GitHub.OpenPullRequests, ["github.issues"] = GitHub.OpenIssues, ["azure.pullRequests"] = AzurePullRequests.OpenPullRequests, ["claude.resumeSession"] = ClaudeHooks.OpenSessions, ["claude.installHooks"] = ClaudeHooks.Install, ["claude.uninstallHooks"] = ClaudeHooks.Uninstall, ["claude.reviewNote"] = LoomoMcp.WriteReviewNote, ["claude.status"] = ClaudeStatus.Open, ["definitions.export"] = Definitions.ExportLoomoDefinitions, ["definitions.import"] = Definitions.ImportLoomoDefinitions,
            ["editor.copyLocationLink"] = () => SelectionActions.CopyLocationLink(),
            ["editor.inspectEncoding"] = EncodingInspection.InspectActiveFileEncoding,
            ["editor.pasteFromHistory"] = PasteHistory.Open,
            ["editor.save"] = SaveActiveEditor,
            ["editor.emmet.expand"] = EmmetEditing.ExpandEmmetAbbreviation, ["editor.emmet.wrap"] = EmmetEditing.WrapWithEmmetAbbreviation,
            ["editor.selection.expand"] = SemanticSelection.ExpandSemanticSelection, ["editor.selection.shrink"] = SemanticSelection.ShrinkSemanticSelection, ["http.sendAtCaret"] = HttpRequests.SendAtCaret,
            ["room.new"] = () => _boxed?.Command(BoxCommand.NewRoom), ["room.next"] = () => _boxed?.Command(BoxCommand.NextRoom),
            ["room.previous"] = () => _boxed?.Command(BoxCommand.PreviousRoom), ["room.tile"] = () => _boxed?.Command(BoxCommand.TileRoom),
            ["room.moveLeft"] = () => _boxed?.Command(BoxCommand.MoveRoomLeft), ["room.moveRight"] = () => _boxed?.Command(BoxCommand.MoveRoomRight),
            ["room.newWindow"] = () => _boxed?.Command(BoxCommand.RoomToNewWindow),
            ["room.close"] = () => _boxed?.Command(BoxCommand.CloseRoom),
            ["stage.cycle"] = () => CycleInActiveMode(1), ["mode.toggle"] = ToggleDisplayMode,
            ["tab.switchRecent"] = () => TabSwitcher.Cycle(+1), ["tab.switchRecentBack"] = () => TabSwitcher.Cycle(-1),
            ["tab.tile"] = TileSelectedTabs, ["tab.untile"] = UntileFocusedTabs,
            ["tab.moveLeft"] = () => MoveFocusedTab(-1), ["tab.moveRight"] = () => MoveFocusedTab(+1),
            ["tab.newTerminal"] = () => OnTerminalNewTab(this, new RoutedEventArgs()), ["tab.newEditor"] = () => OnEditorNewTab(this, new RoutedEventArgs()), ["tab.newBrowser"] = () => BrowserRoom.OnBrowserNewTab(this, new RoutedEventArgs()),
            ["browser.copyLink"] = BrowserRoom.CopyActiveBrowserLink, ["browser.copyUrl"] = BrowserRoom.CopyActiveBrowserUrl,
            ["browser.back"] = () => BrowserRoom.BrowserNavigateHistory(back: true), ["browser.forward"] = () => BrowserRoom.BrowserNavigateHistory(back: false),
            ["browser.reload"] = () => BrowserRoom.OnBrowserReload(this, new RoutedEventArgs()), ["browser.closeTab"] = BrowserRoom.CloseActiveBrowserTab,
            ["sidebar.explorer"] = () => _vm.ShowExplorerCommand.Execute(null), ["sidebar.tabs"] = () => _vm.ShowTabsCommand.Execute(null), ["sidebar.git"] = () => _vm.ShowGitCommand.Execute(null), ["sidebar.running"] = () => _boxed?.Command(BoxCommand.ShowRunning), ["room.workItems"] = () => _boxed?.Command(BoxCommand.ShowWorkItems), ["sidebar.settings"] = () => _vm.ShowSettingsCommand.Execute(null), ["sidebar.appearance"] = () => _vm.ShowAppearanceCommand.Execute(null), ["appearance.pickTheme"] = () => ThemePicker.Open(), ["explorer.revealActiveFile"] = RevealActiveFileInFolderTree, };
        foreach (var command in LspEditorCommandCatalog.All)
            actions[command.Id] = () => ExecuteLspEditorCommand(command.Id);
        foreach (var command in EditorCommandCatalog.All)
            actions[command.Id] = () => EditorCommands.Execute(command.Id);
        for (var n = 1; n <= 9; n++) {
            var number = n;
            actions[$"tab.goto{number}"] = () => GoToTabNumber(number);
        }
        return actions;
    }

    /// <summary>キーからコマンドを実行してよいか（<see cref="KeyboardCommandGate"/>）。押した瞬間の部屋の様子を渡す。</summary>
    private bool CanExecuteKeyboardCommand(string id)
        => KeyboardCommandGate.CanExecute(id, new KeyboardGateState(
            IsPaletteOpen,
            IsEditorFocused(),
            _activeBrowserTab is not null,
            FocusedTabPane(),
            _activeEditorTab is { IsRealized: true } tab && tab.Control.FilePath is { Length: > 0 } ? tab.Control.VimEnabled : null));

    /// <summary>フォーカスのある、タブを持つペイン（ターミナル／エディタ／ブラウザ）。無ければ null。</summary>
    private PaneKind? FocusedTabPane() {
        if (IsEditorFocused())
            return PaneKind.Editor;
        if (TerminalPane.IsKeyboardFocusWithin || _focusedRegion?.Pane == PaneKind.Terminal)
            return PaneKind.Terminal;
        if (BrowserPane.IsKeyboardFocusWithin || _focusedRegion?.Pane == PaneKind.Browser)
            return PaneKind.Browser;
        return null;
    }

    /// <summary>フォーカスのあるペインの N 番目のタブへ（§24.47）。</summary>
    private void GoToTabNumber(int number) {
        if (FocusedTabPane() is not { } kind || _tabs.Numbered(kind, number) is not { } id)
            return;
        switch (kind) {
            case PaneKind.Editor: ActivateEditorTab(id); break;
            case PaneKind.Terminal: ActivateTerminalTab(id); break;
            case PaneKind.Browser: BrowserRoom.ActivateBrowserTab(id); break;
        }
    }

    /// <summary>フォーカスのあるペインの、いま見ているタブを左右へ動かす（§24.77）。
    /// 番号（§24.47）が数える並びと TABS の並びの両方を同じ相手と入れ替える。</summary>
    private void MoveFocusedTab(int delta) {
        if (FocusedTabPane() is not { } kind || _tabs.MoveActive(kind, delta) is not { } moved)
            return;
        _vm.Tabs.MoveTab(moved.Moved, moved.Target);
        SaveActiveWorkspaceSnapshot();
    }

    private bool IsEditorFocused()
        => EditorPane.IsKeyboardFocusWithin || _focusedRegion?.Pane == PaneKind.Editor;

    /// <summary>検索を開く。対象を明示したコマンドでは、その対象へ切り替えてから検索欄へフォーカスする。</summary>
    private void OpenSearch(SearchScope? scope = null)
    {
        if (scope is { } value)
            _vm.SearchPanel.Scope = value;
        // 検索を開く＝これから打つ。残したタブを見ていたら現在の検索（入力欄）へ戻す。
        _vm.SearchPanel.ShowLive();

        EnsurePaneVisibleOrSwapTopLeft(PaneKind.Search);
        FocusPane(PaneKind.Search);
        // FocusPane は直前に結果ツリーへフォーカスを戻す場合があるため、検索ショートカットでは
        // 常に入力欄へ戻す。BeginInvoke されるので、舞台／ドックの再配置後にも適用される。
        PaneContent<SearchPanelView>(SearchPaneHost).FocusQuery();
    }

    /// <summary>検索ペイン内で既定の検索キーをもう一度押したときの動作。外からなら開くだけ、
    /// 中からなら現在の入力を保ったまま検索対象を巡回する。</summary>
    private void OpenOrCycleSearch()
    {
        if (IsSearchFocused())
        {
            CycleSearchScope(+1);
            return;
        }

        OpenSearch();
    }

    /// <summary>検索対象を切り替える。検索ペインが別の場所にフォーカスされている場合も、
    /// まず検索を表示して入力欄へ移すことで、ショートカットを連打しやすくする。</summary>
    private void CycleSearchScope(int direction)
    {
        if (!IsSearchFocused())
        {
            OpenSearch();
            return;
        }

        _vm.SearchPanel.CycleScope(direction);
        PaneContent<SearchPanelView>(SearchPaneHost).FocusQuery();
    }

    private bool IsSearchFocused()
        => SearchPaneHost.IsKeyboardFocusWithin || _focusedRegion?.Pane == PaneKind.Search;

    /// <summary>現在のエディター文書を保存する。Ctrl+S は言語に依存しないホスト操作なので、
    /// C# 専用 DLL ではなく ShellWindow から Editor の保存 API へ接続する。</summary>
    private async void SaveActiveEditor()
    {
        if (_activeEditorTab is not { IsRealized: true } tab)
            return;

        var control = tab.Control;
        // 抜粋タブ（§35.3）は仮想文書だが、保存は「結び付いた元ファイルの保存」として通す。
        if (await ExcerptTabs.TrySaveExcerptTabAsync(tab))
            return;
        if (control.IsVirtualDocument)
        {
            control.ShowStatusMessage("仮想ドキュメントは Ctrl+S では保存できません。");
            return;
        }
        // 無題のタブ（パスなし）も :w と同じく、SaveFileAsync が保存先のダイアログを出す。
        // ここで黙って戻ると、Ctrl+S は何も起きず、人は「一回保存されなかった」と見る。
        try
        {
            await _editor.SaveFileAsync(control);
        }
        catch (Exception ex)
        {
            control.ShowStatusMessage($"保存に失敗しました: {ex.Message}");
        }
    }

    private ProblemsViewModel CurrentProblems() => _vm.Problems;
}
