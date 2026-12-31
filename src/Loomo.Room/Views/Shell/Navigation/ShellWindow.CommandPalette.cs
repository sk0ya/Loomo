using sk0ya.Loomo.App.Input;

namespace sk0ya.Loomo.App.Views;
/// <summary>ShellWindow: コマンドパレット（部屋全体の操作統一）。移動・ペイン表示・タブ・サイドバー・ワークスペース切替といった既存操作に名前を付け、 Ctrl+Shift+P（または Ctrl+W p）から検索して実行できるようにする。 一覧は開くたびに現在状態（ステージ中か・WS一覧など）から組み直す。 絞り込みロジックは <see cref="PaletteFilter"/>（純ロジック・テスト済み）。
/// 先頭1文字（/ # @ :）で「探して飛ぶ」側へ切り替わり（<see cref="PaletteQuery"/>）、選んでいる場所は
/// 開かずに右半分でプレビューする（<see cref="PalettePreviewLoader"/>／<see cref="PalettePreviewView"/>）。
/// 右半分はコマンドのときも空けず、選んでいるコマンドの詳細を出す——探し方を切り替えても箱と列の
/// 大きさが変わらないので、目で追っている行が横へ流れない。
/// 設計書 §24.2。</summary>
public partial class ShellWindow {
    private CommandPaletteController? _palette;
    private ThemePickerFeature? _themePicker;
    /// <summary>パレットの「カラーテーマを選ぶ」（行を動かすと試着、Enter で決める、Esc で戻す）。</summary>
    private ThemePickerFeature ThemePicker => _themePicker ??= new ThemePickerFeature(Palette, _vm.Appearance);
    /// <summary>パレットの振る舞い（<see cref="CommandPaletteController"/>）。ここは XAML の出来事を渡すのと、部屋の操作の一覧を組むだけ。</summary>
    private CommandPaletteController Palette => _palette ??= new CommandPaletteController(
        CommandPaletteOverlay, PaletteInput, PaletteHint, PaletteStatus, PaletteList, _paletteView, _paletteSearch,
        _keybindings, _workspace, BuildPaletteCommands, SelectionForPaletteSeed,
        ActiveEditorFilePath, () => TerminalRecentCommands.BuildRecentTerminalPaletteCommands(),
        OpenPaletteTargetAsync,
        () => { if (_focusedRegion?.Pane is { } pane) FocusPane(pane); },
        title => _vm.RevealKeybinding(title));

    private bool IsPaletteOpen => Palette.IsOpen;
    private string? ActiveEditorFilePath() => EditorTabNavigationPolicy.ActiveFilePath(_activeEditorTab);
    private void OpenCommandPalette(PaletteMode mode = PaletteMode.All, IReadOnlyList<PaletteCommand>? commands = null)
        => Palette.Open(mode, commands);

    /// <summary>いま焦点のあるペインで選んでいる文字列（ターミナル→エディタの順）。焦点がどちらにも無ければ null
    /// ——見えていない裏のタブの選択を勝手に持ち込まない。</summary>
    private string? SelectionForPaletteSeed() {
        if ((TerminalPane.IsKeyboardFocusWithin || _focusedRegion?.Pane == PaneKind.Terminal)
            && _activeTerminalTab is { } terminal && terminal.View.HasSelection)
            return terminal.View.SelectedText;
        if (IsEditorFocused() && _activeEditorTab is { IsRealized: true } editor && editor.Control.HasSelection)
            return editor.Control.SelectedText;
        return null;
    }

    /// <summary>確定（Enter／クリック）で実際に飛ぶ。プレビューで見ていた場所と同じ <see cref="PaletteTarget"/>
    /// を使うので、見えていた行と開いた行がズレない。</summary>
    private async Task OpenPaletteTargetAsync(PaletteTarget target) {
        await OpenFileInNewEditorTabAsync(target.FullPath);
        if (_activeEditorTab is { IsRealized: true } tab) {
            if (target.Line > 0)
                tab.Control.NavigateTo(target.Line - 1, Math.Max(0, target.Column - 1));
            if (!string.IsNullOrEmpty(target.Highlight))
                tab.Control.HighlightSearch(target.Highlight);
        }
        FocusPane(sk0ya.Loomo.Core.Files.BinaryFileDetector.IsBinary(target.FullPath) ? PaneKind.EditorSupport : PaneKind.Editor);
    }

