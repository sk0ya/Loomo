using sk0ya.Loomo.CSharp.Editor;

namespace sk0ya.Loomo.App.Views;
/// <summary>ShellWindow: キーボードショートカットの結線。<see cref="CommandCatalog"/> の各コマンド Id を 実体アクションへ結び、<see cref="KeyboardDispatcher"/> を組み立てる。ディスパッチャは <see cref="KeybindingService"/> から実効バインドを得るので、設定画面での再割り当てが即反映される。 新しいショートカットは、カタログに 1 行足してここへアクションを 1 行結ぶだけで有効になる。</summary>
public partial class ShellWindow {
    private KeyboardDispatcher BuildKeyboardDispatcher() {
        var actions = new Dictionary<string, Action>(StringComparer.Ordinal) {
            ["palette.open"] = OpenOrCyclePalette, ["palette.openFromPrefix"] = OpenOrCyclePalette,
            ["palette.goToFile"] = () => OpenCommandPalette(PaletteMode.File),
            ["palette.goToText"] = () => OpenCommandPalette(PaletteMode.Text),
            ["palette.goToSymbol"] = () => OpenCommandPalette(PaletteMode.Symbol),
            ["palette.goToLine"] = () => OpenCommandPalette(PaletteMode.Line),
            ["palette.nextScope"] = () => CyclePaletteMode(+1),
            ["palette.previousScope"] = () => CyclePaletteMode(-1),
            ["terminal.recentCommands"] = OpenRecentTerminalCommands,
            ["terminal.reopenClosed"] = ReopenClosedTerminalTab,
            ["git.toggleCaretLineBlame"] = ToggleCaretLineBlame,
            ["git.findDeletedFiles"] = DeletedFiles.Open,
            ["terminal.compareOutput"] = TerminalOutputs.OpenComparisons,
            ["terminal.openOutput"] = TerminalOutputs.OpenOutputs,
            ["terminal.openArchive"] = TerminalArchiveView.Open,
            ["tasks.run"] = OpenWorkspaceTasks,
            ["tasks.runDefaultBuild"] = RunDefaultBuildTask,
            ["trail.bookmark"] = () => BookmarkTrailEntry(_vm.Trail.CurrentEntry),
            ["trail.bookmarks"] = OpenTrailBookmarks,
            ["trail.daySummary"] = Away.ShowTrailDay,
            ["trail.reshowAway"] = Away.Reshow,
            ["trail.toggleExpanded"] = ToggleTrailExpanded,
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
            ["pane.browserSupport"] = () => { EnsurePaneVisibleOrSwapTopLeft(PaneKind.BrowserSupport); FocusPane(PaneKind.BrowserSupport); },
            ["search.nextScope"] = () => CycleSearchScope(+1),
            ["search.previousScope"] = () => CycleSearchScope(-1),
            ["search.scope.text"] = () => OpenSearch(SearchScope.Text),
            ["search.scope.fileName"] = () => OpenSearch(SearchScope.FileName),
            ["search.scope.terminal"] = () => OpenSearch(SearchScope.Terminal),
            ["search.scope.class"] = () => OpenSearch(SearchScope.Class),
            ["search.scope.symbol"] = () => OpenSearch(SearchScope.Symbol),
            ["problems.next"] = () => CurrentProblems().NextCommand.Execute(null), ["problems.previous"] = () => CurrentProblems().PreviousCommand.Execute(null), ["problems.openAsExcerpts"] = () => CurrentProblems().OpenDisplayedAsExcerptsCommand.Execute(null),
            ["nav.back"] = () => { _ = NavigateEditorLocationAsync(back: true); }, ["nav.forward"] = () => { _ = NavigateEditorLocationAsync(back: false); },
            ["nav.lastEditLocation"] = GoToLastEditLocation,
            ["nav.recentFiles"] = OpenRecentFilesOrToggle, ["nav.recentLocations"] = () => { _ = OpenRecentLocationsAsync(); },
            ["nav.fileStructure"] = () => { _ = OpenFileStructureAsync(); },
            ["nav.relatedTest"] = () => { _ = GoToRelatedTestAsync(); },
            ["localHistory.show"] = LocalHistory.ShowHistory, ["localHistory.restore"] = LocalHistory.RestoreFromHistory,
            ["localHistory.label"] = LocalHistory.LabelVersion,
            ["localHistory.recent"] = LocalHistory.ShowRecent, ["localHistory.restoreDeleted"] = LocalHistory.RestoreDeletedFile,
            ["nuget.manage"] = () => OpenNuGetPackageManager(),
            ["claude.sendLocation"] = () => ClaudeInput.SendLocationOf(_activeEditorTab?.Control),
            ["claude.browserScreen"] = () => { _ = HandBrowserScreenToClaudeAsync(); },
            ["claude.agents"] = ClaudeAgents.Open, ["github.pullRequests"] = GitHub.OpenPullRequests, ["github.issues"] = GitHub.OpenIssues, ["azure.pullRequests"] = AzurePullRequests.OpenPullRequests, ["claude.resumeSession"] = ClaudeHooks.OpenSessions, ["claude.installHooks"] = ClaudeHooks.Install, ["claude.uninstallHooks"] = ClaudeHooks.Uninstall, ["claude.reviewNote"] = WriteReviewNoteForClaude, ["claude.status"] = ClaudeStatus.Open, ["definitions.export"] = ExportLoomoDefinitions, ["definitions.import"] = ImportLoomoDefinitions,
            ["editor.copyLocationLink"] = () => CopyLocationLink(),
            ["editor.inspectEncoding"] = InspectActiveFileEncoding,
            ["editor.save"] = SaveActiveEditor,
            ["editor.emmet.expand"] = ExpandEmmetAbbreviation, ["editor.emmet.wrap"] = WrapWithEmmetAbbreviation,
            ["editor.selection.expand"] = ExpandSemanticSelection, ["editor.selection.shrink"] = ShrinkSemanticSelection, ["editor.test.debugAtCaret"] = DebugTestAtCaret, ["editor.test.runAtCaret"] = RunTestAtCaret, ["http.sendAtCaret"] = HttpRequests.SendAtCaret,
            ["stage.cycle"] = () => CycleInActiveMode(1), ["mode.toggle"] = ToggleDisplayMode,
            ["tab.switchRecent"] = () => CycleRoomTabs(+1), ["tab.switchRecentBack"] = () => CycleRoomTabs(-1),
            ["tab.moveLeft"] = () => MoveFocusedTab(-1), ["tab.moveRight"] = () => MoveFocusedTab(+1),
            ["tab.newTerminal"] = () => OnTerminalNewTab(this, new RoutedEventArgs()), ["tab.newEditor"] = () => OnEditorNewTab(this, new RoutedEventArgs()), ["tab.newBrowser"] = () => OnBrowserNewTab(this, new RoutedEventArgs()),
            ["browser.copyLink"] = CopyActiveBrowserLink, ["browser.copyUrl"] = CopyActiveBrowserUrl,
            ["browser.back"] = () => BrowserNavigateHistory(back: true), ["browser.forward"] = () => BrowserNavigateHistory(back: false),
            ["browser.reload"] = () => OnBrowserReload(this, new RoutedEventArgs()), ["browser.closeTab"] = CloseActiveBrowserTab,
            ["sidebar.explorer"] = () => _vm.ShowExplorerCommand.Execute(null), ["sidebar.tabs"] = () => _vm.ShowTabsCommand.Execute(null), ["sidebar.git"] = () => _vm.ShowGitCommand.Execute(null), ["sidebar.solution"] = () => _vm.ShowSolutionCommand.Execute(null), ["sidebar.running"] = () => _vm.ShowRunningCommand.Execute(null), ["sidebar.settings"] = () => _vm.ShowSettingsCommand.Execute(null), ["sidebar.appearance"] = () => _vm.ShowAppearanceCommand.Execute(null), ["explorer.revealActiveFile"] = RevealActiveFileInFolderTree, };
        foreach (var command in CSharpEditorCommandCatalog.All)
            actions[command.Id] = () => ExecuteCSharpEditorCommand(command.Id);
        for (var n = 1; n <= 9; n++) {
            var number = n;
            actions[$"tab.goto{number}"] = () => GoToTabNumber(number);
        }
        return new KeyboardDispatcher(
            _keybindings,
            new CommandActionTable(actions, BrowserScriptCommandAction, () => _settings.BrowserScripts.Select(c => c.Id)),
            onEnterMode: mode => { if (mode == CommandCatalog.ResizeMode) SetResizeMode(true); },
            onExitMode: mode => { if (mode == CommandCatalog.ResizeMode) SetResizeMode(false); },
            canExecute: CanExecuteKeyboardCommand,
            onPendingChanged: OnKeyChordPendingChanged);
    }

