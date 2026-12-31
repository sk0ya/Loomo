using CommunityToolkit.Mvvm.ComponentModel;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.Core.Abstractions;

namespace sk0ya.Loomo.App.ViewModels;

/// <summary>ファイル操作の対象 1 つ（ツリーのノード・一覧の行・パスだけ分かっているもの）。</summary>
public interface IFileItem
{
    string FullPath { get; }
    string Name { get; }
    bool IsDirectory { get; }

    /// <summary>Shell 名前空間の項目。通常のファイル操作には渡さない。</summary>
    bool IsShellItem => false;

    /// <summary>ツリーの見出し（ワークスペースフォルダー自身）。複製・圧縮の対象にしない。</summary>
    bool IsWorkspaceFolderRoot => false;
}

/// <summary>パスだけで指す対象（エディタの見出しなど、行を持たない呼び出し元用）。</summary>
public sealed record FileItem(string FullPath, bool IsDirectory = false) : IFileItem
{
    public string Name => Path.GetFileName(FullPath.TrimEnd('\\', '/'));
}

/// <summary>
/// エクスプローラー（ツリー）とファイル一覧に共通のファイル操作。違うのは「作成先はどこか」「終わったあとどう読み直すか」
/// 「Git をどこに聞くか」だけで、そこを抽象メンバーにしている。検証や I/O の失敗は <see cref="InvalidOperationException"/>
/// で返し、人に見せるのは <see cref="FileCommands"/>。
/// </summary>
public abstract class FileOperationsViewModel : ObservableObject
{
    protected readonly IWorkspaceService _workspace;
    protected readonly FolderTreeCommandHandler _commands;
    private readonly IShellFileOperations? _givenShell;
    private readonly IQuickAccessService? _givenQuickAccess;
    private IShellFileOperations? _shell;
    private IQuickAccessService? _quickAccess;

    protected FileOperationsViewModel(IWorkspaceService workspace, FolderTreeCommandHandler commands,
        IShellFileOperations? shellOperations, IQuickAccessService? quickAccess)
    {
        _workspace = workspace;
        _commands = commands;
        _givenShell = shellOperations;
        _givenQuickAccess = quickAccess;
    }

    // ===== 画面ごとに違うところ =====

    /// <summary>新規作成・貼り付けの置き場所。無ければ null。</summary>
    public abstract string? GetTargetDirectory(IFileItem? item);

    /// <summary>その上にドロップしたときの置き場所。</summary>
    public virtual string? DropTargetFor(IFileItem? item) => GetTargetDirectory(item);

    /// <summary>ディスクの変化を画面へ映す。<paramref name="created"/> は、できれば選んでほしい項目。</summary>
    protected abstract void Reload(string? created = null);

    /// <summary>ピン留め（ツリーとファイル一覧で共有・§26.10）。</summary>
    public abstract IFolderPinStore Pins { get; }

    /// <summary>ワークスペースが開いているか。開いていなければ、ターミナルや Diff のように部屋の画面が要る項目は選べない。</summary>
    public virtual bool HasRoom => true;

    /// <summary>Git のメニューを出せるか（ワークスペースのリポジトリの中）。</summary>
    public abstract bool CanGit(string fullPath);

    /// <summary>そのパスを<b>中に持つ</b>リポジトリの根。入れ子のリポジトリの根そのものなら、その外側（§40.8.1）。</summary>
    protected abstract string? RepositoryRootContaining(string fullPath);

    /// <summary>クイックアクセスを変えた直後（短期キャッシュを捨てる機会）。</summary>
    protected virtual void OnQuickAccessChanged() { }

    // ===== 部屋への頼みごと（ShellWindow／箱が受ける） =====