    private void OnPaletteOverlaySizeChanged(object sender, SizeChangedEventArgs e) => Palette.OnOverlaySizeChanged();
    private void OnPaletteSelectionChanged(object sender, SelectionChangedEventArgs e) => Palette.ShowPreview();
    private void OnPaletteTextChanged(object sender, TextChangedEventArgs e) => Palette.Refilter();
    private void OnPaletteInputKeyDown(object sender, KeyEventArgs e) => e.Handled = Palette.OnInputKey(e.Key);
    private void OnPaletteBackgroundMouseDown(object sender, MouseButtonEventArgs e) => Palette.Close(refocusPane: true);
    private void OnPaletteBoxMouseDown(object sender, MouseButtonEventArgs e) => e.Handled = true;
    /// <summary>行の右クリック：その操作にキーを割り当てる一覧へ（Ctrl+Enter と同じ・§24.126）。</summary>
    private void OnPaletteItemRightClick(object sender, MouseButtonEventArgs e) {
        if (sender is ListBoxItem { DataContext: PaletteCommand command } item) {
            e.Handled = true;
            item.IsSelected = true;
            Palette.OfferKeyAssignment(command);
        }
    }
    private void OnPaletteItemClick(object sender, MouseButtonEventArgs e) {
        if (sender is ListBoxItem { DataContext: PaletteCommand command }) {
            e.Handled = true;
            Palette.Execute(command);
        }
    }

