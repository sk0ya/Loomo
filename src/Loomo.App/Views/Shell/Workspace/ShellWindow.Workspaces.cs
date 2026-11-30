namespace sk0ya.Loomo.App.Views;
/// <summary>ShellWindow: ワークスペース切替とスナップショット保存・復元（タブ実体の付け替え）</summary>
public partial class ShellWindow {
    private readonly WorkspaceSwitchRequestCoordinator _workspaceSwitchRequests = new();
    private readonly WorkspaceTransitionGate _workspaceTransition = new();

    private void OnSidebarTabActivated(object? sender, TabEntryViewModel tab) {
        switch (tab.Kind) {
            case TabEntryKind.Terminal:
                EnsurePaneVisibleOrSwapTopLeft(PaneKind.Terminal);
                ActivateTerminalTab(tab.Id);
                break;
            case TabEntryKind.Editor:
                // ファイルを開いたときと同じ判定（EditorSupport が前に出ていれば Editor を割り込ませない）。
                EnsureEditorPaneForOpenedFile(_editorTabs.FirstOrDefault(t => t.Id == tab.Id)?.PeekFilePath);
                ActivateEditorTab(tab.Id);
                break;
            case TabEntryKind.Browser:
                EnsurePaneVisibleOrSwapTopLeft(PaneKind.Browser);
                ActivateBrowserTab(tab.Id);
                break;
            case TabEntryKind.Viewer:
                ActivateViewerTab(tab.Id);
                break;
        }
    }
    // TABS から開く新しいタブ。ペインを持つ側（ペイン内の＋・ショートカット）と違い、そのペインが
    // 見えていないこともあるので、まず出してから開く——開いたのに何も起きないように見せない。
    // エディタは EditorSupport が前に出ていても Editor を出す（空のタブは書くために開くもの）。
    private void OnSidebarTabNewRequested(object? sender, TabEntryKind kind) {
        switch (kind) {
            case TabEntryKind.Terminal:
                EnsurePaneVisibleOrSwapTopLeft(PaneKind.Terminal);
                OnTerminalNewTab(this, new RoutedEventArgs());
                break;
            case TabEntryKind.Editor:
                EnsurePaneVisibleOrSwapTopLeft(PaneKind.Editor);
                OnEditorNewTab(this, new RoutedEventArgs());
                break;
            case TabEntryKind.Browser:
                EnsurePaneVisibleOrSwapTopLeft(PaneKind.Browser);
                OnBrowserNewTab(this, new RoutedEventArgs());
                break;
            case TabEntryKind.Viewer:
                ShowViewerOpenCard();   // 空のタブは作らない：パスを聞くカードを出す
                break;
        }
    }
    private async void OnSidebarTabCloseRequested(object? sender, TabEntryViewModel tab) {
        await CloseSidebarTabsAsync(tab, WorkspaceTabCloseScope.Selected);
    }
    private async void OnSidebarTabCloseOthersRequested(object? sender, TabEntryViewModel tab) {
        await CloseSidebarTabsAsync(tab, WorkspaceTabCloseScope.Others);
    }
    private async void OnSidebarTabCloseAllRequested(object? sender, TabEntryViewModel tab) {
        await CloseSidebarTabsAsync(tab, WorkspaceTabCloseScope.All);
    }
    private async void OnSidebarTabCloseAfterRequested(object? sender, TabEntryViewModel tab) {
        await CloseSidebarTabsAsync(tab, WorkspaceTabCloseScope.After);
    }
    private async void OnSidebarTabCloseBeforeRequested(object? sender, TabEntryViewModel tab) {
        await CloseSidebarTabsAsync(tab, WorkspaceTabCloseScope.Before);
    }
    private async Task CloseSidebarTabsAsync(TabEntryViewModel selected, WorkspaceTabCloseScope scope) {
        var plan = WorkspaceTabClosePolicy.CreatePlan(
            selected.Kind, selected.Id, scope,
            _terminalTabs.Select(tab => tab.Id),
            _editorTabs.Select(tab => tab.Id),
            _browserTabs.Select(tab => tab.Id),
            RealizedViewerPane()?.Tabs.Select(tab => tab.TabId) ?? []);
        await WorkspaceTabCloseCoordinator.ExecuteAsync(
            plan, CloseTerminalTabAsync, CloseEditorTab, CloseBrowserTabAsync, CloseViewerTabAsync);
    }
    // 見出しはコマンドのたびに変わるが、端末は保存しないのでスナップショットは書かない（表示だけ更新）。
    private void UpdateTerminalTab(TerminalTab tab, string? title)
        => _vm.Tabs.UpdateTerminalTab(tab.Id, TerminalHeaderWithAgentMark(tab.Id, title));
    /// <summary>OSC 7501 で状態を申告している Claude Code はタイトルに ◐／✳ を付けないので、見出しには申告から付け直す（§24.61）。</summary>
    private string? TerminalHeaderWithAgentMark(Guid tabId, string? title)
        => _paneActivity.TerminalAgentHeaderStatus(tabId) is { } status ? ClaudeCodeTitle.WithMark(title, status) : title;
    private void UpdateEditorTab(EditorTab tab) {
        if (ReferenceEquals(_previewEditorTab, tab) && tab.Control.IsModified)
            SetPreviewTab(null);
        var title = tab.Control.IsVirtualDocument && !string.IsNullOrEmpty(tab.VirtualTitle)
            ? tab.VirtualTitle
            : tab.Control.FilePath;
        // 実ファイルがディスクから消えている（仮想ドキュメントは対象外）＝見出しに「削除済み」を出す。
        var isMissing = !tab.Control.IsVirtualDocument
            && tab.Control.FilePath is { Length: > 0 } filePath
            && !File.Exists(filePath);
        _vm.Tabs.UpdateEditorTab(tab.Id, title, tab.Control.IsModified, isMissing);
        SaveActiveWorkspaceSnapshot();
    }
    private void OnWorkspaceActivated(object? sender, WorkspaceSnapshot workspace)
    {
        _taskbarWorkspaceRecent.AddRecent(workspace);
        RequestWorkspaceSwitch(workspace, captureCurrent: true);
    }

