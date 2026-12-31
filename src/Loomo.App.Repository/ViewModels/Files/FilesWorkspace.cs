using System.IO;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.Core.Files;
using sk0ya.Loomo.Services;

namespace sk0ya.Loomo.App.ViewModels;

/// <summary>箱のファイル一覧が、どのワークスペースにも共通で使うもの。</summary>
/// <param name="History">ファイル操作の取り消しは 1 本。ワークスペースをまたいだ移動も同じ順に戻る。</param>
public sealed record FilesBoardServices(
    IFilePlacesProvider Places,
    FileOperationHistory History,
    IFileMoveParticipant? Moves = null,
    IFileThumbnailService? Thumbnails = null,
    IShellFileOperations? Shell = null,
    IQuickAccessService? QuickAccess = null,
    GitAskPassServer? AskPass = null);

/// <summary>箱のファイル一覧で開いているワークスペース 1 つぶん：フォルダーの組・git の様子・部屋から借りたピンと最近の項目と、
/// それを見るカラム（同じワークスペースを 2 枚で見ることもある）。</summary>
internal sealed class FilesWorkspace : IDisposable
{
    private readonly string _folder;
    private readonly FilesBoardServices _services;
    private readonly Action<FilesColumnViewModel> _attach;
    private readonly WorkspaceService _workspace = new();
    private readonly GitWorkspaceStatus _status;
    private readonly GitRepositoryChips _chips;
    private readonly RoomPins _pins;
    private readonly RecentItemsViewModel _recent = new(new RecentUsageService());
    private readonly List<FilesColumnViewModel> _columns = [];

    public FilesWorkspace(string folder, FilesBoardServices services, IFilesRooms rooms,
        Action<FilesColumnViewModel> attach, Action<RepositoryActionRequest> repository)
    {
        (_folder, _services, _attach) = (folder, services, attach);
        _workspace.OpenFolder(folder);
        var catalog = new GitRepositoryCatalog(_workspace);
        _status = new GitWorkspaceStatus(catalog, _workspace);
        var actions = new RepositoryActions(new GitService(_workspace, services.AskPass, catalog));
        actions.Requested += (_, request) => repository(request);
        _chips = new GitRepositoryChips(_status, actions);
        _pins = new RoomPins(_workspace, pin => rooms.PinAsync(folder, pin), Take, () => HasRoom);
        _pins.PinsChanged += (_, _) => PlacesChanged?.Invoke();
        _recent.Changed += (_, _) => PlacesChanged?.Invoke();
        _status.StatusLoaded += (_, _) => UiDispatch.Post(_owner, () => PlacesChanged?.Invoke());   // 入れ子のリポジトリが見つかった
    }

    private readonly System.Windows.Threading.Dispatcher? _owner = UiDispatch.CurrentOwner();

    /// <summary>「場所」に出すもの（ピン・最近の項目・リポジトリ）が変わった。</summary>
    public event Action? PlacesChanged;

    public FilesPlacesSource Places => new(_folder, _workspace.Folders, _status.Catalog.KnownRepositories ?? [], _chips, _pins.AllPins, _recent);

    /// <summary>タブとして開いているか。</summary>
    public bool HasRoom { get; private set; } = true;

    public void SetHasRoom(bool on)
    {
        HasRoom = on;
        _chips.SetHasRoom(on);
        foreach (var column in _columns)
            column.SetHasRoom(on);
    }

    /// <summary>前回の場所と並べ方。</summary>
    public FilesColumnSnapshot? Saved { get; init; }

    /// <summary>部屋で足し外ししたフォルダーに合わせる。</summary>
    public void SetFolders(IReadOnlyList<string> folders)
    {
        foreach (var gone in _workspace.Folders.Skip(1).Where(f => folders.All(n => !Same(n, f))).ToList())
            _workspace.RemoveFolder(gone);
        foreach (var added in folders.Where(n => _workspace.Folders.All(f => !Same(n, f))))
            _workspace.AddFolder(added);
    }

    private static bool Same(string a, string b) => string.Equals(WorkspacePaths.Normalize(a), WorkspacePaths.Normalize(b), StringComparison.OrdinalIgnoreCase);

    public bool Owns(FilesColumnViewModel column) => _columns.Contains(column);

    /// <summary>まだどの枚にも出していないカラム。足りなければ作り、<paramref name="place"/>（無ければ前回の場所か、1 枚目と同じ場所）を出す。</summary>
    public FilesColumnViewModel Column(Func<FilesColumnViewModel, bool> taken, string? place)
    {
        if (_columns.FirstOrDefault(c => !taken(c)) is { } free)
            return free;
        var column = new FilesColumnViewModel(_workspace,
            FolderTreeCommandHandler.Unconfined(_workspace, _services.History, _services.Moves), _pins,
            _services.Thumbnails, _status, _chips, _services.Shell, _services.QuickAccess);
        var snapshot = _columns.Count == 0 ? Saved : _columns[0].Capture();
        if (place is null && snapshot?.CurrentFolder is null && !Directory.Exists(_folder))
            place = _folder;   // 見つからないことを、そのフォルダーの場所で知らせる
        if (place is not null)
            (snapshot ??= new FilesColumnSnapshot()).CurrentFolder = place;
        column.Restore(snapshot, _folder);
        column.SetHasRoom(HasRoom);
        _attach(column);
        _columns.Add(column);
        return column;
    }

    public void Take(FilesFacts facts)
    {
        _pins.Take(facts.Pins);
        _recent.Show(facts.RecentFiles, facts.FrequentFolders);
    }

    public void Suspend()
    {
        _status.Paused = true;
        foreach (var column in _columns)
            column.Suspend();
    }

    public void Resume() => _status.Paused = false;

    public void Dispose()
    {
        foreach (var column in _columns)
            column.Dispose();
        _status.Dispose();
    }

    /// <summary>ピン留めの持ち主は部屋（§26.10）。付け外しは部屋へ頼み、返ってきた一覧に合わせる。</summary>
    private sealed class RoomPins(IWorkspaceService workspace, Func<FilesPin, Task<FilesFacts?>> ask, Action<FilesFacts> take, Func<bool> hasRoom) : IFolderPinStore
    {
        private IReadOnlyList<string> _pins = [];

        public IReadOnlyList<string> AllPins => _pins;
        public event EventHandler? PinsChanged;

        public bool IsPinned(string fullPath) => _pins.Any(p => Same(p, fullPath));

        public bool CanPin(string fullPath)
            => hasRoom() && workspace.Contains(fullPath) && Directory.Exists(fullPath) && !IsPinned(fullPath) && workspace.Folders.All(f => !Same(f, fullPath));

        public void Pin(string fullPath) => Set(fullPath, on: true);
        public void Unpin(string fullPath) => Set(fullPath, on: false);

        private async void Set(string fullPath, bool on)
        {
            if (await ask(new FilesPin(fullPath, on)) is { } facts)
                take(facts);
            else
                ToastService.Warning("ワークスペースが応答しないため、ピン留めを変えられませんでした。");
        }

        public void Take(IReadOnlyList<string> pins)
        {
            if (pins.SequenceEqual(_pins))
                return;
            _pins = pins;
            PinsChanged?.Invoke(this, EventArgs.Empty);
        }
    }
}