    /// <summary>キーからコマンドを実行してよいか。false ならキーは<b>消費されず</b>内側のペインへ
    /// 届く（<see cref="KeyboardDispatcher"/>）。ここはウィンドウの PreviewKeyDown から走るので、
    /// 対象ペイン以外で押されたキーを黙って食べないための最後の関門になる。
    /// <list type="bullet">
    /// <item>C#専用コマンドは .cs 以外なら素通し（エディタ自身のLSP操作へ委ねる）。
    /// 本文を書き換える構造編集（§35.2）はさらにエディタにフォーカスがあるときだけ。</item>
    /// <item>Ctrl+S はエディタにフォーカスがあるときだけ。ターミナル／ブラウザ／コンポーザで
    /// 押した Ctrl+S が、無関係なエディタタブをディスクへ書きつつそのペインにも届かない、
    /// という二重の事故を防ぐ。コマンドパレット経由の保存はこの関門を通らない。</item>
    /// </list></summary>
    private bool CanExecuteKeyboardCommand(string id) => id switch
    {
        // パレットの外では「検索対象の切替」に行き先が無い。false を返せばキーは消費されないので、
        // 既定の Tab／Shift+Tab はふつうのフォーカス移動として通る（パレットの中では
        // OnPaneNavKey が TryExecuteScoped で拾う）。
        "palette.nextScope" or "palette.previousScope" => IsPaletteOpen,
        "editor.save" => IsEditorFocused(),
        // Alt+K（エディタの場所を Claude へ）はエディタにフォーカスがあるときだけ。Loomo がエディタより先に取る。
        // エディタの外（ターミナルなど）では false を返し、キーは素通しになる。
        "claude.sendLocation" => IsEditorFocused(),
        // ブラウザの画面を Claude へ（§24.110）。ブラウザのタブがあればどこからでも（パレットから呼ぶのが主）。
        "claude.browserScreen" => _activeBrowserTab is not null,
        // ブラウザのコマンド（§24.105）。写すだけのものはタブがあればどこからでも。ページを動かす・閉じるものは
        // ブラウザにフォーカスがあるときだけ——Alt+← を割り当てても、エディタで押したキーを裏のブラウザが食わないように。
        "browser.copyLink" or "browser.copyUrl" => _activeBrowserTab is not null,
        _ when id.StartsWith("browser.", StringComparison.Ordinal)
            => _activeBrowserTab is not null && FocusedTabPane() == PaneKind.Browser,
        // 番号のタブ（§24.47）はタブを持つペインにフォーカスがあるときだけ。ほかでは Ctrl+数字を内側へ通す。
        _ when id.StartsWith("tab.goto", StringComparison.Ordinal) => FocusedTabPane() is not null,
        "tab.moveLeft" or "tab.moveRight" => FocusedTabPane() is not null,
        // 構造編集は本文を書き換えるので、エディタにフォーカスがあるときだけ。ターミナルで押した
        // Ctrl+Shift+↑ が、裏のC#タブの文を黙って動かす事故を防ぐ（キーは内側のペインへ届く）。
        _ when id.StartsWith("editor.csharp.structure.", StringComparison.Ordinal)
            => IsEditorFocused() && ActiveCSharpEditor() is not null,
        // 定義・参照・名前変更などは C# 以外でも（§36）。ただしエディタにフォーカスがあるときだけ——
        // ターミナルで押した F12 を裏の TS タブが拾わないように。
        _ when CSharpEditorCommandDispatchPolicy.IsLanguageNeutral(id) && ActiveCSharpEditor() is null
            => IsEditorFocused() && _activeEditorTab is { IsRealized: true } tab &&
               tab.Control.FilePath is { Length: > 0 } &&
               CSharpEditorCommandDispatchPolicy.AcceptsInNonCSharpEditor(id, tab.Control.VimEnabled),
        _ => !id.StartsWith("editor.csharp.", StringComparison.Ordinal) ||
            ActiveCSharpEditor() is not null,
    };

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
        switch (FocusedTabPane()) {
            case PaneKind.Editor:
                if (TabNumberPolicy.Pick(_editorTabs, number, t => t.IsPinned) is >= 0 and var e)
                    ActivateEditorTab(_editorTabs[e].Id);
                break;
            case PaneKind.Terminal:
                if (TabNumberPolicy.Pick(_terminalTabs, number, _ => false) is >= 0 and var t)
                    ActivateTerminalTab(_terminalTabs[t].Id);
                break;
            case PaneKind.Browser:
                if (TabNumberPolicy.Pick(_browserTabs, number, t => t.IsPinned) is >= 0 and var b)
                    ActivateBrowserTab(_browserTabs[b].Id);
                break;
        }
    }

    /// <summary>フォーカスのあるペインの、いま見ているタブを左右へ動かす（§24.77）。
    /// 番号（§24.47）が数える並びと TABS の並びの両方を同じ相手と入れ替える。</summary>
    private void MoveFocusedTab(int delta) {
        var moved = FocusedTabPane() switch {
            PaneKind.Editor => MoveTab(_editorTabs, _activeEditorTab, delta, t => t.IsPinned, t => t.Id),
            PaneKind.Terminal => MoveTab(_terminalTabs, _activeTerminalTab, delta, _ => false, t => t.Id),
            PaneKind.Browser => MoveTab(_browserTabs, _activeBrowserTab, delta, t => t.IsPinned, t => t.Id),
            _ => false,
        };
        if (moved)
            SaveActiveWorkspaceSnapshot();
    }

    private bool MoveTab<TTab>(List<TTab> tabs, TTab? active, int delta, Func<TTab, bool> isPinned, Func<TTab, Guid> idOf)
        where TTab : class {
        if (active is null || tabs.FindIndex(t => ReferenceEquals(t, active)) is not (>= 0 and var index))
            return false;
        if (TabMovePolicy.Target(tabs, index, delta, isPinned) is not (>= 0 and var target))
            return false;
        var targetId = idOf(tabs[target]);
        TabMovePolicy.Move(tabs, index, target);
        _vm.Tabs.MoveTab(idOf(active), targetId);
        return true;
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
        if (await TrySaveExcerptTabAsync(tab))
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

    private ProblemsViewModel CurrentProblems()
    {
        var path = _activeEditorTab is { } tab
            ? (tab.IsRealized ? tab.Control.FilePath : tab.PeekFilePath)
            : null;
        var extension = (Path.GetExtension(path) ?? "").ToLowerInvariant();
        return extension is ".ts" or ".tsx" or ".js" or ".jsx"
            ? _vm.TsIde.Problems
            : _vm.Debug.Problems;
    }
}
