namespace sk0ya.Loomo.App.Views;
/// <summary>ShellWindow: ワークスペース復元時のタブ実体の付け替え（端末／エディタ／ブラウザの Restore・Attach・Detach・GetOrCreate）。切替の入口とスナップショット保存は ShellWindow.Workspaces.cs。</summary>
public partial class ShellWindow {
    /// <summary>起動の部屋でエディタのペインが見えていなかったとき、作らずに置いた「選んでいるタブ」とその分割（<see cref="DeferEditorActivation"/>）。</summary>
    private (Guid TabId, ViewportNodeSnapshot? ViewLayout)? _deferredEditorActivation;
    /// <param name="hostSessions">常駐ホストに残っているシェルの ID（<see cref="TerminalSessions.QueryRestorableTerminalSessionsAsync"/>）。</param>
    private void RestoreTerminalTabs(
        WorkspaceSnapshot workspace, IReadOnlyCollection<Guid>? hostSessions, WorkspaceSwitchProfiler? profile = null) {
        var terminalWorkspace = _tabs.UseTerminalWorkspace(workspace.Id);
        if (terminalWorkspace.IsInitialized && _terminalTabs.Count > 0) {
            AttachTerminalTabs();
            profile?.Lap("terminal.attach");
            ActivateTerminalTab(
                terminalWorkspace.ActiveTabId ?? _terminalTabs[0].Id, profile, focusView: false);
            _terminalViews?.Restore(terminalWorkspace.ViewLayout, _terminalTabs.Select(t => t.Id));
            return;
        }
        terminalWorkspace.IsInitialized = true;
        var cwd = WorkspaceSessionCoordinator.ResolveWorkingDirectory(
            workspace.RootPath, _terminal.CurrentDirectory) ?? _terminal.CurrentDirectory;
        // 常駐させているなら、前回のタブを同じ ID で立て直す——ID が常駐ホストのセッションの鍵なので、
        // 表示された時点で生きているシェルへ繋ぎ直る（§34）。
        if (TerminalSessions.RestorePersistentTerminalTabs(workspace, terminalWorkspace, cwd, hostSessions))
            return;
        // 常駐させないなら端末は戻らない（前回の画面も実行中のコマンドも戻らない）ので、
        // 初回はワークスペースのルートに素のタブを1枚だけ立てる。
        var tab = CreateTerminalTab(cwd);
        _terminalTabs.Add(tab);
        _vm.Tabs.AddTerminalTab(tab.Id, tab.View.HeaderTitle, false);
        ActivateTerminalTab(tab.Id, focusView: false);
    }
    private void RestoreEditorTabs(
        WorkspaceSnapshot workspace, WorkspaceSwitchProfiler? profile = null) {
        var editorWorkspace = _tabs.UseEditorWorkspace(workspace.Id);
        if (editorWorkspace.IsInitialized && _editorTabs.Count > 0) {
            AttachEditorTabs();
            profile?.Lap("editor.attach");
            ActivateEditorTab(
                editorWorkspace.ActiveTabId ?? _editorTabs[0].Id, profile, focusView: false);
            _editorViews?.Restore(workspace.EditorViewLayout, _editorTabs.Select(t => t.Id));
            ExternalFileChanges.OnWorkspaceAttached();   // 裏に居た間の外部変更を拾い、見張りをこのタブ集合へ張り替える（§24.57）
            return;
        }
        editorWorkspace.IsInitialized = true;
        var restore = WorkspaceSessionCoordinator.ResolveEditorTabRestorePlan(workspace, RoomReadme.Find);
        workspace.EditorTabsInitialized = true;
        foreach (var snapshot in restore.Snapshots)
            _editorTabs.Add(CreatePendingEditorTab(snapshot));
        var activeId = _editorTabs[restore.ActiveIndex].Id;
        // 抜粋タブは中身を持たないので、保存した並びの位置へ復元待ちのタブとして差し込む（開いたときに組み直す）。
        foreach (var excerpt in workspace.ExcerptTabs.Where(e => e.Spans.Count > 0).OrderBy(e => e.TabIndex)) {
            var tab = ExcerptTabs.CreatePendingExcerptTab(excerpt);
            _editorTabs.Insert(Math.Clamp(excerpt.TabIndex, 0, _editorTabs.Count), tab);
            if (excerpt.IsActive)
                activeId = tab.Id;
        }
        foreach (var tab in _editorTabs) {
            _vm.Tabs.AddEditorTab(tab.Id, tab.PeekTitleSource, tab.PeekIsModified, false);
            _vm.Tabs.SetTabPinned(tab.Id, tab.IsPinned);
        }
        // 置いておくのはドックのときだけ：レイアウトでは袖のミニチュアにエディタが映るので、見えていなくても作る。
        if (!_dockActive || IsPaneMaterialized(PaneKind.Editor)) {
            ActivateEditorTab(activeId, focusView: false);
            _editorViews?.Restore(workspace.EditorViewLayout, _editorTabs.Select(t => t.Id));
        } else
            DeferEditorActivation(activeId, workspace.EditorViewLayout);
        ExternalFileChanges.SyncWatches();   // 前のワークスペースのタブの見張りを外す（§24.57）
    }
    /// <summary>エディタのペインが見えていない部屋では、選んでいたタブを「選んでいる」ことにだけして、
    /// エディタ（VimEditorControl の生成とファイルの読み込み）は作らずに置く。ペインが出たとき
    /// （<see cref="ResumeDeferredEditorActivation"/>）か、別のタブへ移るとき（<see cref="FlushDeferredEditorActivation"/>）に作る。
    /// 起動で見えないエディタを作る ~450ms を省くため（§31.3.1）。</summary>
    private void DeferEditorActivation(Guid activeId, ViewportNodeSnapshot? viewLayout) {
        if (_editorTabs.FirstOrDefault(t => t.Id == activeId) is not { } tab)
            return;
        _deferredEditorActivation = (activeId, viewLayout);
        _activeEditorTab = tab;
        _vm.Tabs.SetActive(TabEntryKind.Editor, activeId);
    }
    /// <summary>作らずに置いたエディタを、ペインが出たら作る。ペインを組み直した直後（配置の組み立ての最後）に呼ばれる。
    /// その場で作る——後へ回すと、キーでエディタへ移った直後のフォーカスが空のペインへ落ちる。</summary>
    private void ResumeDeferredEditorActivation() {
        if (_deferredEditorActivation is not { } deferred || !IsPaneMaterialized(PaneKind.Editor))
            return;
        FlushDeferredEditorActivation();
        ActivateEditorTab(deferred.TabId, focusView: false);
    }
    /// <summary>作らずに置いたエディタの分割を組む（組むと、見えるタブのエディタが作られる）。
    /// 置いたままほかのタブへ移ると、保存していた分割を失うので、移る前に必ずここを通す。</summary>
    private void FlushDeferredEditorActivation() {
        if (_deferredEditorActivation is not { } deferred)
            return;
        _deferredEditorActivation = null;
        _editorViews?.Restore(deferred.ViewLayout, _editorTabs.Select(t => t.Id));
    }
    private void DetachTerminalTabs() {
        CurrentTerminalWorkspace.ActiveTabId = _activeTerminalTab?.Id;
        // 分割木はワークスペースと一緒に（メモリ上で）持ち越す。捨てる Reset の直前が唯一の採り時。
        CurrentTerminalWorkspace.ViewLayout = _terminalViews?.Capture();
        _terminalViews?.Reset();
        _vm.Tabs.TerminalTabs.Clear();
        _activeTerminalTab = null;
    }
    private void AttachTerminalTabs() {
        _terminalViews?.Reset();
        _vm.Tabs.TerminalTabs.Clear();
        foreach (var tab in _terminalTabs)
            _vm.Tabs.AddTerminalTab(tab.Id, tab.View.HeaderTitle, false, tab.CustomName, tab.ColorKey, tab.Note);
    }
    private void DetachEditorTabs() {
        _deferredEditorActivation = null;   // 出ていく部屋の分割は、出る前の保存（SaveNow）が持っている
        SupportPane.ResetEditorSupportForWorkspaceSwitch();
        CurrentEditorWorkspace.ActiveTabId = _activeEditorTab?.Id;
        _editorViews?.Reset();
        _vm.Tabs.EditorTabs.Clear();
        _activeEditorTab = null;
        _previewEditorTab = null;
    }
    private void AttachEditorTabs() {
        _editorViews?.Reset();
        _vm.Tabs.EditorTabs.Clear();
        foreach (var tab in _editorTabs) {
            _vm.Tabs.AddEditorTab(tab.Id, tab.PeekTitleSource, tab.PeekIsModified, false);
            _vm.Tabs.SetTabPinned(tab.Id, tab.IsPinned);
        }
    }
    private async Task RestoreBrowserTabsAsync(WorkspaceSnapshot workspace) {
        var browserWorkspace = _tabs.UseBrowserWorkspace(workspace.Id);
        if (browserWorkspace.IsInitialized && _browserTabs.Count > 0) {
            await AttachBrowserTabsAsync();
            BrowserRoom.ActivateBrowserTab(browserWorkspace.ActiveTabId ?? _browserTabs[0].Id);
            RestoreBrowserViews(browserWorkspace.ViewLayout);
            return;
        }
        browserWorkspace.IsInitialized = true;
        // 保存されたタブが無い部屋（初めて開く部屋）は空白のページから（BrowserPaneController.StartPageUrl）。
        var restore = WorkspaceSessionCoordinator.ResolveBrowserTabRestorePlan(workspace, BrowserPaneController.StartPageUrl);
        foreach (var snapshot in restore.Snapshots) {
            var url = snapshot.Url ?? BrowserPaneController.StartPageUrl;
            var title = snapshot.Title ?? (url == BrowserPaneController.StartPageUrl ? BrowserPaneController.StartPageTitle : null);
            var tab = BrowserRoom.CreateBrowserTab(url, snapshot.Id == Guid.Empty ? null : snapshot.Id, title);
            tab.LastSeenUtc = snapshot.LastSeenUtc ?? default;
            tab.IsPinned = snapshot.IsPinned;
            _vm.Tabs.SetTabPinned(tab.Id, tab.IsPinned);
        }
        BrowserRoom.ActivateBrowserTab(_browserTabs[restore.ActiveIndex].Id);
        RestoreBrowserViews(workspace.BrowserViewLayout);
    }
    /// <summary>並べて映していたタブ（§24.131）を戻す。1 枚だけなら、選んだタブがもう映っている。</summary>
    private void RestoreBrowserViews(ViewportNodeSnapshot? layout) {
        if (layout?.SplitAsTile() is not { Tiles.Count: > 0 } tiled || !BrowserRoom.Views.Restore(tiled, _browserTabs.Select(t => t.Id)))
            return;
        SyncActiveFromViewport(PaneKind.Browser);
        BrowserRoom.ScheduleBrowserRealize(_activeBrowserTab);
    }
    private void DetachBrowserTabs() {
        BrowserRoom.CurrentBrowserWorkspace.ActiveTabId = _activeBrowserTab?.Id;
        BrowserRoom.CurrentBrowserWorkspace.ViewLayout = BrowserRoom.Views.Capture();
        BrowserRoom.Views.Reset();
        _vm.Tabs.BrowserTabs.Clear();
        _activeBrowserTab = null;
        _browser.SetActiveView(null);
    }
    private async Task AttachBrowserTabsAsync() {
        BrowserRoom.Views.Reset();
        _vm.Tabs.BrowserTabs.Clear();
        foreach (var tab in _browserTabs) {
            _vm.Tabs.AddBrowserTab(
                tab.Id,
                tab.CurrentTitle,
                false,
                BrowserPaneController.BrowserUrlOf(tab));
            _vm.Tabs.SetTabPinned(tab.Id, tab.IsPinned);
            _vm.Tabs.SetBrowserTabSleeping(tab.Id, tab.IsSleeping);
            await BrowserRoom.RefreshBrowserTabIconAsync(tab);
        }
    }
}