    /// <summary>ファイルをエディタで開く。</summary>
    public event EventHandler<string>? FileActivated;
    /// <summary>名前の変更・移動のあと。開いているタブを新しいパスへ追従させる（フォルダーなら配下も）。</summary>
    public event EventHandler<EntryRenamedEventArgs>? EntryRenamed;
    /// <summary>削除のあと。該当（フォルダーなら配下）のタブを閉じる。</summary>
    public event EventHandler<string>? EntryDeleted;
    public event EventHandler<string>? OpenInBrowserRequested;
    /// <summary>フォルダーはそこへ cd、ファイルはパスをプロンプトへ入力する。</summary>
    public event EventHandler<TerminalSetRequest>? SetInTerminalRequested;
    /// <summary>「ペインへ送る ▸ Viewer」（§44.2）。</summary>
    public event EventHandler<string>? OpenInViewerRequested;
    public event EventHandler<FileCompareRequest>? CompareRequested;
    public event EventHandler<string>? SearchInFolderRequested;
    public event EventHandler<string>? GitBlameRequested;
    public event EventHandler<string>? GitHistoryRequested;

    protected void RaiseFileActivated(string fullPath) => FileActivated?.Invoke(this, fullPath);
    protected void RaiseEntryRenamed(string from, string to, bool isDirectory)
        => EntryRenamed?.Invoke(this, new EntryRenamedEventArgs(from, to, isDirectory));

    /// <summary>ファイルをエディタで開く。</summary>
    public virtual void OpenFile(string fullPath) => RaiseFileActivated(fullPath);

    private bool Exists(IFileItem item) => _commands.EntryExists(item.FullPath, item.IsDirectory);

    public void RequestOpenInBrowser(IFileItem item)
    {
        if (!item.IsDirectory && Exists(item))
            OpenInBrowserRequested?.Invoke(this, item.FullPath);
    }

    public void RequestSetInTerminal(IFileItem item)
    {
        if (Exists(item))
            SetInTerminalRequested?.Invoke(this, new TerminalSetRequest(item.FullPath, item.IsDirectory));
    }

    public void RequestOpenInViewer(IFileItem item)
    {
        if (Exists(item))
            OpenInViewerRequested?.Invoke(this, item.FullPath);
    }

    /// <summary>Diff ペインでの比較。ファイル同士かフォルダー同士（§24.5.3）で、左が先に選んだ方。
    /// <paramref name="right"/> が null ならクリップボードと比べる（ファイルだけ）。</summary>
    public void RequestCompare(IFileItem left, IFileItem? right)
    {
        if (Exists(left) && (right is null ? !left.IsDirectory : right.IsDirectory == left.IsDirectory && Exists(right)))
            CompareRequested?.Invoke(this, new FileCompareRequest(left.FullPath, right?.FullPath));
    }

    /// <summary>検索へ送れるフォルダーか。検索はワークスペースを対象にする道具なので、外は渡さない。</summary>
    public bool CanSearchIn(IFileItem item) => item.IsDirectory && Exists(item) && _workspace.Contains(item.FullPath);

    public void RequestSearchInFolder(IFileItem item)
    {
        if (CanSearchIn(item))
            SearchInFolderRequested?.Invoke(this, item.FullPath);
    }

    public void RequestGitBlame(IFileItem item)
    {
        if (!item.IsDirectory && Exists(item) && CanGit(item.FullPath))
            GitBlameRequested?.Invoke(this, item.FullPath);
    }

    public void RequestGitHistory(IFileItem item)
    {
        if (Exists(item) && CanGit(item.FullPath))
            GitHistoryRequested?.Invoke(this, item.FullPath);
    }

    public bool CanAddToGitignore(string fullPath) => RepositoryRootContaining(fullPath) is not null;

    /// <summary>それを中に持つリポジトリの根の .gitignore へ 1 行足す（フォルダーは末尾に "/"・同じ行があれば足さない）。</summary>
    public void AddToGitignore(IFileItem item)
    {
        if (RepositoryRootContaining(item.FullPath) is { } root && Exists(item)
            && _commands.AddToGitignore(root, item.FullPath, item.IsDirectory))
            Reload();
    }

    // ===== 作る・変える・消す =====

    /// <summary>指定フォルダーの直下に空のファイル／フォルダーを作り、そのフルパスを返す。</summary>
    public string CreateEntry(string parentDirectory, string name, bool isDirectory)
    {
        EnsureFileSystemPath(parentDirectory);
        var created = _commands.Create(parentDirectory, name, isDirectory);
        Reload(created);
        return created;
    }

