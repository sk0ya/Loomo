using sk0ya.Loomo.Core.Files;

namespace sk0ya.Loomo.App.Views;
/// <summary>ShellWindow: ターミナル／エディタのタブ管理（作成・選択・クローズ・プレビュータブ）</summary>
public partial class ShellWindow {
    private EditorTabActivationPresenter? _editorTabActivationPresenter;
    private EditorTabActivationPresenter EditorTabActivationUi
        => _editorTabActivationPresenter ??= new(Dispatcher, () => _activeEditorTab);

    private void OnTerminalNewTab(object sender, RoutedEventArgs e) {
        var startDir = WorkspaceSessionCoordinator.ResolveWorkingDirectory(
            _activeTerminalTab?.View.WorkingDirectory,
            _activeWorkspace?.RootPath ?? _terminal.CurrentDirectory) ?? _terminal.CurrentDirectory;
        var tab = CreateTerminalTab(startDir, focusOnStart: true);
        _terminalTabs.Add(tab);
        _vm.Tabs.AddTerminalTab(tab.Id, $"Terminal {CurrentTerminalWorkspace.NextTabNumber++}", false);
        ActivateTerminalTab(tab.Id);
        SaveActiveWorkspaceSnapshot();
    }
    private void OnSidebarTabRenameRequested(object? sender, TabEntryViewModel entry)
        => RenameTerminalTab(entry.Id);
    /// <summary>ターミナルタブに名前を付ける（TABS／ペインヘッダーの右クリック）。名前はシェルのタイトルを
    /// 置き換えず前に並ぶ——実行中のコマンドなど、シェルが見出しで伝えていることは名前を付けても見え続ける。
    /// 空で OK すると名前を外す。</summary>
    private void RenameTerminalTab(Guid id) {
        var tab = _terminalTabs.FirstOrDefault(t => t.Id == id);
        if (tab is null)
            return;
        var name = InputDialog.Prompt(this, "ターミナルタブの名前",
            "このタブの名前を入力してください（空にすると名前を外します）",
            tab.CustomName ?? "", allowEmpty: true);
        if (name is null)
            return;
        tab.CustomName = _vm.Tabs.RenameTerminalTab(tab.Id, name, TerminalHeaderWithAgentMark(tab.Id, tab.View.HeaderTitle));
    }
    /// <summary>ターミナルタブにメモを付ける（§24.73・TABS／ペインヘッダーの右クリック）。空で OK すると外す。
    /// 名前・色と同じく生きたタブの側に持って保存するので、切替・再起動・閉じて開き直す・切り離しのどれでも残る。</summary>
    private void EditTerminalTabNote(Guid id) {
        var tab = _terminalTabs.FirstOrDefault(t => t.Id == id);
        if (tab is null)
            return;
        var note = InputDialog.Prompt(this, "ターミナルタブのメモ",
            "このタブの覚え書き（何のためのタブか・何を待っているか）。空にするとメモを外します",
            tab.Note ?? "", allowEmpty: true, multiline: true);
        if (note is null)
            return;
        tab.Note = _vm.Tabs.SetTerminalTabNote(tab.Id, note);
        SaveActiveWorkspaceSnapshot();
    }
    /// <summary>ターミナルタブの色（§24.63）を生きたタブの側へ写して保存する。名前と同じく、ワークスペース切替で TABS の行が
    /// 作り直されても残るように。</summary>
    private void OnSidebarTabColorChanged(object? sender, TabEntryViewModel entry) {
        if (_terminalTabs.FirstOrDefault(t => t.Id == entry.Id) is not { } tab)
            return;
        tab.ColorKey = entry.ColorKey;
        SaveActiveWorkspaceSnapshot();
    }
    private TerminalWorkspaceTabs CurrentTerminalWorkspace
        => _tabs.CurrentTerminalWorkspace;
    private EditorWorkspaceTabs CurrentEditorWorkspace
        => _tabs.CurrentEditorWorkspace;
    private void ActivateTerminalTab(
        Guid id, WorkspaceSwitchProfiler? profile = null, bool focusView = true) {
        var tab = _terminalTabs.FirstOrDefault(t => t.Id == id);
        if (tab is null)
            return;
        _terminalViews?.Activate(id, focusView);
        profile?.Lap("terminal.views");
        tab.LastSeenUtc = DateTime.UtcNow;   // 閉じたときの戻り先（§24.44）
        TabSwitcher.Touch(TabEntryKind.Terminal, id);   // Ctrl+Tab の並び（§24.65）
        _activeTerminalTab = tab;
        CurrentTerminalWorkspace.ActiveTabId = id;
        _terminal.Attach(tab.View);
        profile?.Lap("terminal.serviceAttach");
        if (Directory.Exists(tab.View.WorkingDirectory))
            _terminal.SetWorkingDirectory(tab.View.WorkingDirectory);
        profile?.Lap("terminal.cwd");
        _vm.Tabs.ActivateTerminalTab(id);
        profile?.Lap("terminal.tabVm");
        RecordTrailTerminalTab(tab);
        SaveActiveWorkspaceSnapshot();
        ClaudeHooks.RefreshContext();
        RequestTerminalSupportRefresh();
        profile?.Lap("terminal.bookkeeping");
    }
    private void SetActiveTerminalTab(TerminalTab tab) {
        tab.LastSeenUtc = DateTime.UtcNow;
        TabSwitcher.Touch(TabEntryKind.Terminal, tab.Id);
        _activeTerminalTab = tab;
        CurrentTerminalWorkspace.ActiveTabId = tab.Id;
        _terminal.Attach(tab.View);
        if (Directory.Exists(tab.View.WorkingDirectory))
            _terminal.SetWorkingDirectory(tab.View.WorkingDirectory);
        _vm.Tabs.ActivateTerminalTab(tab.Id);
        RecordTrailTerminalTab(tab);
        ClaudeHooks.RefreshContext();
        RequestTerminalSupportRefresh();
    }
    private async Task CloseTerminalTabAsync(Guid id) {
        var index = _terminalTabs.FindIndex(t => t.Id == id);
        if (index < 0)
            return;
        var wasActive = _activeTerminalTab?.Id == id;
        var tab = _terminalTabs[index];
        // 殺さずにしばらく預ける（§24.41）。預けられなかったら（常駐でない・繋いでいない）従来どおり殺す。
        var parked = await TryParkTerminalAsync(tab);
        ViewportTree.Detach(tab.View);
        await tab.View.CloseAsync();
        if (!parked)
            KillPersistentTerminal(id);
        _terminalTabs.RemoveAt(index);
        _vm.Tabs.RemoveTerminalTab(id);
        _terminalViews?.RemoveTab(id);
        ForgetTerminalActivity(id);
        TerminalRecentCommands.ForgetTerminalRecentCommands(id);
        TerminalStatus.Forget(id);
        _vm.ClaudeChanges.Dismiss(id);
        ClaudeChanges.Forget(id);
        _terminalShells.TryRemove(id, out _);
        PaneTabTransferCoordinator.CompleteRemoval(
            _terminalTabs, t => t.Id, _terminalViews, index, wasActive,
            id => ActivateTerminalTab(id),
            focusedId => {
                if (_terminalTabs.FirstOrDefault(t => t.Id == focusedId) is { } focused)
                    SetActiveTerminalTab(focused);
            },
            () => {
                var startDir = _activeWorkspace?.RootPath ?? _terminal.CurrentDirectory;
                var newTab = CreateTerminalTab(startDir);
                _terminalTabs.Add(newTab);
                _vm.Tabs.AddTerminalTab(newTab.Id, "Terminal", false);
                ActivateTerminalTab(newTab.Id);
            },
            t => t.LastSeenUtc);
    }
    private void ActivateEditorTab(
        Guid id, WorkspaceSwitchProfiler? profile = null, bool focusView = true) {
        var tab = _editorTabs.FirstOrDefault(t => t.Id == id);
        if (tab is null)
            return;
        _editorViews?.Activate(id, focusView);
        profile?.Lap("editor.views");
        tab.LastSeenUtc = DateTime.UtcNow;   // 見た（棚の判定・§24.29）
        TabSwitcher.Touch(TabEntryKind.Editor, id);   // Ctrl+Tab の並び（§24.65）
        TabShelf.ScheduleShelveOverflow();
        _activeEditorTab = tab;
        CurrentEditorWorkspace.ActiveTabId = id;
        _editor.Attach(tab.Control);
        profile?.Lap("editor.serviceAttach");
        _vm.Tabs.ActivateEditorTab(id);
        profile?.Lap("editor.tabVm");
        EditorTabActivationUi.OnActivated(tab);
        SwitchEditorSupportSource(tab);
        profile?.Lap("editor.support");
        RecordTrailEditorTab(tab);
        OnActiveEditorFileChanged(tab);
        SaveActiveWorkspaceSnapshot();
        profile?.Lap("editor.bookkeeping");
    }
    private void SetActiveEditorTab(EditorTab tab) {
        tab.LastSeenUtc = DateTime.UtcNow;
        TabSwitcher.Touch(TabEntryKind.Editor, tab.Id);
        _activeEditorTab = tab;
        CurrentEditorWorkspace.ActiveTabId = tab.Id;
        _editor.Attach(tab.Control);
        _vm.Tabs.ActivateEditorTab(tab.Id);
        EditorTabActivationUi.OnActivated(tab);
        SwitchEditorSupportSource(tab);
        RecordTrailEditorTab(tab);
        OnActiveEditorFileChanged(tab);
    }
    // アクティブなエディタが指すファイルが変わったときの唯一の評価点。
    // 以前は ActivateEditorTab / SetActiveEditorTab の二本立てで後者にしか評価が無く、しかも
    // 新規タブは Activate→LoadFile の順なので評価時点でパスが未設定だった（設計書 §30.6 P3）。
    // LoadFile の後にもう一度呼べるよう、同じパスの二度目は捨てる。
    private void OnActiveEditorFileChanged(EditorTab tab) {
        ExternalFileChanges.UpdateExternalChangeBar();   // 外で書き換わった未保存のタブなら、上端のバーを出す（§24.57）
        Viewers.NotifyActiveFileChanged(tab.PeekFilePath);   // 出ているViewerへ（§44.2）
        var filePath = tab.IsRealized ? tab.Control.FilePath : tab.PeekFilePath;
        _vm.Debug.Problems.CurrentFilePath = filePath;
        _vm.TsIde.Problems.CurrentFilePath = filePath;
        // 読み込みを伴わないタブ活性化ぶんの再送（読み込みを伴う経路は LoadEditorFile が受け持つ）。
        // 同じ内容なら Editor 側が no-op にするので、重複して送っても害はない。
        if (tab.IsRealized) {
            TestGlyphs.SyncEditorTestGlyphs(tab.Control);
            CodeActionBulb.SyncEditorCodeActionBulb(tab.Control);
        }
        _editorLspNotices.ShowForFile(filePath);
        VimCommands.SyncWorkingDirectory(tab);   // :e :w :r の相対パス・:! の起点を、そのファイルのワークスペースのフォルダーへ
        // エクスプローラの選択を見ているファイルへ。開いている枝の中だけで、フォルダーは開かない。
        // 前のファイルの行が選ばれたまま残ると、ツリーが見ているものを偽る。
        SidebarFolderTree.FollowActiveFile(filePath);
        EditorOutline.OnEditorOutlineFileChanged();   // Editor ペインのアウトラインを見ているファイルへ
        Locations.SeedEditorLocationHistory(tab);
        TabShelf.ForgetShelvedFile(filePath);   // 棚にあるファイルを別の道から開き直した（§24.29）
    }
    private void CloseEditorTab(Guid id) {
        var index = _editorTabs.FindIndex(t => t.Id == id);
        if (index < 0)
            return;
        var wasActive = _activeEditorTab?.Id == id;
        var tab = _editorTabs[index];
        if (ReferenceEquals(_editorSupport.Source, tab)) {
            _editorSupportDebounceTimer?.Stop();
            DetachEditorSupportSource();
            _editorSupport.IsPinned = false;
            UpdateEditorSupportPinToggle();
        }
        DisposeExcerptTab(id);
        EditorPositions.RememberEditorPosition(tab);   // 開き直したとき前回の行へ戻れるように
        if (tab.IsRealized) {
            // 破棄する前に C# 診断（StyleCop／compiler フォールバック）の購読と保持を外す。
            // 外さないと解析中のタスクが Dispose 済みコントロールへ結果を書き戻し、
            // 閉じたファイルの問題も「問題」一覧に残り続ける。
            CSharpDiagnostics.ClearStyleCopPresentation(tab.Control);
            UndoHistory.SaveUndoHistory(tab.Control);   // 開き直したとき u で戻れるように（§24.96）
            ViewportTree.Detach(tab.Control);
            tab.Control.Dispose();
        }
        if (ReferenceEquals(_previewEditorTab, tab))
            _previewEditorTab = null;
        if (tab.PeekFilePath is { Length: > 0 } closedPath) {
            _editorSupport.History.Remove(closedPath);
            UpdateEditorSupportNavAffordances();
            EditWait.TabClosed(closedPath);   // EDITOR として開いたファイルなら呼び出し元へ返す（§38.5）
        }
        _editorTabs.RemoveAt(index);
        _vm.Tabs.RemoveEditorTab(id);
        _editorViews?.RemoveTab(id);
        if (tab.IsRealized)
            _editorDocumentEvents.RaiseClosed(tab.Control);
        PaneTabTransferCoordinator.CompleteRemoval(
            _editorTabs, t => t.Id, _editorViews, index, wasActive,
            id => ActivateEditorTab(id),
            focusedId => {
                if (_editorTabs.FirstOrDefault(t => t.Id == focusedId) is { } focused)
                    SetActiveEditorTab(focused);
            },
            () => {
                var newTab = CreateEditorTab();
                _editorTabs.Add(newTab);
                _vm.Tabs.AddEditorTab(newTab.Id, null, false, false);
                ActivateEditorTab(newTab.Id);
            },
            t => t.LastSeenUtc);
    }
    private void OnFolderTreeEntryRenamed(EntryRenamedEventArgs e) {
        if (e.IsDirectory)
            _vm.Recent.RecordFolder(e.NewPath);
        else
            _vm.Recent.RecordFile(e.NewPath);
        EditorPositions.Store.Move(e.OldPath, e.NewPath, e.IsDirectory);
        foreach (var tab in _editorTabs) {
            var path = tab.PeekFilePath;
            var newPath = EditorTabNavigationPolicy.PathAfterRename(
                path, e.OldPath, e.NewPath, e.IsDirectory);
            if (newPath is not null)
                RebaseEditorTabPath(tab, newPath);
        }
    }
    /// <summary>
    /// 開いたままのタブを新しいパスへ付け替える。<b>バッファの中身（未保存の編集も）はそのまま</b>で、
    /// 名乗るパスだけが変わる。
    /// <para>
    /// バッファの <c>FilePath</c> を直接書くだけでは足りない。拡張子から決まっているもの——
    /// シンタックスハイライトの言語、LSP のドキュメント URI（＝担当サーバーごと変わる）、
    /// 外部変更を見るウォッチャ、相棒ペイン（EditorSupport）の種類——が旧拡張子のまま固まる。
    /// 言語判定はコントロール内部なのでホストからは触れず、<c>RebaseFilePath</c>（Editor 1.0.78）に任せる。
    /// </para>
    /// </summary>
    private void RebaseEditorTabPath(EditorTab tab, string newPath) {
        if (tab.IsRealized) {
            tab.Control.RebaseFilePath(newPath);
            UpdateEditorTab(tab);   // タブ名更新＋スナップショット保存
            ExternalFileChanges.SyncWatches();   // 外部変更の見張りも新しいパスへ（§24.57）
            // 相棒ペインの種類（md プレビュー／CSV 表／コードのアウトライン）は毎回の描画で
            // パスから決め直すので、追従元が自分なら描き直しを1回頼めばよい。
            if (ReferenceEquals(_editorSupport.Source, tab))
                InvalidateEditorSupport();
            if (ReferenceEquals(_activeEditorTab, tab))
                OnActiveEditorFileChanged(tab);   // LSP の促し・問題一覧の対象ファイル
        } else if (tab.Pending is { } pending) {
            pending.FilePath = newPath;
            pending.Title = Path.GetFileName(newPath);
            _vm.Tabs.UpdateEditorTab(tab.Id, newPath, pending.IsModified);
            SaveActiveWorkspaceSnapshot();
        }
    }
    private void OnFolderTreeEntryDeleted(string deletedPath) {
        var affected = EditorTabNavigationPolicy.TabsAffectedByDeletion(_editorTabs, deletedPath);
        if (affected.Count == 0)
            return;
        foreach (var id in affected)
            CloseEditorTab(id);
        SaveActiveWorkspaceSnapshot();
    }
    private void RevealActiveFileInFolderTree() {
        var path = _activeEditorTab?.PeekFilePath;
        if (string.IsNullOrEmpty(path))
            return;
        _vm.RevealExplorerPanel();
        // ツリーは SidebarContainer の直下ではなく、段ごとの区画ホスト（上段／中段）の子として
        // 住む——しかもドラッグで段を移せる。可視の子を探す作りでは同期が黙って効かなくなるので名前で持つ。
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded,
            new Action(() => SidebarFolderTree.RevealPath(path)));
    }
}
