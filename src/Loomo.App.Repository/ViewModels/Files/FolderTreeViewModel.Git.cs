using System.Threading;
using sk0ya.Loomo.Core.Processes;

namespace sk0ya.Loomo.App.ViewModels;

public sealed partial class FolderTreeViewModel
{
    private void RefreshGitStateAsync()
    {
        if (_multiRootStates.Count > 0)
        {
            FilterStatus = _multiRootStates.Count == 1 ? "" : $"{_multiRootStates.Count} フォルダー";
            foreach (var state in _multiRootStates.Values)
                RefreshRootState(state);
            return;
        }

        var previous = _gitLoadCts;
        _gitState = GitTreeState.Empty;
        GitStatusChanged?.Invoke(this, EventArgs.Empty);
        if (_currentRoot is null)
        {
            _gitLoadCts = null;
            FilterStatus = "";
            ReloadNodes();
            GitStatusChanged?.Invoke(this, EventArgs.Empty);
            _gitLoadTask = Task.CompletedTask;
            CancelLoad(previous);
            return;
        }

        var cts = new CancellationTokenSource();
        _gitLoadCts = cts;
        _gitLoadTask = LoadGitStateAndReloadAsync(_currentRoot, cts);
        CancelLoad(previous);
    }

    /// <summary>前の読み込みを取り消す。<b>新しい読み込みを置いた後に</b>呼ぶ——取り消しは git のプロセスを木ごと止めるので
    /// 時間がかかり、先に取り消すと、待っている側が「次の読み込みは無い」と見て抜ける。置いた後なので、前の読み込みが
    /// 自分で終わって片付いていることもある。</summary>
    private static void CancelLoad(CancellationTokenSource? previous)
    {
        try { previous?.Cancel(); }
        catch (ObjectDisposedException) { /* 取り消す前に終わっていた */ }
    }

    private async Task LoadGitStateAndReloadAsync(string root, CancellationTokenSource cts)
    {
        var token = cts.Token;
        var expanded = ExpandedFolders(root, Nodes);
        var withIgnored = !ShowChangedOnly;
        try
        {
            // 反映は<b>必ず次の順番</b>で（§40.6）。Git 管理外の表示ルートは git を起こさず一瞬で読み終わるので、
            // 読み込みが await の時点で済んでいると続きがこの呼び出しの中で同期的に走り、LoadRoot →
            // RestoreAdditionalFolders の間に単一フォルダーのツリーが組み上がって、復元する展開状態を先に食べてしまう。
            await Task.Yield();
            // git を何本も起こして待つ仕事。プールのワーカーを git の寿命ぶん占有しないよう、
            // 専用スレッドで待つ（子プロセスの読み取りと同じ考え方＝ChildProcessIo）。
            // 反映に要る一覧と無視対象も、ここで一緒に読む（反映のときに読むと、開いているフォルダーの数だけ git が UI スレッドを塞ぐ）。
            var snapshot = await ChildProcessIo.RunOffPoolAsync(
                "gitツリー読込", () => _query.LoadSnapshot(root, expanded, withIgnored, token));
            token.ThrowIfCancellationRequested();
            if (!ReferenceEquals(_gitLoadCts, cts) || _currentRoot is null || !PathsEqual(_currentRoot, root))
                return;
            _gitState = snapshot.State;
            RootRepository = RepositoryChipFor(root, "", isHeader: true);
            ApplyFilterStatus(snapshot.State);
            Reflect(snapshot, ReloadNodes);
            GitStatusChanged?.Invoke(this, EventArgs.Empty);
        }
        catch (OperationCanceledException) { }
        catch
        {
            if (ReferenceEquals(_gitLoadCts, cts))
            {
                _gitState = GitTreeState.Empty;
                ReloadNodes();
                GitStatusChanged?.Invoke(this, EventArgs.Empty);
            }
        }
        finally
        {
            if (ReferenceEquals(_gitLoadCts, cts)) _gitLoadCts = null;
            cts.Dispose();
        }
    }