    /// <summary>新規作成の置き場所（フォルダーと、それを含む .NET プロジェクト）。プロジェクトはワークスペースの
    /// フォルダーより上へは探しにいかない。</summary>
    public NewFileLocation NewFileLocationFor(string directory)
        => NewFileLocation.For(directory, _workspace.FolderFor(directory));

    /// <summary>新規作成の窓に出す作成先（ワークスペースからの見え方。外ならフルパス）。</summary>
    public string DisplayPathFor(string directory)
    {
        var display = _workspace.ToDisplayPath(directory);
        return string.IsNullOrEmpty(display) || display == "." ? Path.GetFileName(directory.TrimEnd('\\', '/')) : display;
    }

    /// <summary>テンプレートから作る（取り消しは Ctrl+Z の 1 手）。</summary>
    public async Task<NewFileCreation> CreateFromTemplateAsync(
        NewFileTemplate template, string name, NewFileLocation location, CancellationToken cancellationToken)
    {
        EnsureFileSystemPath(location.Directory);
        var creation = await NewFileTemplateCreator.CreateAsync(template, name, location, _commands, cancellationToken);
        Reload(creation.Created.FirstOrDefault());
        return creation;
    }

    /// <summary>名前を変え、変更後のフルパスを返す。</summary>
    public string RenameEntry(IFileItem item, string newName)
    {
        EnsureFileSystemPath(item.FullPath);
        var oldPath = Path.GetFullPath(item.FullPath);
        var newPath = _commands.Rename(oldPath, newName, item.IsDirectory);
        if (string.Equals(oldPath, newPath, StringComparison.Ordinal))
            return oldPath;
        Reload(newPath);
        RaiseEntryRenamed(oldPath, newPath, item.IsDirectory);
        return newPath;
    }

    /// <summary>ゴミ箱へ送る（完全削除ではない）。</summary>
    public void DeleteEntry(IFileItem item)
    {
        EnsureFileSystemPath(item.FullPath);
        var path = Path.GetFullPath(item.FullPath);
        _commands.Delete(path, item.IsDirectory);
        Reload();
        EntryDeleted?.Invoke(this, path);
    }

    /// <summary>コピー（<paramref name="move"/> が false）または移動する。貼り付け元はどこでもよい（Explorer からも来る）。
    /// 同名があれば <paramref name="resolver"/> に聞き、無ければ「 - コピー」を付ける。</summary>
    public FilePasteResult PasteEntry(string targetDirectory, string sourcePath, bool move,
        Func<FileConflictContext, FileConflictDecision>? resolver = null)
    {
        EnsureFileSystemPath(targetDirectory);
        EnsureFileSystemPath(sourcePath);
        var source = Path.GetFullPath(sourcePath);
        var isDirectory = _commands.DirectoryExists(source);
        var result = _commands.PasteWithConflict(targetDirectory, source, move, resolver);
        if (result.DestinationPath is { } destination)
        {
            Reload(destination);
            if (move)
                RaiseEntryRenamed(source, destination, isDirectory);
        }
        return result;
    }

    /// <summary>複製できるか。見出し（ワークスペースフォルダー自身）は複製先が外になるので除く。</summary>
    public static bool CanDuplicate(IFileItem item) => !item.IsShellItem && !item.IsWorkspaceFolderRoot;

    /// <summary>同じフォルダーへ「 - コピー」を付けて複製する。対象外なら null。</summary>
    public string? DuplicateEntry(IFileItem item)
        => CanDuplicate(item) && Path.GetDirectoryName(Path.GetFullPath(item.FullPath)) is { } parent
            ? PasteEntry(parent, item.FullPath, move: false).DestinationPath
            : null;

