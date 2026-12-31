using CommunityToolkit.Mvvm.Input;
using sk0ya.Loomo.Core.Files;

namespace sk0ya.Loomo.App.ViewModels;

/// <summary>FolderTreeViewModel のルート/ピン管理パート：ワークスペースフォルダーごとのピン留めフォルダの
/// 切替候補（RootOptions）の増減・選択と、表示ルートの差し替え。</summary>
public sealed partial class FolderTreeViewModel : IFolderPinStore
{
    // ===== IFolderPinStore（ファイル一覧と共有する窓口・§26.10） =====
    // ピンの実体・永続化はここが持ったまま、読み書きの口だけを interface で開ける。

    /// <summary>全ワークスペースフォルダーぶんのピン（マルチルートではフォルダーをまたいで集める）。
    /// 保存用の <see cref="PinnedFolders"/> はプライマリぶんだけなので別物。</summary>
    public IReadOnlyList<string> AllPins => _roots.Values.SelectMany(state => state.Pins).ToList();

    bool IFolderPinStore.IsPinned(string fullPath) => IsPinnedPath(fullPath);

    /// <summary>ピン留めできるか。実在しない・ワークスペース外・フォルダー自身・既にピン留め済みは対象外。</summary>
    public bool CanPin(string fullPath)
    {
        if (string.IsNullOrEmpty(fullPath) || FolderTreeShellNamespaces.IsShellPath(fullPath))
            return false;
        var full = Path.GetFullPath(fullPath);
        if (!_query.DirectoryExists(full) || IsPinnedPath(full))
            return false;

        return StateFor(full) is { } state && !PathsEqual(full, state.FolderPath)
            && WorkspacePaths.IsWithin(state.FolderPath, full);
    }

    void IFolderPinStore.Pin(string fullPath) => PinFolder(fullPath);

    void IFolderPinStore.Unpin(string fullPath) => UnpinFolder(fullPath);

    /// <summary>ピンの増減。実体はルート状態の変更通知と同じ（切替でも飛ぶが、
    /// 受け側は一覧を引き直すだけなので余分に飛んでも困らない）。</summary>
    event EventHandler? IFolderPinStore.PinsChanged
    {
        add => RootStateChanged += value;
        remove => RootStateChanged -= value;
    }

    /// <summary>fullPath がピン留め済みか（属するワークスペースフォルダー基準）。</summary>
    public bool IsPinnedPath(string fullPath)
    {
        if (fullPath.Length == 0 || FolderTreeShellNamespaces.IsShellPath(fullPath))
            return false;
        var full = Path.GetFullPath(fullPath);

        return StateFor(full)?.Pins.Contains(full, StringComparer.OrdinalIgnoreCase) == true;
    }

    /// <summary>fullPath のピンを持つフォルダーの状態。フォルダーが1つなら、その外を指すピン（保存値）もそこが持つ。</summary>
    private FolderTreeRootState? StateFor(string fullPath)
        => _roots.Count == 1 ? _roots.Values.First() : ContainingRoot(fullPath);

    /// <summary>fullPath を含むワークスペースフォルダーの状態（入れ子の登録では最も深いもの）。どこにも属さなければ null。</summary>
    private FolderTreeRootState? ContainingRoot(string fullPath)
        => _roots.Values.Where(state => WorkspacePaths.IsWithin(state.FolderPath, fullPath)).MaxBy(state => state.FolderPath.Length);