    // ===== マルチルート：フォルダーごとの Git 状態読込 =====
    // 単一フォルダー時の _gitLoadCts/_gitLoadTask/LoadGitStateAndReloadAsync と同じ形を、
    // フォルダー1件ぶんの状態（FolderTreeRootState）単位で独立に行う。ある1フォルダーの監視・
    // 再読込が他のフォルダーのツリー・展開状態・フォーカスへ波及しない。

    private void RefreshRootState(FolderTreeRootState state)
    {
        RefreshRootOptionAvailability(state.RootOptions);
        state.Watcher?.Watch(ExistingWatchPath(state.DisplayedPath, state.FolderPath));
        var previous = state.GitLoadCts;
        // 同じ場所の読み直しなら、済むまで前の状態を持ち続ける（空にすると、監視が鳴るたびに印と色が一瞬消える）。
        if (!state.GitState.IsFor(state.DisplayedPath))
            state.GitState = GitTreeState.Empty;
        var cts = new CancellationTokenSource();
        state.GitLoadCts = cts;
        state.GitLoadTask = LoadRootStateAndReconcileAsync(state, cts);
        CancelLoad(previous);
    }

    private async Task LoadRootStateAndReconcileAsync(FolderTreeRootState state, CancellationTokenSource cts)
    {
        var token = cts.Token;
        var expanded = ExpandedFolders(state.DisplayedPath, state.HeaderNode?.Children ?? []);
        var withIgnored = !ShowChangedOnly;
        try
        {
            await Task.Yield(); // 同期的に反映しない（上の LoadGitStateAndReloadAsync と同じ理由）
            var snapshot = await ChildProcessIo.RunOffPoolAsync(
                "gitツリー読込", () => _query.LoadSnapshot(state.DisplayedPath, expanded, withIgnored, token));
            token.ThrowIfCancellationRequested();
            if (!ReferenceEquals(state.GitLoadCts, cts))
                return;
            state.GitState = snapshot.State;
            RootRepository = null; // 複数フォルダーでは見出し行ごとに出す
            state.HeaderNode?.RefreshGitStatus();
            Reflect(snapshot, () => ReconcileRootStateChildren(state));
            GitStatusChanged?.Invoke(this, EventArgs.Empty);
        }
        catch (OperationCanceledException) { }
        catch
        {
            if (ReferenceEquals(state.GitLoadCts, cts))
            {
                state.GitState = GitTreeState.Empty;
                ReconcileRootStateChildren(state);
                GitStatusChanged?.Invoke(this, EventArgs.Empty);
            }
        }
        finally
        {
            if (ReferenceEquals(state.GitLoadCts, cts)) state.GitLoadCts = null;
            cts.Dispose();
        }
    }

    // 見出しノードの Children を最新の Git 状態で反映する。初回（未展開）は IsExpanded を立てて
    // 既存の遅延読込経路（FileNodeViewModel.OnIsExpandedChanged）に乗せ、2回目以降（既に展開済み）
    // は ReconcileChildren で差分反映する（展開・フォーカス状態を保つ）。
    private void ReconcileRootStateChildren(FolderTreeRootState state)
    {
        if (state.HeaderNode is not { } header)
            return;

        // 「変更のみ」では、変更の無いフォルダー（リポジトリ）の見出しを畳む（§40.8.1）——リポジトリが多い部屋で、
        // 汚れているものだけが目に入るように。開けば中身は今どおり（変更のみの絞り込みで空）。
        if (ShowChangedOnly && state.GitState.ChangedFiles.Count == 0)
        {
            header.IsExpanded = false;
            return;
        }

        if (!header.IsExpanded)
        {
            header.IsExpanded = true;
            ApplyPendingViewState(header.Children, state.FolderPath, state.DisplayedPath);
        }
        else
            ReconcileChildren(header.Children, state.DisplayedPath, state.FolderPath);
    }

    private void ApplyFilterStatus(GitTreeState state)
    {
        var filters = new List<string>();
        if (HideIgnoredFiles) filters.Add("ignore 非表示");
        if (ShowChangedOnly) filters.Add("変更のみ");
        var gitStatus = state.IsGitRepository ? $"{state.ChangedFiles.Count} 件変更" : "Git 未検出";
        FilterStatus = filters.Count == 0 ? gitStatus : $"{string.Join(" / ", filters)} - {gitStatus}";
    }
}