    /// <summary>同じ場所の ZIP にまとめ、そのフルパスを返す。取り消し・キャンセルで作りかけは残らない。</summary>
    public async Task<string> CompressEntriesAsync(IEnumerable<IFileItem> items, CancellationToken cancellationToken = default)
    {
        var archive = await _commands.CompressToZipAsync(
            items.Where(CanDuplicate).Select(item => item.FullPath).ToArray(), cancellationToken);
        Reload(archive);
        return archive;
    }

    private static void EnsureFileSystemPath(string path)
    {
        if (FolderTreeShellNamespaces.IsShellPath(path))
            throw new InvalidOperationException("Shell 名前空間の項目は通常のファイル操作へ渡せません。");
    }

    /// <summary>「相対パスをコピー」用。基準は所属するワークスペースフォルダー（プライマリ固定だと「..\..\」だらけになる）。
    /// どのフォルダーにも属さなければフルパスのまま。</summary>
    public string RelativePathFor(IFileItem item)
    {
        if (item.IsShellItem)
            return item.FullPath;
        var full = Path.GetFullPath(item.FullPath);
        return _workspace.FolderFor(full) is { } owner ? Path.GetRelativePath(owner, full) : full;
    }

    // ===== 元に戻す／やり直す =====

    /// <summary>ファイル操作の履歴。同じプロセスの画面で 1 本を共有する。</summary>
    public FileOperationHistory History => _commands.History;

    /// <summary>1 回の「元に戻す」でまとめて戻したい一連の操作をくくる。</summary>
    public IDisposable BeginFileOperationBatch() => History.BeginBatch();

    public FileOperationResult UndoFileOperation() => ApplyHistoryResult(History.Undo());

    /// <summary>やり直す（ZIP の作り直しで画面を塞がないよう非同期）。</summary>
    public async Task<FileOperationResult> RedoFileOperationAsync(CancellationToken cancellationToken = default)
        => ApplyHistoryResult(await History.RedoAsync(cancellationToken));

    private FileOperationResult ApplyHistoryResult(FileOperationResult result)
    {
        Reload(result.RevealPath);
        foreach (var effect in result.Effects)
        {
            if (effect.MovedFrom is not null && effect.MovedTo is not null)
                RaiseEntryRenamed(effect.MovedFrom, effect.MovedTo, effect.IsDirectory);
            if (effect.Removed is not null)
                EntryDeleted?.Invoke(this, effect.Removed);
        }
        return result;
    }

    // ===== Windows の Shell とクイックアクセス =====

    public IShellFileOperations ShellOperations => _shell ??= _givenShell ?? new ShellFileOperations();

    /// <summary>Explorer のクイックアクセス。こちらには写しを持たず、Explorer を正本として扱う。</summary>
    public IQuickAccessService QuickAccess => _quickAccess ??= _givenQuickAccess ?? new WindowsQuickAccessService();

    public bool CanPinToQuickAccess(IEnumerable<IFileItem> items)
        => QuickAccess.IsAvailable && QuickAccessTargets(items).Any(QuickAccess.CanPin);

    public bool CanUnpinFromQuickAccess(IEnumerable<IFileItem> items)
        => QuickAccess.IsAvailable && QuickAccessTargets(items).Any(QuickAccess.IsPinned);

    /// <summary>ピン留め／解除。Explorer の照会と反映待ちで秒単位かかるので UI スレッドの外で行う。ピン済みかどうかは
    /// サービス側の最新の照会に任せる——手元のキャッシュで先に弾くと、期限切れのとき押しても黙って何も起きない。</summary>
    public async Task<QuickAccessBatchResult> SetQuickAccessPinnedAsync(IEnumerable<IFileItem> items, bool pin)
    {
        var targets = QuickAccessTargets(items).ToList();
        try { return await (pin ? QuickAccess.PinManyAsync(targets) : QuickAccess.UnpinManyAsync(targets)); }
        finally { OnQuickAccessChanged(); }
    }

    /// <summary>混ざった選択では、実在のフォルダーだけを対象にする。</summary>
    internal static IEnumerable<string> QuickAccessTargets(IEnumerable<IFileItem> items)
        => items.Where(item => item.IsDirectory && !item.IsShellItem).Select(item => item.FullPath);
}