    private List<PaletteCommand> BuildPaletteCommands() {
        var list = new List<PaletteCommand>();
        string? Sc(string id) => _keybindings.For(id)?.Format();
        // モードは「行き先」を出す（トグル1本だと、いまどこに居るかを覚えていないと押せない）。
        if (_dockActive)
            list.Add(new("並べ方", "分割にする（複数の画面を並べる）", ExitDockMode));
        else
            list.Add(new("並べ方", "ドックにする（道具を下と右の領域へ）", EnterDockMode));
        // 「部屋に出す／しまう」はタイルの話。ドックでは同じ操作が「その領域の1枚にする／畳む」に
        // なるので、ここで読み替える——タイルの木をそのまま触ると、見えているのは中央なのに
        // 畳まれるのは裏の木で、押しても何も起きない操作になる（中央も選べなくなる）。
        foreach (var kind in PaneOrderForMode()) {
            var target = kind;
            list.Add(new("移動", $"{PaneLabel(target)} へ", () => {
                if (!_dockActive)
                    SetPaneVisible(target, true);
                FocusPane(target);   // ドックは FocusPane が畳んである面をその領域へ出す
            }));
        }
        foreach (var kind in PaneOrderForMode()) {
            var target = kind;
            list.Add(new("ペイン", $"{PaneLabel(target)} の表示を切替", () => {
                if (_dockActive)
                    ToggleDockPane(target);
                else
                    SetPaneVisible(target, !IsPaneVisible(target));
            }));
        }
        // パレットの中で探し方を切り替える口（プレフィックスを知らなくても辿り着けるように）。
        if (TerminalSessions.ClosedTerminalCount() is var closedTerminals and > 0)
            list.Add(new("ターミナル", $"閉じたターミナルを開き直す（{closedTerminals}）", TerminalSessions.ReopenClosedTerminalTab,
                Sc("terminal.reopenClosed"), "terminal.reopenClosed"));
        if (_activeTerminalTab is not null) {
            list.Add(new("ターミナル", "コピーモード：ターミナルの出力をキーボードで選んでコピー（Ctrl+Shift+X）", EnterTerminalCopyMode,
                Sc("terminal.copyMode"), "terminal.copyMode"));
            list.Add(new("ターミナル", "画面のパス・URL を札の文字で選ぶ（Ctrl+Shift+Space）", EnterTerminalQuickSelect,
                Sc("terminal.quickSelect"), "terminal.quickSelect"));
        }
        list.Add(new("Git", _settings.Editor.ShowCaretLineBlame
                ? "カーソル行の最終更新（blame）を隠す" : "カーソル行の最終更新（blame）を行末に表示する",
            ToggleCaretLineBlame, Sc("git.toggleCaretLineBlame"), "git.toggleCaretLineBlame"));
        list.Add(new("Git", "消えたファイルを探す…", DeletedFiles.Open, Sc("git.findDeletedFiles"), "git.findDeletedFiles"));
        list.Add(new("Git", "消したワークツリーを戻す…", RemovedWorktrees.Open, Sc("git.restoreWorktree"), "git.restoreWorktree"));
        list.Add(new("ワークスペース", "削除したワークスペースを戻す…", RemovedWorkspaces.Open,
            Sc("workspace.restoreRemoved"), "workspace.restoreRemoved"));
        list.Add(new("Git", "クリップボードのパッチを当てる", () => _ = _vm.GitPanel.ApplyPatchFromClipboardCommand.ExecuteAsync(null),
            Id: "git.applyPatchFromClipboard"));
        list.Add(new("Git", "ファイルのパッチを当てる…", () => _ = _vm.GitPanel.ApplyPatchFromFileCommand.ExecuteAsync(null),
            Id: "git.applyPatchFromFile"));
        if (Palette.History.Entries.Count > 0)
            list.Add(new("パレット", "最近使ったコマンドの記録を消す", Palette.History.Clear));
        list.Add(new("移動", "ファイルを検索して開く", () => OpenCommandPalette(PaletteMode.File),
            Sc("palette.goToFile"), "palette.goToFile"));
        list.Add(new("移動", "テキストを検索して開く", () => OpenCommandPalette(PaletteMode.Text),
            Sc("palette.goToText"), "palette.goToText"));
        list.Add(new("移動", "シンボルを検索して開く", () => OpenCommandPalette(PaletteMode.Symbol),
            Sc("palette.goToSymbol"), "palette.goToSymbol"));
        list.Add(new("移動", "現在のファイルの行へ移動", () => OpenCommandPalette(PaletteMode.Line),
            Sc("palette.goToLine"), "palette.goToLine"));
        list.Add(new("検索", "検索を開く／検索対象を次へ切り替え", OpenOrCycleSearch,
            Sc("pane.search"), "pane.search"));
        list.Add(new("検索", "次の検索対象へ切り替え", () => CycleSearchScope(+1),
            Sc("search.nextScope"), "search.nextScope"));
        list.Add(new("検索", "前の検索対象へ切り替え", () => CycleSearchScope(-1),
            Sc("search.previousScope"), "search.previousScope"));
        AddSearchScopeCommand(list, "テキスト", SearchScope.Text);
        AddSearchScopeCommand(list, "ファイル", SearchScope.FileName);
        AddSearchScopeCommand(list, "ターミナル", SearchScope.Terminal);
        AddSearchScopeCommand(list, "クラス", SearchScope.Class);
        AddSearchScopeCommand(list, "シンボル", SearchScope.Symbol);
        list.Add(new("ナビゲーション", "前にいた場所へ戻る", () => { _ = Locations.NavigateEditorLocationAsync(back: true); },
            Sc("nav.back"), "nav.back"));
        list.Add(new("ナビゲーション", "戻る前の場所へ進む", () => { _ = Locations.NavigateEditorLocationAsync(back: false); },
            Sc("nav.forward"), "nav.forward"));
        list.Add(new("ナビゲーション", "最後に編集した場所へ", Locations.GoToLastEditLocation,
            Sc("nav.lastEditLocation"), "nav.lastEditLocation"));
        list.Add(new("ナビゲーション", "最近のファイル", Locations.OpenRecentFilesOrToggle, Sc("nav.recentFiles"), "nav.recentFiles"));
        list.Add(new("ナビゲーション", "最近の場所", () => { _ = Locations.OpenRecentLocationsAsync(); },
            Sc("nav.recentLocations"), "nav.recentLocations"));
        list.Add(new("ナビゲーション", "テスト⇔実装を行き来する", () => { _ = Locations.GoToRelatedTestAsync(); },
            Sc("nav.relatedTest"), "nav.relatedTest"));
        list.Add(new("ナビゲーション", "ファイル構造（宣言の一覧）", () => { _ = Locations.OpenFileStructureAsync(); },
            Sc("nav.fileStructure"), "nav.fileStructure"));
        list.Add(new("問題", "表示中の問題を抜粋タブで開く",
            () => CurrentProblems().OpenDisplayedAsExcerptsCommand.Execute(null),
            Sc("problems.openAsExcerpts"), "problems.openAsExcerpts"));
        list.Add(new("ターミナル", "最近のコマンドを選び直す", TerminalRecentCommands.OpenRecentTerminalCommands,
            Sc("terminal.recentCommands"), "terminal.recentCommands"));
        list.Add(new("ターミナル", "コマンドの出力を前回と比較", TerminalOutputs.OpenComparisons,
            Sc("terminal.compareOutput"), "terminal.compareOutput"));
        list.Add(new("ターミナル", "コマンドの出力をエディタで開く", TerminalOutputs.OpenOutputs,
            Sc("terminal.openOutput"), "terminal.openOutput"));
        list.Add(new("ターミナル", "閉じたターミナルの画面を読む", TerminalArchiveView.Open,
            Sc("terminal.openArchive"), "terminal.openArchive"));
        list.Add(new("タスク", "タスクを実行…", Tasks.Open, Sc("tasks.run"), "tasks.run"));
        // ローカル履歴と NuGet（§36）。
        list.Add(new("ローカル履歴", "ローカル履歴を表示（版 ↔ いまの差分）", LocalHistory.ShowHistory, Sc("localHistory.show"), "localHistory.show"));
        list.Add(new("ローカル履歴", "ローカル履歴から戻す…", LocalHistory.RestoreFromHistory, Sc("localHistory.restore"), "localHistory.restore"));
        list.Add(new("ローカル履歴", "この時点に名前を付けて残す…", LocalHistory.LabelVersion, Sc("localHistory.label"), "localHistory.label"));
        list.Add(new("ローカル履歴", "最近の変更（全ファイル）", LocalHistory.ShowRecent, Sc("localHistory.recent"), "localHistory.recent"));
        list.Add(new("ローカル履歴", "削除したファイルを復元", LocalHistory.RestoreDeletedFile, Sc("localHistory.restoreDeleted"), "localHistory.restoreDeleted"));
        list.Add(new("GitHub", "GitHub: プルリクエスト（読む・差分・ワークツリー・レビュー）", GitHub.OpenPullRequests,
            Sc("github.pullRequests"), "github.pullRequests"));
        list.Add(new("GitHub", "GitHub: Issue（読む・コメント）", GitHub.OpenIssues, Sc("github.issues"), "github.issues"));
        list.Add(new("Azure DevOps", "Azure DevOps: プルリクエスト（読む・差分・ワークツリー）", AzurePullRequests.OpenPullRequests,
            Sc("azure.pullRequests"), "azure.pullRequests"));
        list.Add(new("Claude Code", "動いている Claude Code の一覧（あなたの番を先に）", ClaudeAgents.Open, Sc("claude.agents"), "claude.agents"));
        list.Add(new("Claude Code", "あなたの番の Claude Code へ移る（承認・質問 → 返事 → 終わった）", ClaudeAgents.GoToNextWaiting, Sc("claude.nextWaiting"), "claude.nextWaiting"));
        list.Add(new("Claude Code", "Claude Code のセッションを再開…", ClaudeHooks.OpenSessions, Sc("claude.resumeSession"), "claude.resumeSession"));
        list.Add(new("Claude Code", "Claude Code のセッションを枝分かれさせて開く…（元の会話は残る）", ClaudeHooks.OpenSessionsToFork,
            Sc("claude.forkSession"), "claude.forkSession"));
        list.Add(new("Claude Code", "Claude Code の会話を中身で探す…", ClaudeConversations.Open, Sc("claude.searchConversations"), "claude.searchConversations"));
        list.Add(new("Claude Code", "Claude の変更を Diff で見る…（この会話で触った場所を選ぶ）", ClaudeChanges.OpenPalette,
            Sc("claude.showChanges"), "claude.showChanges"));
        list.Add(new("Claude Code", "Claude Code のフックを設定（承認待ち・セッションを Loomo へ知らせる）", ClaudeHooks.Install,
            Sc("claude.installHooks"), "claude.installHooks"));
        list.Add(new("Claude Code", "Claude Code のフックを外す", ClaudeHooks.Uninstall, Sc("claude.uninstallHooks"), "claude.uninstallHooks"));
        list.Add(new("Claude Code", "Claude 接続の状態（フック・窓口・登録・添える知らせ）", ClaudeStatus.Open, Sc("claude.status"), "claude.status"));
        list.Add(new("Loomo", "定義を書き出す（Viewer・見どころ・言いつけ。許しは含めない）", Definitions.ExportLoomoDefinitions, null, "definitions.export"));
        list.Add(new("Loomo", "定義を取り込む（書き出したフォルダーから・許しは PC ごと）", Definitions.ImportLoomoDefinitions, null, "definitions.import"));
        list.Add(new("Claude Code", "Claude への指摘を書く（カーソルの行に宛てて、次の頼みごとに添える）", LoomoMcp.WriteReviewNote,
            Sc("claude.reviewNote"), "claude.reviewNote"));
        list.Add(new("エディタ", "この場所へのリンクをコピー（loomo://）", () => SelectionActions.CopyLocationLink(),
            Sc("editor.copyLocationLink"), "editor.copyLocationLink"));
        list.Add(new("ペイン", "直前のペインへフォーカス（もう一度で元へ）", FocusPreviousPane,
            Sc("pane.focus.previous"), "pane.focus.previous"));
        list.Add(new("文字コード", "文字コードを調べる（BOM・改行・見えない文字・文字化け）", EncodingInspection.InspectActiveFileEncoding,
            Sc("editor.inspectEncoding"), "editor.inspectEncoding"));
        list.Add(new("タスク", "既定のビルドタスクを実行", Tasks.RunDefaultBuild,
            Sc("tasks.runDefaultBuild"), "tasks.runDefaultBuild"));
        if (_tasks?.ActiveWatch is { } watch)
            list.Add(new("タスク", $"watch タスク「{watch.Label}」の追跡をやめる", Tasks.StopWatching));
        list.Add(new("軌跡", "いまの地点にしおりを付ける", () => RoomTrail.BookmarkTrailEntry(_vm.Trail.CurrentEntry),
            Sc("trail.bookmark"), "trail.bookmark"));
        list.Add(new("軌跡", "しおり一覧", RoomTrail.OpenTrailBookmarks, Sc("trail.bookmarks"), "trail.bookmarks"));
        list.Add(new("軌跡", "この日のまとめ", Away.ShowTrailDay, Sc("trail.daySummary"), "trail.daySummary"));
        list.Add(new("軌跡", "留守中のまとめをもう一度表示", Away.Reshow, Sc("trail.reshowAway"), "trail.reshowAway"));
        list.Add(new("Claude Code", "Loomo の道具（MCP）を Claude Code に登録するコマンドをコピー", LoomoMcp.CopyRegistrationCommand));
        // 生えるViewer（§44.2）：置いてあるViewerを開く・生やす頼みごとの下書き。
        list.Add(new("Viewer", "Viewerを生やす頼みごとの下書きをコピー", Viewers.CopyGrowPrompt));
        foreach (var (title, open) in Viewers.PaletteEntries())
            list.Add(new("Viewer", title, open));
        // 動きで読む（§44.3）・言いつけ（§44.4）。
        list.Add(new("動き", "動きを開く（変更を、行ではなく前と後の動きで読む）", () => OpenViewer("motion")));
        list.Add(new("動き", "動き：いま録る", MotionOrders.RecordNow));
        list.Add(new("動き", "動き：見どころを編集", MotionOrders.EditProbes));
        list.Add(new("動き", "動き：見どころを許す", MotionOrders.ApproveProbes));
        list.Add(new("言いつけ", "言いつけを開く（盆から採る・捨てる）", () => OpenViewer("orders")));
        list.Add(new("軌跡", "軌跡の展開ビューを開く／閉じる", RoomTrail.ToggleTrailExpanded, Sc("trail.toggleExpanded"), "trail.toggleExpanded"));
        list.Add(new("タブ", "新しいターミナルタブ", () => OnTerminalNewTab(this, new RoutedEventArgs()), Sc("tab.newTerminal"), "tab.newTerminal"));
        list.Add(new("タブ", "新しいエディタタブ", () => OnEditorNewTab(this, new RoutedEventArgs()), Sc("tab.newEditor"), "tab.newEditor"));
        list.Add(new("タブ", "新しいブラウザタブ", () => BrowserRoom.OnBrowserNewTab(this, new RoutedEventArgs()), Sc("tab.newBrowser"), "tab.newBrowser"));
        if (_activeBrowserTab is not null) {
            list.Add(new("ブラウザ", "ページのリンクをコピー（Markdown / HTML）", BrowserRoom.CopyActiveBrowserLink, Sc("browser.copyLink"), "browser.copyLink"));
            list.Add(new("ブラウザ", "ページの URL をコピー", BrowserRoom.CopyActiveBrowserUrl, Sc("browser.copyUrl"), "browser.copyUrl"));
            // 見えている画面に印を付けて Claude Code へ（§24.110）。Claude Code が動いているタブがあるときだけ出す。
            if (ClaudeInput.ClaudeTab() is not null)
                list.Add(new("Claude Code", "ブラウザの画面に印を付けて Claude Code へ渡す（@参照・送信はしない）",
                    () => _ = BrowserScreen.HandBrowserScreenToClaudeAsync(), Sc("claude.browserScreen"), "claude.browserScreen"));
            // 設定から足したスクリプトのコマンド（§24.106）。
            foreach (var script in _settings.BrowserScripts) {
                var id = script.Id;
                list.Add(new("ブラウザ", CommandCatalog.BrowserScriptTitle(script), () => _ = BrowserRoom.RunBrowserScriptCommandAsync(id), Sc(id), id));
            }
        }
        // 意味的な選択（§24.9）。キー・右クリックメニューと同じ実装へ入る（§31.2 原則6）。
        list.Add(new("エディタ", "現在のファイルを保存", SaveActiveEditor, Sc("editor.save"), "editor.save"));
        list.Add(new("エディタ", "選択を意味的に広げる", SemanticSelection.ExpandSemanticSelection, Sc("editor.selection.expand"), "editor.selection.expand"));
        list.Add(new("エディタ", "選択を1段戻す", SemanticSelection.ShrinkSemanticSelection, Sc("editor.selection.shrink"), "editor.selection.shrink"));
        if (Emmet.SyntaxFor(_activeEditorTab?.PeekFilePath) is not null)
        {
            list.Add(new("エディタ", "Emmet: 略記を展開", EmmetEditing.ExpandEmmetAbbreviation, Sc("editor.emmet.expand"), "editor.emmet.expand"));
            list.Add(new("エディタ", "Emmet: 選択を略記で囲む…", EmmetEditing.WrapWithEmmetAbbreviation, Sc("editor.emmet.wrap"), "editor.emmet.wrap"));
        }
        if (_activeEditorTab is { IsRealized: true } lspTab && lspTab.Control.FilePath is { Length: > 0 })
        {
            // 定義・参照・名前変更などの言語サーバー操作はパレットから引ける（§36）。
            foreach (var descriptor in LspEditorCommandCatalog.All)
            {
                var id = descriptor.Id;
                list.Add(new("エディタ", descriptor.Title, () => ExecuteLspEditorCommand(id), Sc(id), id));
            }
        }
        if (HttpRequests.CanSendFromActiveTab)
            list.Add(new("エディタ", "HTTP: カーソル位置のリクエストを送る",
                HttpRequests.SendAtCaret, Sc("http.sendAtCaret"), "http.sendAtCaret"));
        // 固まったときの逃げ道。ヘッダーの ↻ と同じ実装（ペインが舞台に無い・袖にいても引ける口として）。
        if (_editorSupport.Source is not null)
            list.Add(new("プレビュー", "EditorSupport の表示を作り直す（固まった・描かれないとき）", SupportPane.RebuildEditorSupport));
        if (_vm.Tabs.Shelf.HasItems)
            list.Add(new("タブ", $"棚のタブをすべて戻す（{_vm.Tabs.Shelf.Count} 件）",
                () => _vm.Tabs.Shelf.RestoreAllCommand.Execute(null)));
        list.Add(new("サイドバー", "エクスプローラ", () => _vm.ShowExplorerCommand.Execute(null), Sc("sidebar.explorer"), "sidebar.explorer"));
        list.Add(new("サイドバー", "タブ一覧を開閉", () => _vm.ShowTabsCommand.Execute(null), Sc("sidebar.tabs"), "sidebar.tabs"));
        list.Add(new("サイドバー", "Git", () => _vm.ShowGitCommand.Execute(null), Sc("sidebar.git"), "sidebar.git"));
        list.Add(new("ワークスペースのタブ", "動いているもの", () => _boxed?.Command(BoxCommand.ShowRunning), Sc("sidebar.running"), "sidebar.running"));
        list.Add(new("ワークスペースのタブ", "自分の Work Items（Azure DevOps）", () => _boxed?.Command(BoxCommand.ShowWorkItems), Sc("room.workItems"), "room.workItems"));
        list.Add(new("ワークスペースのタブ", "ファイル一覧", () => _boxed?.Command(BoxCommand.ShowFiles), Sc("pane.files"), "pane.files"));
        list.Add(new("ワークスペースのタブ", "Grabble", () => _boxed?.Command(BoxCommand.ShowGrabble), Sc("pane.grabble"), "pane.grabble"));
        list.Add(new("サイドバー", "設定", () => _vm.ShowSettingsCommand.Execute(null), Sc("sidebar.settings"), "sidebar.settings"));
        list.Add(new("サイドバー", "外観（テーマ）", () => _vm.ShowAppearanceCommand.Execute(null), Sc("sidebar.appearance"), "sidebar.appearance"));
        list.Add(new("外観", "カラーテーマを選ぶ", () => ThemePicker.Open(), Sc("appearance.pickTheme"), "appearance.pickTheme") { Keywords = "theme color テーマ 配色" });
        list.Add(new("サイドバー", "キーボードショートカット", () => _vm.ShowKeyboardSettingsCommand.Execute(null)));
        list.Add(new("サイドバー", "エクスプローラで現在のファイルを選択（同期）", RevealActiveFileInFolderTree, Sc("explorer.revealActiveFile"), "explorer.revealActiveFile"));
        foreach (var workspace in _vm.Workspaces.Workspaces.Where(w => !w.IsActive)) {
            var target = workspace;
            list.Add(new("ワークスペース", $"切替: {target.Name}", () => _ = _vm.Workspaces.ActivateWorkspaceAsync(target)));
        }
        // キーでしか引けなかった操作（ズーム・分割・配置の回転・次の問題・ブラウザの戻る…）をカタログから足す。
        list.AddRange(PaletteCatalogCommands.Missing(CommandCatalog.All, list,
            id => CommandActions.GetValueOrDefault(id), IsCatalogCommandAvailable, Sc).ToList());
        // 最近のコマンド（§24.20）はここに混ぜない。「$」の探し方（PaletteMode.Terminal）で別に引く。
        return list;
    }

    /// <summary>カタログから足す操作を、いま出してよいか。対象が無くて押しても何も起きない行は出さない。</summary>
    private bool IsCatalogCommandAvailable(string id) => id switch {
        _ when id.StartsWith("browser.", StringComparison.Ordinal) => _activeBrowserTab is not null,
        "tab.moveLeft" or "tab.moveRight" => FocusedTabPane() is not null,
        "tab.untile" => TiledPane() is not null,
        "claude.sendLocation" => _activeEditorTab is { IsRealized: true } tab && tab.Control.FilePath is { Length: > 0 },
        "editor.pasteFromHistory" => _activeEditorTab is { IsRealized: true },
        _ when EditorCommandCatalog.Contains(id) => EditorCommands.IsAvailable(id),
        _ => true,
    };

    private void AddSearchScopeCommand(List<PaletteCommand> list, string label, SearchScope scope)
    {
        var id = PaletteSearchScopePolicy.KeybindingId(scope);
        list.Add(new("検索", $"検索対象を{label}にする", () => OpenSearch(scope),
            _keybindings.For(id)?.Format(), id));
    }
}