    /// <summary>
    /// 切替要求を最新の1件に畳み、切替本体を1本だけ走らせる。
    /// ワークスペース切替は途中で別の切替と並行すると、ペインの付け替えと保存が競合するため、
    /// async void のイベントハンドラから直接実行しない。
    /// </summary>
    private void RequestWorkspaceSwitch(WorkspaceSnapshot workspace, bool captureCurrent)
    {
        if (!_workspaceSwitchRequests.Queue(workspace, captureCurrent))
            return;

        _ = _workspaceSwitchRequests.DrainAsync(
            async () => await Dispatcher.Yield(DispatcherPriority.Background),
            request => SwitchWorkspaceAsync(request.Workspace, request.CaptureCurrent),
            ex => ToastService.Error($"ワークスペースの切替に失敗しました: {ex.Message}"));
    }
    private async void OnWorkspaceRemoved(object? sender, Guid workspaceId) {
        // 一度も開かなかった（＝ここにタブ実体の無い）ワークスペースのシェルも常駐ホストに居る（§34）。
        _ = _ptyHost.KillWorkspaceAsync(workspaceId);
        await WorkspaceSessionCoordinator.DisposeWorkspaceTabsAsync(
            workspaceId, _terminalWorkspaces, _editorWorkspaces, _browserWorkspaces);
    }
    private async Task SwitchWorkspaceAsync(WorkspaceSnapshot workspace, bool captureCurrent, bool deferHydration = false) {
        using var profile = WorkspaceSwitchProfiler.Begin(workspace.Name);
        // 出ていく部屋は、切替に入る<b>前</b>に捕まえる。切替の間の保存は SaveActiveWorkspaceSnapshotNow が捨てるので、
        // ここで書いておかないと出ていく部屋の最後の状態が残らない。
        if (captureCurrent)
            SaveActiveWorkspaceSnapshot(immediate: true);
        profile?.Lap("save");
        // 切替は await をまたぐ。その間に届いたファイルを開く要求を、前のワークスペースのタブ集合へ入れさせない。
        using var transition = _workspaceTransition.Begin();
        var trailSaved = _trailSuppressed;
        _trailSuppressed = true;
        try {
            await _vm.Trail.SetWorkspaceAsync(workspace.Id.ToString());
            _vm.Trail.EnsureLoaded();
            _trailPaneCommit.Reset();   // ペイン切替のデデュープも新しいワークスペースで仕切り直す
            _trailCaret?.Reset();
            profile?.Lap("trail");
            await SwitchWorkspaceCoreAsync(workspace, deferHydration, profile);
        } finally {
            _trailSuppressed = trailSaved;
        }
    }
    private async Task SwitchWorkspaceCoreAsync(
        WorkspaceSnapshot workspace, bool deferHydration, WorkspaceSwitchProfiler? profile = null) {
        _vm.SearchPanel.ClearQuery();
        DetachTerminalTabs();
        DetachEditorTabs();
        DetachBrowserTabs();
        _detached?.CloseAll();
        _activeWorkspace = workspace;
        _vm.Recent.SetWorkspace(workspace);
        profile?.Lap("detach");
        if (!deferHydration) {
            _vm.FolderTree.SetPendingViewState(workspace.TreeExpandedPaths, workspace.TreeSelectedPath);
            _vm.FolderTree.LoadRoot(workspace.RootPath, workspace.PinnedFolders, workspace.TreeRootPath);
            _vm.FolderTree.RestoreAdditionalFolders(workspace.AdditionalFolders);
            // ファイル一覧はパンくずの起点・ピン・書き込み可否をワークスペースのフォルダー集合から
            // 決めるので、それが確定する LoadRoot のあとで復元する。
            _vm.Files.Restore(workspace.Files?.Migrate(), workspace.RootPath);
            RestoreGitCompareBase(workspace);
            // ハーネスペインは記録の出どころがフォルダー集合で決まるので、これも LoadRoot のあと（§37.7）。
            _vm.Harness.Restore(workspace.Harness);
            StartupProfiler.Mark("  復元:FolderTree.LoadRoot");
        }
        profile?.Lap("folderTree");
        RestoreDebugState(workspace.DebugState);
        _vm.Tabs.Shelf.Load(workspace.ShelvedTabs);
        _vm.SearchPanel.RestoreTabs(workspace.SearchTabs);
        LoadLayouts(workspace.Layouts, workspace.ScratchLayout, workspace.ActiveLayoutIndex, workspace.LayoutDirty);
        ApplyIdePaneApplicability(WorkspaceSessionCoordinator.WorkspaceFolders(workspace));
        LoadEnabledSessions(workspace.EnabledSessions);
        _activeWingTab = workspace.ActiveWingTab;
        var restoredMode = WorkspaceSessionCoordinator.ResolveDisplayMode(workspace);
        RestoreWingSnapshot(workspace.Stage);
        PrepareDockSnapshot(restoredMode == DisplayMode.Dock, workspace.Dock);
        StartupProfiler.Mark("  復元:PrepareDockSnapshot");
        profile?.Lap("viewModels");
        ApplyPaneLayout(workspace.PaneLayout);
        if (_isSpanMaximized)
            ReapplySpanPaneLayout();
        StartupProfiler.Mark("  復元:ApplyPaneLayout");
        profile?.Lap("paneLayout");
        if (!deferHydration)
            await Dispatcher.Yield(DispatcherPriority.Background);
        if (deferHydration) {
            await Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);
            StartupProfiler.Mark("  復元:初フレーム後に継続");
            _vm.FolderTree.SetPendingViewState(workspace.TreeExpandedPaths, workspace.TreeSelectedPath);
            _vm.FolderTree.LoadRoot(workspace.RootPath, workspace.PinnedFolders, workspace.TreeRootPath);
            _vm.FolderTree.RestoreAdditionalFolders(workspace.AdditionalFolders);
            _vm.Files.Restore(workspace.Files?.Migrate(), workspace.RootPath);
            RestoreGitCompareBase(workspace);
            _vm.Harness.Restore(workspace.Harness);
            StartupProfiler.Mark("  復元:FolderTree.LoadRoot（遅延）");
            profile?.Lap("deferredFolderTree");
        }
        var terminalHostSessions = await QueryRestorableTerminalSessionsAsync(workspace);
        RestoreTerminalTabs(workspace, terminalHostSessions, profile);
        TerminalRecentCommands.ApplyPendingTerminalCommands(workspace);
        StartupProfiler.Mark("  復元:RestoreTerminalTabs");
        profile?.Lap("terminal");
        await Dispatcher.Yield(DispatcherPriority.Background);
        RestoreEditorTabs(workspace, profile);
        StartupProfiler.Mark("  復元:RestoreEditorTabs");
        profile?.Lap("editor");
        await Dispatcher.Yield(DispatcherPriority.Background);
        await RestoreBrowserTabsAsync(workspace);
        StartupProfiler.Mark("  復元:RestoreBrowserTabs");
        profile?.Lap("browser");
        CompleteDockSnapshotRestore();
        RestoreActivePane(workspace);
        if (workspace.DetachedWindows.Count > 0)
            Detached.Restore(workspace.DetachedWindows, RestoreDetachedItem);
        StartupProfiler.Mark("  復元:CompleteDockSnapshotRestore");
        profile?.Lap("stage");
        // 棚の期限切れはタブを戻し終えてから落とす。切替の途中（前のタブを外し、新しいタブをまだ戻していない間）に
        // 保存が走ると、空のタブ一覧を復元元のスナップショットへ書き込んでしまう（§24.29）。
        TabShelf.PurgeExpiredShelf();
        SaveActiveWorkspaceSnapshot();
        profile?.Lap("scheduleSave");
    }
    // Git の比較基準はワークスペースごとの現在地。**LoadRoot（＝_workspace.OpenFolder）のあと**で戻す
    // ——前に置くと Git の対象フォルダーがまだ切り替わっておらず、VM が走らせるブランチ候補の読込が
    // 「ワークスペースフォルダーが開かれていません」で空を返し、保存した枝が既定ブランチへすり替わる
    // （deferHydration の経路が本番の起動経路なので、そこでこそ踏む）。
    private void RestoreGitCompareBase(WorkspaceSnapshot workspace) {
        // 選んでいたリポジトリ（§40.9）を先に戻す——比較基準も下書きもリポジトリごとなので。無くなっていれば
        // SetActiveRoot が受け付けず、プライマリのまま。
        if (workspace.GitRepository is { Length: > 0 } repository)
            _git.SetActiveRoot(repository);
        _vm.GitPanel.CompareBase.RestoreAll(workspace.GitCompareByRepository, workspace.GitCompare);
        // 下書きも対象フォルダーが切り替わってから戻す（前の部屋の欄の中身を、この部屋の帳面へ書かない）。
        _vm.GitPanel.RestoreCommitDrafts(workspace.CommitDrafts);
    }

    private void SaveActiveWorkspaceSnapshot(bool immediate = false) {
        if (_activeWorkspace is null)
            return;
        RecordTrailLayoutIfChanged();
        _pendingWorkspaceSnapshotSave = WorkspaceSnapshotSaveScheduler.Schedule(
            Dispatcher, _pendingWorkspaceSnapshotSave, immediate,
            SaveActiveWorkspaceSnapshotNow, () => _pendingWorkspaceSnapshotSave = null);
    }
    /// <summary>いまの状態を書き出す。<paramref name="immediate"/> が false（打鍵・タブ切替ごとの定期保存）なら、
    /// UI スレッドでやるのは状態の組み立てまでで、ディスクへの書き出しは書き出し専用スレッドが引き取る
    /// （実測 9〜10ms／回のほとんどはディスク。§31.15）。切替・終了時だけ同期で書き切る。</summary>
    private void SaveActiveWorkspaceSnapshotNow(bool immediate) {
        if (_activeWorkspace is null)
            return;
        // 切替の途中は捕まえない。SwitchWorkspaceCoreAsync は早くに _activeWorkspace を行き先へ差し替え、タブを戻す前に何度も
        // 手を離す（Dispatcher.Yield・常駐ホストへの問い合わせ）。その隙に予約済みの保存（ApplicationIdle）が走ると、
        // まだ前の部屋のままのタブ一覧を<b>行き先の部屋</b>のスナップショットへ書き、直後の RestoreEditorTabs がそれを読んで
        // 前の部屋のタブが行き先に化けていた（2026-10-26 実機で再現：行き先が分割表示で保存され、起動し直して
        // タブの実体がまだ無い部屋へ移るとき）。切替の最後に保存を予約し直すので、落ち着いた状態は必ず書かれる。
        if (_workspaceTransition.IsSwitching)
            return;
        CaptureInto(_activeWorkspace);
        _vm.Workspaces.SaveSnapshot(_activeWorkspace, immediate);
        RefreshLatestTrailPaneLayout();
    }
    private void CaptureInto(WorkspaceSnapshot snapshot) {
        snapshot.LastUsedUtc = DateTime.UtcNow;
        snapshot.Name = WorkspaceListViewModel.DisplayName(snapshot.RootPath);
        WorkspaceSessionCoordinator.CaptureEditorTabs(snapshot, _editorTabs, _activeEditorTab?.Id, CaptureExcerptTab);
        snapshot.BrowserTabs = WorkspaceSessionCoordinator.CaptureBrowserTabs(
            _browserTabs, _activeBrowserTab?.Id);
        CaptureTerminalTabs(snapshot);
        snapshot.DetachedWindows = _detached?.Capture(CaptureDetachedItem) ?? new();
        snapshot.PinnedFolders = _vm.FolderTree.PinnedFolders.ToList();
        snapshot.TreeRootPath = _vm.FolderTree.TreeRootOverride;
        snapshot.TreeExpandedPaths = _vm.FolderTree.CaptureExpandedPaths().ToList();
        snapshot.TreeSelectedPath = _vm.FolderTree.CaptureSelectedPath();
        snapshot.AdditionalFolders = _vm.FolderTree.CaptureAdditionalFolders().ToList();
        snapshot.Files = _vm.Files.Capture();
        snapshot.Harness = _vm.Harness.Capture();
        snapshot.GitCompare = _vm.GitPanel.CompareBase.Capture();
        snapshot.GitCompareByRepository = _vm.GitPanel.CompareBase.CaptureAll();
        snapshot.GitRepository = _git.RootPath;
        snapshot.CommitDrafts = _vm.GitPanel.CaptureCommitDrafts();
        snapshot.DebugState = CaptureDebugState();
        snapshot.ShelvedTabs = _vm.Tabs.Shelf.ToSnapshots();
        snapshot.SearchTabs = _vm.SearchPanel.CaptureTabs();
        WorkspaceSessionCoordinator.CaptureDisplayState(
            snapshot, CurrentDisplayMode, _enabledSessions, _activeWingTab,
            WorkspaceSessionCoordinator.CaptureStage(_wingWidth, _isWingCollapsed),
            CaptureDockSnapshot(), _focusedRegion?.Pane);
        WorkspaceSessionCoordinator.CaptureLayouts(
            snapshot, _savedLayouts.Layouts, _savedLayouts.Scratch, _savedLayouts.ActiveIndex, _savedLayouts.IsDirty,
            _editorViews?.Capture());
        WorkspaceSessionCoordinator.CapturePaneLayout(
            snapshot, _isSpanMaximized, _spanSavedRoot, _root,
            CaptureLayoutSizes, ToSnapshot);
    }
    private void OnClosing(object? sender, CancelEventArgs e) {
        SaveWindowPlacement();
        SaveActiveWorkspaceSnapshot(immediate: true);
    }
    private void OnClosed(object? sender, EventArgs e) {
        UndoHistory.SaveAllUndoHistories();    // エディタを捨てる前に、取り消しの履歴を書き出して書き切る（§24.96）
        EditorPositions.RememberAllEditorPositions();   // カーソル位置も同じく
        _localHistoryFeature?.Store.Dispose();   // 積んである版を書き切る（§36）
        _loomoMcp?.Stop();
        _claudeIdeIntegration?.Dispose();        // lock ファイルを消す（残すと claude が死んだポートへ繋ぎに来る）
        _claudeHooksFeature?.Dispose();
        _editWait?.Dispose();
        CancelFileDropOperations();
        CSharpDiagnostics.DisposeCSharpDiagnosticsWiring();
        _lspWorkspace.DiagnosticsPublished -= Problems.OnLspDiagnosticsPublished;
        // 外さないと、閉じたあとにサーバーが applyEdit を投げてきたとき死んだ Dispatcher を叩く。
        _lspWorkspace.ApplyEditRequested -= OnLspServerApplyEditRequested;
        _workspace.FoldersChanged -= Problems.OnProblemWorkspaceFoldersChanged;
        _detached?.CloseAll();
        _editorSupportFileWatcher?.Dispose();   // 閉じたあとに死んだ Dispatcher を叩かせない（§24.8）
        _editorSupport.WebView.Dispose();
        _editorSupport.Visuals.Dispose();
        foreach (var workspace in _editorWorkspaces.Values)
            foreach (var tab in workspace.Tabs)
                if (tab.IsRealized)
                    tab.Control.Dispose();
    }
    private void OnWindowStateChanged(object? sender, EventArgs e) {
        if (WindowState == WindowState.Maximized && _isSpanMaximized)
            ExitSpanState();
        RememberShownWindowState();
        UpdateMaximizeGlyph();
    }
}
