using sk0ya.Loomo.App.Services;

namespace sk0ya.Loomo.App.ViewModels;

/// <summary>ファイル操作のうち、ツリーだけの部分（共通は <see cref="FileOperationsViewModel"/>）。</summary>
public sealed partial class FolderTreeViewModel
{
    /// <summary>フォルダーならその中、ファイルならその親、未選択なら表示中のルート。Shell の項目には作れない。</summary>
    public override string? GetTargetDirectory(IFileItem? item)
        => _currentRoot is null || FolderTreeShellNamespaces.IsShellPath(_currentRoot) || item is { IsShellItem: true } ? null
            : item is null ? _currentRoot
            : item.IsDirectory ? item.FullPath : Path.GetDirectoryName(item.FullPath);

    protected override void Reload(string? created = null) => RefreshWorkspace();

    public override IFolderPinStore Pins => this;

    public void NotifySelected(string fullPath) => _workspace.SelectedPath = fullPath;

    /// <summary>FolderTree 外で行われた移動をツリーと開いているエディタへ通知する。</summary>
    public void NotifyEntryMoved(string oldPath, string newPath, bool isDirectory)
    {
        RefreshWorkspace();
        RaiseEntryRenamed(oldPath, newPath, isDirectory);
    }

    public override void OpenFile(string fullPath)
    {
        _workspace.SelectedPath = fullPath;
        if (_commands.FileExists(fullPath))
            RaiseFileActivated(fullPath);
    }

    public void NotifyPreviewRequested(string fullPath)
    {
        _workspace.SelectedPath = fullPath;
        if (_commands.FileExists(fullPath))
            FilePreviewRequested?.Invoke(this, fullPath);
    }

    /// <summary>この項目をファイル一覧で開くよう要求する。フォルダーはそこを開き、ファイルは親を開いてその行を選ぶ。</summary>
    public void RequestRevealInFilesPane(IFileItem item)
    {
        if (_commands.EntryExists(item.FullPath, item.IsDirectory))
            RevealInFilesPaneRequested?.Invoke(this, item.FullPath);
    }

    public override bool CanGit(string fullPath) => GitContextForPath(fullPath) is { State.IsGitRepository: true };

    protected override string? RepositoryRootContaining(string fullPath)
        => GitContextForPath(fullPath) is { State.IsGitRepository: true } context
            ? RepositoryRootFor(fullPath, context.State) : null;

    /// <summary><paramref name="fullPath"/> を<b>中に持つ</b>リポジトリ（表示ルートの状態が知っているうちいちばん深いもの）の根。
    /// パスが入れ子のリポジトリの根そのもの（work/app/vendor/lib）なら、その外側のリポジトリ——「入れ子のリポジトリを
    /// 外側で無視する」は外側の .gitignore に書く操作なので。</summary>
    private static string? RepositoryRootFor(string fullPath, GitTreeState state)
    {
        var normalized = sk0ya.Loomo.Core.Files.WorkspacePaths.Normalize(fullPath);
        return state.Repositories
            .FirstOrDefault(r => sk0ya.Loomo.Core.Files.WorkspacePaths.IsWithin(r.Root, normalized)
                                 && !PathsEqual(r.Root, normalized))?.Root;
    }

    private (string FolderRoot, GitTreeState State)? GitContextForPath(string fullPath)
    {
        string full;
        try { full = Path.GetFullPath(fullPath); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        { return null; }

        if (_multiRootStates.Count == 0)
        {
            var root = _workspace.PrimaryFolder;
            return root is not null && IsPathWithin(full, root)
                ? (root, _gitState)
                : null;
        }

        // マルチルートで入れ子の登録がある場合は、最も深いルートを採用する。
        foreach (var state in _multiRootStates.Values
                     .OrderByDescending(s => s.FolderPath.Length))
            if (IsPathWithin(full, state.FolderPath))
                return (state.FolderPath, state.GitState);
        return null;
    }

    private static bool IsPathWithin(string path, string directory)
    {
        var fullPath = Path.GetFullPath(path).TrimEnd('\\', '/');
        var fullDirectory = Path.GetFullPath(directory).TrimEnd('\\', '/');
        return string.Equals(fullPath, fullDirectory, StringComparison.OrdinalIgnoreCase)
            || fullPath.StartsWith(fullDirectory + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
            || fullPath.StartsWith(fullDirectory + Path.AltDirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }
}
