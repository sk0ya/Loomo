using sk0ya.Loomo.Core.Processes;

namespace sk0ya.Loomo.App.ViewModels;

public sealed partial class FolderTreeViewModel
{
    /// <summary>フォルダー1件を読み直す：git の状態と開いている一覧を裏で読み、済んだらツリーへ差分で反映する。
    /// ある1フォルダーの監視・再読込が、他のフォルダーのツリー・展開状態・フォーカスへ波及しない。</summary>
    private void RefreshRoot(FolderTreeRootState state)
    {
        foreach (var option in state.RootOptions)
            option.IsMissing = !_query.DirectoryExists(option.FullPath);
        if (FolderTreeShellNamespaces.IsShellPath(state.DisplayedPath))
        {
            // 仮想名前空間には FileSystemWatcher / Git の対応するルートがない。
            // シェル列挙を明示的な更新として扱い、通常パス側の監視を残さない。
            state.Dispose();
            state.GitState = GitTreeState.Empty;
            ReflectChildren(state);
            return;
        }
        state.Watcher ??= new DebouncedFolderWatcher(() => RefreshRoot(state));
        state.Watcher.Watch(ExistingWatchPath(state.DisplayedPath, state.FolderPath));
        // 同じ場所の読み直しなら、済むまで前の状態を持ち続ける（空にすると、監視が鳴るたびに印と色が一瞬消える）。
        if (!state.GitState.IsFor(state.DisplayedPath))
            state.GitState = GitTreeState.Empty;
        state.Load.Start(token => state.LoadTask = LoadAndReflectAsync(state, token));
    }

    private async Task LoadAndReflectAsync(FolderTreeRootState state, CancellationToken token)
    {
        var root = state.DisplayedPath;
        var expanded = ExpandedFolders(root, IsMultiRootWorkspace ? state.HeaderNode?.Children ?? [] : Nodes);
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
            state.GitState = snapshot.State;
            // 複数フォルダーでは見出し行ごとに出す。
            RootRepository = IsMultiRootWorkspace ? null : RepositoryChipFor(root, state.FolderPath, isHeader: true);
            state.HeaderNode?.RefreshGitStatus();
            _reflecting = snapshot;
            try { ReflectChildren(state); }
            finally { _reflecting = null; }
        }
        catch (OperationCanceledException) { return; }
        catch
        {
            if (token.IsCancellationRequested) return;
            state.GitState = GitTreeState.Empty;
            ReflectChildren(state);
        }
        GitStatusChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>読み終えた中身をツリーへ反映する。フォルダーが1つなら最上段へ、複数なら見出しの下へ。</summary>
    private void ReflectChildren(FolderTreeRootState state)
    {
        FilterStatus = DescribeFilter(state.GitState);
        if (!IsMultiRootWorkspace)
        {
            ReconcileChildren(Nodes, state.DisplayedPath, state.FolderPath);
            // 表示ルート（ワークスペース外のピンもあり得る）とワークスペースルートの配下を消費する。
            // 追加フォルダーぶんの保留は、複数フォルダー化したあとの見出し投入で使うので残す
            // （Shell 名前空間表示ではパスで切り分けられないので全部消費する）。
            ApplyPendingViewState(Nodes, FolderTreeShellNamespaces.IsShellPath(state.DisplayedPath)
                ? [] : [state.DisplayedPath, state.FolderPath]);
            ShowEmptyMessage(EmptyMessageFor(state));
            return;
        }

        if (state.HeaderNode is not { } header)
            return;

        // 「変更のみ」では、変更の無いフォルダー（リポジトリ）の見出しを畳む（§40.8.1）——リポジトリが多い部屋で、
        // 汚れているものだけが目に入るように。開けば中身は今どおり（変更のみの絞り込みで空）。
        if (ShowChangedOnly && state.GitState.ChangedFiles.Count == 0)
            header.IsExpanded = false;
        else if (!header.IsExpanded)
        {
            // 初回（未展開）は既存の遅延読込経路（FileNodeViewModel.OnIsExpandedChanged）に乗せる。
            header.IsExpanded = true;
            ApplyPendingViewState(header.Children, state.FolderPath, state.DisplayedPath);
        }
        else
            ReconcileChildren(header.Children, state.DisplayedPath, state.FolderPath);
    }

    private void ShowEmptyMessage(string message)
    {
        HasVisibleNodes = Nodes.Count > 0;
        NeedsFolder = false;
        EmptyMessage = message;
    }

    private string DescribeFilter(GitTreeState state)
    {
        if (IsMultiRootWorkspace)
            return $"{_roots.Count} フォルダー";
        var filters = new List<string>();
        if (HideIgnoredFiles) filters.Add("ignore 非表示");
        if (ShowChangedOnly) filters.Add("変更のみ");
        var gitStatus = state.IsGitRepository ? $"{state.ChangedFiles.Count} 件変更" : "Git 未検出";
        return filters.Count == 0 ? gitStatus : $"{string.Join(" / ", filters)} - {gitStatus}";
    }

    private string EmptyMessageFor(FolderTreeRootState state)
        => !_query.DirectoryExists(state.DisplayedPath)
            ? FolderTreeShellNamespaces.IsShellPath(state.DisplayedPath)
                ? "Windows Shell 名前空間を利用できません" : "フォルダーが存在しません"
            : !ShowChangedOnly ? "表示する項目はありません"
            : state.GitState.IsGitRepository ? "変更されたファイルはありません" : "Git リポジトリではありません";
}