    /// <summary>フォルダをピン留めし、そのフォルダーが属するワークスペースフォルダーの切替候補へ追加する。</summary>
    public void PinFolder(string fullPath)
    {
        if (!CanPin(fullPath))
            return;
        StateFor(Path.GetFullPath(fullPath))!.AddPins([fullPath]);
        RootStateChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>ピン留めを解除する。表示中のパスだった場合は、そのルートの表示をルート自身へ戻す。</summary>
    public void UnpinFolder(string fullPath)
    {
        if (FolderTreeShellNamespaces.IsShellPath(fullPath)
            || StateFor(Path.GetFullPath(fullPath)) is not { } state
            || state.FindOption(Path.GetFullPath(fullPath)) is not { IsPinned: true } option)
            return;

        state.RootOptions.Remove(option);
        if (PathsEqual(option.FullPath, state.DisplayedPath))
            Show(state, state.RootOptions[0]);
        RootStateChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>ワークスペースから取り除く（複数フォルダー時、見出しの右クリックから）。</summary>
    public void RemoveFromWorkspace(FileNodeViewModel node)
    {
        if (node.IsWorkspaceFolderRoot)
            _workspace.RemoveFolder(node.RootKey);
    }

    /// <summary>ワークスペースからフォルダーをパス指定で取り除く（切替ポップアップのフォルダー行から）。
    /// プライマリ（先頭）は取り除かれない（<c>WorkspaceService.RemoveFolder</c> 側の判定）。</summary>
    public void RemoveFolderFromWorkspace(string path) => _workspace.RemoveFolder(path);

    /// <summary>フォルダーをワークスペースへ追加する（「フォルダーをワークスペースに追加」ボタン）。
    /// 実在しない・既存フォルダーと祖先/子孫関係のパスは WorkspaceService 側で無視されるので、
    /// 実際に増えたかどうかを返す（呼び出し側が「無視した理由」を出せるように）。</summary>
    public bool AddFolderToWorkspace(string path)
    {
        if (!_query.DirectoryExists(path))
            return false;

        var before = _workspace.Folders.Count;
        _workspace.AddFolder(path);
        return _workspace.Folders.Count > before;
    }

    /// <summary>スナップショット保存用：プライマリ以外のワークスペースフォルダーごとの
    /// パス・ピン留め・表示中サブフォルダー。単一フォルダー時は空。</summary>
    public IReadOnlyList<WorkspaceFolderPin> CaptureAdditionalFolders()
        => _workspace.Folders.Skip(1).Select(folder => _roots.GetValueOrDefault(folder)).OfType<FolderTreeRootState>()
            .Select(state => new WorkspaceFolderPin
            {
                FolderPath = state.FolderPath,
                PinnedFolders = state.Pins.ToList(),
                TreeRootPath = state.DisplayOverride,
            }).ToList();

    /// <summary>スナップショット復元用：保存されていたプライマリ以外のワークスペースフォルダーを
    /// 追加し、フォルダーごとのピン留め・表示中サブフォルダーを復元する。LoadRoot の直後に呼ぶ。
    /// LoadRoot 同様、復元中は RootStateChanged を発火しない（保存イベントの多重発火を避ける）。</summary>
    public void RestoreAdditionalFolders(IReadOnlyList<WorkspaceFolderPin> pins)
    {
        try { RestoreAdditionalFoldersCore(pins); }
        finally { PrunePendingViewStateToLoadableRoots(); }
    }

    private void RestoreAdditionalFoldersCore(IReadOnlyList<WorkspaceFolderPin> pins)
    {
        if (pins.Count == 0)
            return;

        _suppressFoldersChangedReaction = true;
        try
        {
            foreach (var pin in pins)
                if (!string.IsNullOrWhiteSpace(pin.FolderPath) && _query.DirectoryExists(pin.FolderPath))
                    _workspace.AddFolder(pin.FolderPath);
        }
        finally
        {
            _suppressFoldersChangedReaction = false;
        }

        ReconcileRootStates();

        foreach (var pin in pins)
        {
            if (string.IsNullOrWhiteSpace(pin.FolderPath)
                || !_roots.TryGetValue(Path.GetFullPath(pin.FolderPath), out var state))
                continue;

            state.AddPins(pin.PinnedFolders);
            if (pin.TreeRootPath is { Length: > 0 } treeRoot && state.FindOption(treeRoot) is { } option)
                Show(state, option);
        }
    }

    [RelayCommand]
    private void UnpinCurrentRoot()
    {
        if (!IsMultiRootWorkspace && SelectedRootOption is { IsPinned: true } option)
            UnpinFolder(option.FullPath);
    }

    /// <summary>複数フォルダー時、見出しの右クリックメニュー（ピン留めフォルダーへ切替）から呼ばれる。</summary>
    public void SwitchRootOption(FileNodeViewModel headerNode, FolderRootOption option)
    {
        if (!_roots.TryGetValue(headerNode.RootKey, out var state))
            return;
        Show(state, option);
        RootStateChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>見出しノードの切替候補（ワークスペースフォルダー自身＋そのフォルダー内のピン留め）。
    /// 単一フォルダー時／該当なしは空。「ピン留めフォルダーへ切替」サブメニューの構築に使う。</summary>
    public IReadOnlyList<FolderRootOption> RootOptionsFor(FileNodeViewModel headerNode)
        => _roots.GetValueOrDefault(headerNode.RootKey)?.RootOptions ?? [];

    /// <summary>見出しノードが現在表示中の候補（サブメニューのチェックマーク表示に使う）。</summary>
    public FolderRootOption? SelectedRootOptionFor(FileNodeViewModel headerNode)
        => _roots.GetValueOrDefault(headerNode.RootKey)?.SelectedRootOption;

    /// <summary>フォルダーの表示ルートを <paramref name="option"/>（null なら <see cref="FolderTreeRootState.DisplayedPath"/> のまま）へ
    /// 差し替える。ワークスペースの確定はしない。保存を促す <see cref="RootStateChanged"/> は呼び出し側が出す
    /// （復元の途中では出さないため）。</summary>
    private void Show(FolderTreeRootState state, FolderRootOption? option)
    {
        var previous = state.DisplayedPath;
        state.SelectedRootOption = option;
        state.DisplayedPath = option?.FullPath ?? previous;
        if (!IsMultiRootWorkspace)
            ShowSingle(state);
        else if (!PathsEqual(previous, state.DisplayedPath))
            RebuildMultiRootNodes();
    }

    /// <summary>フォルダーが1つのときの表示：表示ルートの中身を最上段に並べる。</summary>
    private void ShowSingle(FolderTreeRootState state)
    {
        OnPropertyChanged(nameof(SelectedRootOption));
        RootLabel = FolderTreeRootState.NameOf(state.DisplayedPath);

        // 検索の画面の既定の開始フォルダーを表示ルートへ追従させる。
        CurrentRootChanged?.Invoke(this, state.DisplayedPath);

        // 旧ルートの内容を残さない（git 読込の継続でこのルートのツリーが投入される）。
        // ignore 非表示・差分マークは git に依存するため、空 git でフル描画して直後に
        // 訂正するより、git 完了後の 1 回の反映でちらつきなく投入する。
        Nodes.Clear();
        HasVisibleNodes = false;
        EmptyMessage = "";
        RefreshRoot(state);
    }

    private static IEnumerable<FileNodeViewModel> Walk(IEnumerable<FileNodeViewModel> nodes)
    {
        foreach (var node in nodes)
        {
            yield return node;
            foreach (var child in Walk(node.Children))
                yield return child;
        }
    }

    // テーマの明暗が変わるとアイコンの配色が入れ替わるので、読込済みノードに引き直させる。
    // アイコン自体は DynamicResource ではなく描画済みの DrawingImage なので、自動では追随しない。
    private void RefreshIcons()
    {
        foreach (var node in Walk(Nodes))
            node.RefreshIcon();
    }

    internal static bool PathsEqual(string a, string b)
        => string.Equals(
            NormalizeRootPath(a), NormalizeRootPath(b), StringComparison.OrdinalIgnoreCase);

    private static string NormalizeRootPath(string path)
        => FolderTreeShellNamespaces.TryNormalize(path, null, out var normalized)
            ? normalized.TrimEnd('\\', '/')
            : path.TrimEnd('\\', '/');
}
