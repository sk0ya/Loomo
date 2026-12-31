using sk0ya.Loomo.Core.Files;

namespace sk0ya.Loomo.App.Views;
/// <summary>ShellWindow: ターミナル／エディタのタブ管理（作成・選択・クローズ・プレビュータブ）</summary>
public partial class ShellWindow {
    /// <summary>共有のステータスバーは全エディタが書き込める。タブ切替後、裏タブの再ペアレントやレイアウトが古い内容で
    /// 上書きするので、Background 優先度でもう一度揃える。</summary>
    private void SyncSharedStatusBar(EditorTab tab) {
        if (!tab.IsRealized)
            return;
        tab.Control.SyncStatusBar();
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => {
            if (ReferenceEquals(_activeEditorTab, tab) && tab.IsRealized)
                tab.Control.SyncStatusBar();
        }));
    }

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
        UiStallTrace.Note("terminal-tab");
        _terminalViews?.Activate(id, focusView);
        profile?.Lap("terminal.views");
        _tabs.MarkActive(tab);   // 見た時刻・選んでいるタブ・Ctrl+Tab の並び（§24.44・§24.65）
        _terminal.Attach(tab.View);
        profile?.Lap("terminal.serviceAttach");
        if (Directory.Exists(tab.View.WorkingDirectory))
            _terminal.SetWorkingDirectory(tab.View.WorkingDirectory);
        profile?.Lap("terminal.cwd");
        _vm.Tabs.SetActive(TabEntryKind.Terminal, id);
        profile?.Lap("terminal.tabVm");
        SaveActiveWorkspaceSnapshot();
        profile?.Lap("terminal.bookkeeping");
    }
    private void SetActiveTerminalTab(TerminalTab tab) {
        _tabs.MarkActive(tab);
        _terminal.Attach(tab.View);
        if (Directory.Exists(tab.View.WorkingDirectory))
            _terminal.SetWorkingDirectory(tab.View.WorkingDirectory);
        _vm.Tabs.SetActive(TabEntryKind.Terminal, tab.Id);
    }
    private async Task CloseTerminalTabAsync(Guid id) {
        if (DetachedTerminalItem(id) is { } detached) {
            Detached.WindowOf(detached)?.RemoveItem(detached, dispose: true);   // 後片付けは窓の × と同じ道
            return;
        }
        var index = _terminalTabs.FindIndex(t => t.Id == id);
        if (index < 0)
            return;
        var wasActive = _activeTerminalTab?.Id == id;
        var tab = _terminalTabs[index];
        // シェルの片付けは待ちを挟むので、並びから外すのを先に済ませる。後にすると、待つ間にもう一度閉じられたり
        // ワークスペースが切り替わったりして index が別のタブ（か範囲の外）を指し、預けたシェルまで殺す。
        ViewportTree.Detach(tab.View);
        _terminalTabs.RemoveAt(index);
        _vm.Tabs.Remove(TabEntryKind.Terminal, id);
        _terminalViews?.RemoveTab(id);
        ForgetTerminal(id);
        var ending = EndTerminalAsync(tab);   // 預け先のワークスペースは、ここで（次のタブを前に出す前に）決まる
        CompleteTerminalRemoval(index, wasActive);
        await ending;
    }
    /// <summary>閉じるタブのシェルを、殺さずにしばらく預ける（§24.41）。預けられなかったら（常駐でない・繋いでいない）従来どおり殺す。</summary>
    private async Task EndTerminalAsync(TerminalTab tab) {
        var parked = await TerminalSessions.TryParkTerminalAsync(tab);
        ViewportTree.Detach(tab.View);
        await tab.View.CloseAsync();
        if (!parked)
            TerminalSessions.KillPersistentTerminal(tab.Id);
    }
    /// <summary>閉じたタブの記憶（状態・最近のコマンド・Claude の変更の札）を捨てる。</summary>
    private void ForgetTerminal(Guid id) {
        PaneActivity.Forget(id);
        TerminalRecentCommands.ForgetTerminalRecentCommands(id);
        TerminalStatus.Forget(id);
        _vm.ClaudeChanges.Dismiss(id);
        ClaudeChanges.Forget(id);
        TerminalSessions.ForgetShell(id);
    }
    /// <summary>並びから抜けたあと（閉じた・別ウィンドウへ移した）、次のタブを前に出す。最後の 1 枚だったら新しいタブを立てる。</summary>
    private void CompleteTerminalRemoval(int index, bool wasActive, bool focus = true)
        => PaneTabTransferCoordinator.CompleteRemoval(
            _terminalTabs, t => t.Id, _terminalViews, index, wasActive,
            id => ActivateTerminalTab(id, focusView: focus),
            focusedId => {
                if (_terminalTabs.FirstOrDefault(t => t.Id == focusedId) is { } focused)
                    SetActiveTerminalTab(focused);
            },
            () => {
                var startDir = _activeWorkspace?.RootPath ?? _terminal.CurrentDirectory;
                var newTab = CreateTerminalTab(startDir);
                _terminalTabs.Add(newTab);
                _vm.Tabs.AddTerminalTab(newTab.Id, "Terminal", false);
                ActivateTerminalTab(newTab.Id, focusView: focus);
            },
            t => t.LastSeenUtc);
    private void ActivateEditorTab(
        Guid id, WorkspaceSwitchProfiler? profile = null, bool focusView = true) {
        var tab = _editorTabs.FirstOrDefault(t => t.Id == id);
        if (tab is null)
            return;
        FlushDeferredEditorActivation();
        _editorViews?.Activate(id, focusView);
        profile?.Lap("editor.views");
        _tabs.MarkActive(tab);   // 見た時刻・選んでいるタブ・Ctrl+Tab の並び・棚（§24.29・§24.65）
        _editor.Attach(tab.Control);
        profile?.Lap("editor.serviceAttach");
        _vm.Tabs.SetActive(TabEntryKind.Editor, id);
        profile?.Lap("editor.tabVm");
        SyncSharedStatusBar(tab);
        SupportPane.SwitchEditorSupportSource(tab);
        profile?.Lap("editor.support");
        RoomTrail.RecordTrailEditorTab(tab);
        OnActiveEditorFileChanged(tab);
        SaveActiveWorkspaceSnapshot();
        profile?.Lap("editor.bookkeeping");
    }
    private void SetActiveEditorTab(EditorTab tab) {
        FlushDeferredEditorActivation();
        _tabs.MarkActive(tab);
        _editorViews?.MarkFocused(tab.Id);   // 並べて映しているなら、その区画を選ぶ（§24.131）
        _editor.Attach(tab.Control);
        _vm.Tabs.SetActive(TabEntryKind.Editor, tab.Id);
        SyncSharedStatusBar(tab);
        SupportPane.SwitchEditorSupportSource(tab);
        RoomTrail.RecordTrailEditorTab(tab);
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
        _vm.Problems.CurrentFilePath = filePath;
        // 読み込みを伴わないタブ活性化ぶんの再送（読み込みを伴う経路は LoadEditorFile が受け持つ）。
        // 同じ内容なら Editor 側が no-op にするので、重複して送っても害はない。
        if (tab.IsRealized) {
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
            SupportPane.CancelPendingUpdate();
            SupportPane.DetachEditorSupportSource();
            _editorSupport.IsPinned = false;
            SupportPane.UpdateEditorSupportPinToggle();
        }
        ExcerptTabs.DisposeExcerptTab(id);
        EditorPositions.RememberEditorPosition(tab);   // 開き直したとき前回の行へ戻れるように
        if (tab.IsRealized) {
            UndoHistory.SaveUndoHistory(tab.Control);   // 開き直したとき u で戻れるように（§24.96）
            ViewportTree.Detach(tab.Control);
            tab.Control.Dispose();
        }
        if (ReferenceEquals(_previewEditorTab, tab))
            _previewEditorTab = null;
        if (tab.PeekFilePath is { Length: > 0 } closedPath) {
            _editorSupport.History.Remove(closedPath);
            SupportPane.UpdateEditorSupportNavAffordances();
            EditWait.TabClosed(closedPath);   // EDITOR として開いたファイルなら呼び出し元へ返す（§38.5）
        }
        _editorTabs.RemoveAt(index);
        _vm.Tabs.Remove(TabEntryKind.Editor, id);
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
                SupportPane.InvalidateEditorSupport();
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
        // ツリーは SidebarContainer の直下ではなく、段ごとの区画ホスト（上段／下段）の子として
        // 住む——しかもドラッグで段を移せる。可視の子を探す作りでは同期が黙って効かなくなるので名前で持つ。
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded,
            new Action(() => SidebarFolderTree.RevealPath(path)));
    }
}
