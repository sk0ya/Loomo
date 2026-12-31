using sk0ya.Loomo.App.Services;

namespace sk0ya.Loomo.App.ViewModels;

/// <summary>ファイル操作のうち、ツリーだけの部分（共通は <see cref="FileOperationsViewModel"/>）。</summary>
public sealed partial class FolderTreeViewModel
{
    /// <summary>フォルダーならその中、ファイルならその親、未選択なら表示中のルート。Shell の項目には作れない。</summary>
    public override string? GetTargetDirectory(IFileItem? item)
        => CurrentRoot is not { } root || FolderTreeShellNamespaces.IsShellPath(root) || item is { IsShellItem: true } ? null
            : item is null ? root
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

    public override bool CanGit(string fullPath) => ContainingRoot(fullPath) is { GitState.IsGitRepository: true };

    /// <summary><paramref name="fullPath"/> を<b>中に持つ</b>リポジトリ（表示ルートの状態が知っているうちいちばん深いもの）の根。
    /// パスが入れ子のリポジトリの根そのもの（work/app/vendor/lib）なら、その外側のリポジトリ——「入れ子のリポジトリを
    /// 外側で無視する」は外側の .gitignore に書く操作なので。</summary>
    protected override string? RepositoryRootContaining(string fullPath)
        => ContainingRoot(fullPath)?.GitState.Repositories
            .FirstOrDefault(r => FilePathRelations.IsAncestorOf(r.Root, fullPath))?.Root;
}
