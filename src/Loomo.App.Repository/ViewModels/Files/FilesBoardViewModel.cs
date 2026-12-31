using CommunityToolkit.Mvvm.ComponentModel;
using System.IO;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.Core.Files;

namespace sk0ya.Loomo.App.ViewModels;

/// <summary>ワークスペース 1 つ。開いているものは箱のタブの左から、開いていないものは最近使った順で渡す。</summary>
/// <param name="Folder">プライマリフォルダー。部屋を指す鍵でもある。</param>
/// <param name="IsActive">いま選んでいるタブか。</param>
/// <param name="IsOpen">タブとして開いているか。</param>
public sealed record FilesTab(string Folder, string Label, IReadOnlyList<string> Folders, bool IsActive, bool IsOpen = true, bool IsMissing = false);

/// <summary>並んでいる 1 枚：どのワークスペースの、どの一覧か。</summary>
public sealed partial class FilesBoardColumn(FilesTab tab, FilesColumnViewModel content) : ObservableObject
{
    [ObservableProperty] private FilesTab _tab = tab;
    public FilesColumnViewModel Content { get; } = content;
}

/// <summary>
/// 箱のファイル一覧（§26.10）。1／2／4 枚に分け、開いているワークスペースを<b>タブの左から順に</b>受け持つ。
/// 余った枚と、1 枚のときは、いま選んでいるワークスペース。人が選び直した枚は、そのワークスペースに留まる（開いていないものでもよい）。
/// <para>ツリーは階層を把握する道具、こちらは集合を処理する道具：ワークスペースをまたいで並べ、見比べて移す。</para>
/// </summary>
public sealed partial class FilesBoardViewModel : ObservableObject, IDisposable
{
    public const int MaxColumns = 4;

    private readonly FilesBoardStore _store;
    private readonly IFilesRooms _rooms;
    private readonly FilesBoardServices _services;
    private readonly FilesBoardState _state;
    private readonly Dictionary<string, FilesWorkspace> _workspaces = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>人が選んだワークスペース。最後の 1 つは、分けていないときのぶん。</summary>
    private readonly string?[] _chosen = new string?[MaxColumns + 1];
    /// <summary>前回の枚ごとのワークスペースと場所。1 度並べたら捨てる。</summary>
    private readonly FilesBoardSlot?[] _slots = new FilesBoardSlot?[MaxColumns];
    /// <summary>開いているものと、開いていないもの。</summary>
    private IReadOnlyList<FilesTab> _tabs = [], _closed = [];
    private HashSet<string> _missing = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>まだこちらで覚えていないワークスペースの、部屋のペインだった頃の場所と並べ方。</summary>
    public Func<string, FilesColumnSnapshot?>? Inherited { get; init; }

    /// <summary>ペインだった頃は、中身に合わせただけの幅も今の幅として書いていた。それは捨てる（人が決めた幅はフォルダーごとの側にある）。</summary>
    private FilesColumnSnapshot? Inherit(string folder)
    {
        var saved = Inherited?.Invoke(folder);
        if (saved is not null)
            saved.ColumnSettings = [];
        return saved;
    }

    public FilesBoardViewModel(FilesBoardStore store, IFilesRooms rooms, FilesBoardServices services)
    {
        (_store, _rooms, _services) = (store, rooms, services);
        _state = store.Load();
        _columnCount = _state.ColumnCount;
        for (var i = 0; i < Math.Min(MaxColumns, _state.Slots.Count); i++)
        {
            _slots[i] = _state.Slots[i];
            _chosen[i] = _slots[i] is { Chosen: true } slot ? slot.Folder : null;
        }
        Places = new FilesPlacesViewModel(services.Places, _state.CollapsedPlaces, collapsed =>
        {
            _state.CollapsedPlaces = collapsed;
            _store.Update(s => s.CollapsedPlaces = collapsed);
        });
    }

    /// <summary>左の「場所」。選んだものは、操作しているカラムに出る。</summary>
    public FilesPlacesViewModel Places { get; }

    public double PlacesWidth
    {
        get => _state.PlacesWidth;
        set
        {
            _state.PlacesWidth = value;
            _state.Clean();
            var width = _state.PlacesWidth;
            _store.Update(s => s.PlacesWidth = width);
        }
    }

    /// <summary>並んでいるカラム（左上から）。</summary>
    public IReadOnlyList<FilesBoardColumn> Columns { get; private set; } = [];

    /// <summary>並びが変わった（中身の入れ替わりも）。</summary>
    public event Action? Arranged;

    /// <summary>部屋で続きをする：一覧を閉じる。</summary>
    public event Action? CloseRequested;

    /// <summary>並べる枚数（1・2・4）。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOneColumn))]
    [NotifyPropertyChangedFor(nameof(IsTwoColumns))]
    [NotifyPropertyChangedFor(nameof(IsFourColumns))]
    private int _columnCount;

    /// <summary>操作しているカラム（更新・隠しファイルの相手）。</summary>
    [ObservableProperty] private FilesBoardColumn? _activeColumn;

    public bool IsOneColumn { get => ColumnCount == 1; set => Set(value, 1); }
    public bool IsTwoColumns { get => ColumnCount == 2; set => Set(value, 2); }
    public bool IsFourColumns { get => ColumnCount == 4; set => Set(value, 4); }

    private void Set(bool on, int count)
    {
        if (on)
            ColumnCount = count;
    }

    public double Width => _state.Width;
    public double Height => _state.Height;

    public void Resize(double width, double height)
    {
        (_state.Width, _state.Height) = (width, height);
        _state.Clean();
        double w = _state.Width, h = _state.Height;
        _store.Update(s => (s.Width, s.Height) = (w, h));
    }

    partial void OnColumnCountChanged(int value)
    {
        _store.Update(s => s.ColumnCount = value);
        Arrange();
    }

    /// <summary>いま画面に出ているか。</summary>
    public bool IsShown { get; private set; }

    public void Open()
    {
        IsShown = true;
        Arrange();
        ShowPlaces();
        _ = Places.LoadOutsideAsync();
        _ = FindMissingAsync();
        foreach (var column in Columns)
            column.Content.Resume();
        foreach (var folder in Columns.Select(c => c.Tab.Folder).Distinct(StringComparer.OrdinalIgnoreCase))
            _ = LoadFactsAsync(folder);
    }

    /// <summary>フォルダーの無くなったワークスペースを薄く出す。外れたネットワークドライブは答えが遅いので、裏で確かめる。</summary>
    private async Task FindMissingAsync()
    {
        var folders = _closed.Select(t => t.Folder).ToList();
        var missing = await Task.Run(() => folders.Where(f => !Directory.Exists(f)).ToHashSet(StringComparer.OrdinalIgnoreCase));
        if (missing.SetEquals(_missing))
            return;
        _missing = missing;
        ShowPlaces();
    }

    private void ShowPlaces()
    {
        if (IsShown)
            Places.Show([.. All.Select(t => t with { IsMissing = !t.IsOpen && _missing.Contains(t.Folder) })],
                ActiveColumn is { } active ? _workspaces.GetValueOrDefault(active.Tab.Folder)?.Places : null);
    }

    partial void OnActiveColumnChanged(FilesBoardColumn? value) => ShowPlaces();

    /// <summary>「場所」の項目を、操作しているカラムに出す。</summary>
    public void OpenPlace(FilesPlace place)
    {
        if (ActiveColumn is not { } column)
            return;
        if (place.Kind != FilesPlaceKind.Workspace)
            column.Content.OpenPlace(place);
        else if (SameFolder(column.Tab.Folder, place.FullPath))
            column.Content.Navigate(place.FullPath);
        else if (Find(place.FullPath) is { } tab)
            Choose(column, tab);
    }

    /// <summary>ワークスペースをタブで開く（もう開いていれば、そのタブへ移る）。</summary>
    public void OpenWorkspace(string folder)
    {
        CloseRequested?.Invoke();
        _rooms.OpenWorkspace(folder);
    }

    /// <summary>閉じている間は何も見張らない。選択・履歴・並びは残る。</summary>
    public void Close()
    {
        if (!IsShown)
            return;
        IsShown = false;
        Save();
        foreach (var workspace in _workspaces.Values)
            workspace.Suspend();
    }

    private void Save()
    {
        foreach (var column in Columns.DistinctBy(c => c.Tab.Folder, StringComparer.OrdinalIgnoreCase))
        {
            var snapshot = (ActiveColumn is { } active && SameFolder(active.Tab.Folder, column.Tab.Folder) ? active : column).Content.Capture();
            var folder = column.Tab.Folder;
            _state.Folders[folder] = snapshot;
            _store.Update(s => s.Folders[folder] = snapshot);
        }
        if (ColumnCount == 1 || Columns.Count == 0)
            return;
        List<FilesBoardSlot?> slots = [.. Columns.Select((c, i) => new FilesBoardSlot(c.Tab.Folder, c.Content.CurrentFolder, _chosen[i] is not null))];
        _store.Update(s => s.Slots = slots);
    }

    /// <summary>箱のタブが変わった（開いた・閉じた・並べ替えた・選んだ・フォルダーを足した）。</summary>
    /// <param name="closed">開いていないワークスペース。</param>
    public void SetTabs(IReadOnlyList<FilesTab> tabs, IReadOnlyList<FilesTab>? closed = null)
    {
        // 1 枚のときは選んでいるタブに付いて行く。
        if (!SameFolder(_tabs.FirstOrDefault(t => t.IsActive)?.Folder, tabs.FirstOrDefault(t => t.IsActive)?.Folder))
            _chosen[MaxColumns] = null;
        if (IsShown && tabs.Count == 0)
            Save();   // 開いたまま Loomo を終えると、閉じる前にタブが無くなる
        (_tabs, _closed) = (tabs, closed ?? []);
        Arrange();
        foreach (var gone in _workspaces.Keys.Where(f => tabs.All(t => !SameFolder(t.Folder, f)) && Columns.All(c => !SameFolder(c.Tab.Folder, f) || Find(f) is null)).ToList())
        {
            _workspaces[gone].Dispose();
            _workspaces.Remove(gone);
        }
        ShowPlaces();
    }

    public IReadOnlyList<FilesTab> Tabs => _tabs;
    public IReadOnlyList<FilesTab> ClosedTabs => _closed;
    private IEnumerable<FilesTab> All => _tabs.Concat(_closed);
    private FilesTab? Find(string? folder) => folder is null ? null : All.FirstOrDefault(t => SameFolder(t.Folder, folder));

    /// <summary>そのカラムを、別のワークスペースに替える。</summary>
    public void Choose(FilesBoardColumn column, FilesTab tab)
    {
        var index = Columns.ToList().IndexOf(column);
        if (index < 0)
            return;
        _chosen[ChosenAt(index)] = SameFolder(Default(index)?.Folder, tab.Folder) ? null : tab.Folder;
        Arrange();
        SetActive(Columns[index]);
        Save();
        _ = LoadFactsAsync(tab.Folder);
    }

    /// <summary>そのワークスペースのカラムで、目的の場所を出す。並んでいなければ、操作しているカラムを替える。</summary>
    public void Reveal(string folder, string path)
    {
        if (Find(folder) is not { } tab || Columns.Count == 0)
            return;
        if (Columns.FirstOrDefault(c => SameFolder(c.Tab.Folder, folder)) is { } shown)
            SetActive(shown);
        else
            Choose(ActiveColumn ?? Columns[0], tab);
        ActiveColumn?.Content.Reveal(path);
    }

    private int ChosenAt(int index) => ColumnCount == 1 ? MaxColumns : index;

    private FilesTab? ActiveTab => _tabs.FirstOrDefault(t => t.IsActive) ?? _tabs.FirstOrDefault();

    /// <summary>人が選んでいなければそこに出す、開いているワークスペース。分けた枚のほうが多ければ、余りは null。</summary>
    private FilesTab? Default(int index) => ColumnCount == 1 ? ActiveTab : _tabs.ElementAtOrDefault(index);

    private void Arrange()
    {
        for (var i = 0; i < _chosen.Length; i++)
            if (_chosen[i] is not null && _tabs.Count > 0 && Find(_chosen[i]) is null)
                _chosen[i] = null;
        if (!IsShown)
            return;
        // 余った枚は、タブを移っても見ていたワークスペースのまま。
        var tabs = Enumerable.Range(0, _tabs.Count == 0 ? 0 : ColumnCount)
            .Select(i => Find(_chosen[ChosenAt(i)]) ?? Default(i) ?? Find(Columns.ElementAtOrDefault(i)?.Tab.Folder ?? _slots[i]?.Folder) ?? ActiveTab!)
            .ToList();
        var workspaces = tabs.Select(WorkspaceOf).ToList();
        // ワークスペースの替わらない枚は中身もそのまま。先に決めないと、隣を替えたときに見ていた場所が入れ替わる。
        var contents = tabs.Select((_, i) => Columns.ElementAtOrDefault(i)?.Content is { } same && workspaces[i].Owns(same) ? same : null).ToList();
        var next = new List<FilesBoardColumn>();
        for (var i = 0; i < tabs.Count; i++)
        {
            var place = ColumnCount > 1 && SameFolder(_slots[i]?.Folder, tabs[i].Folder) ? _slots[i]!.Place : null;
            var content = contents[i] ??= workspaces[i].Column(contents.Contains, place);
            if (ColumnCount > 1)
                _slots[i] = null;
            if (Columns.FirstOrDefault(c => c.Content == content) is { } same)
            {
                same.Tab = tabs[i];
                next.Add(same);
            }
            else
                next.Add(new FilesBoardColumn(tabs[i], content));
        }
        if (next.SequenceEqual(Columns))
            return;
        var active = ActiveColumn;
        foreach (var hidden in Columns.Except(next))
        {
            if (Find(hidden.Tab.Folder) is not null)
                _state.Folders[hidden.Tab.Folder] = hidden.Content.Capture();
            hidden.Content.Suspend();
        }
        var added = next.Except(Columns).ToList();
        Columns = next;
        foreach (var column in added)
            column.Content.Resume();
        SetActive(active is not null && next.Contains(active) ? active : next.FirstOrDefault());
        OnPropertyChanged(nameof(Columns));
        Arranged?.Invoke();
    }

    private void SetActive(FilesBoardColumn? column)
    {
        ActiveColumn = column;
        foreach (var each in Columns)
            each.Content.IsActive = each == column && Columns.Count > 1;
    }

    private FilesWorkspace WorkspaceOf(FilesTab tab)
    {
        if (!_workspaces.TryGetValue(tab.Folder, out var workspace))
        {
            workspace = _workspaces[tab.Folder] = new FilesWorkspace(tab.Folder, _services, _rooms,
                column => Attach(tab.Folder, column), request => Do(tab.Folder, request))
            {
                Saved = _state.Folders.GetValueOrDefault(tab.Folder) ?? Inherit(tab.Folder),
            };
            workspace.PlacesChanged += () =>
            {
                if (SameFolder(ActiveColumn?.Tab.Folder, tab.Folder))
                    ShowPlaces();
            };
        }
        workspace.SetFolders(tab.Folders);
        workspace.SetHasRoom(tab.IsOpen);
        workspace.Resume();
        return workspace;
    }

    /// <summary>作ったカラムの頼みを、そのワークスペースの部屋へ繋ぐ。</summary>
    private void Attach(string folder, FilesColumnViewModel column)
    {
        void Do(FilesOrderKind kind, string path, bool isDirectory = false, string? other = null) => this.Do(folder, new FilesOrder(kind, path, isDirectory, other));
        column.Activated += (_, _) =>
        {
            if (Columns.FirstOrDefault(c => c.Content == column) is { } shown && shown != ActiveColumn)
                SetActive(shown);
        };
        column.FileActivated += (_, path) =>
        {
            CloseRequested?.Invoke();
            _rooms.OpenFile(folder, path);
        };
        column.OpenInBrowserRequested += (_, path) => Do(FilesOrderKind.Browser, path);
        column.SetInTerminalRequested += (_, r) => Do(FilesOrderKind.Terminal, r.FullPath, r.IsDirectory);
        column.OpenInViewerRequested += (_, path) => Do(FilesOrderKind.Viewer, path);
        column.CompareRequested += (_, r) => Do(FilesOrderKind.Compare, r.LeftPath, other: r.RightPath);
        column.SearchInFolderRequested += (_, path) => Do(FilesOrderKind.Search, path, isDirectory: true);
        column.GitBlameRequested += (_, path) => Do(FilesOrderKind.Blame, path);
        column.GitHistoryRequested += (_, path) => Do(FilesOrderKind.History, path);
        column.FolderNavigated += (_, path) => Do(FilesOrderKind.Visited, path, isDirectory: true);
        column.EntryRenamed += (_, e) => Do(FilesOrderKind.Moved, e.OldPath, e.IsDirectory, e.NewPath);
        column.QuickAccessChanged += (_, _) => _ = Places.LoadOutsideAsync(fresh: true);
        column.EntryDeleted += (_, path) => Do(FilesOrderKind.Deleted, path);
    }

    /// <summary>リポジトリの印から頼まれた、部屋の画面が要る操作。</summary>
    internal void Do(string folder, RepositoryActionRequest request)
    {
        FilesOrderKind? kind = request.Kind switch
        {
            RepositoryActionKind.SwitchBranch => FilesOrderKind.SwitchBranch,
            RepositoryActionKind.OpenChanges => FilesOrderKind.OpenChanges,
            RepositoryActionKind.OpenLog => FilesOrderKind.OpenLog,
            RepositoryActionKind.OpenTerminal => FilesOrderKind.Terminal,
            _ => null,
        };
        if (kind is { } order)
            Do(folder, new FilesOrder(order, request.RepositoryRoot, IsDirectory: true));
        else
            Reveal(folder, request.RepositoryRoot);
    }

    private void Do(string folder, FilesOrder order)
    {
        if (order.ShowsInRoom)
            CloseRequested?.Invoke();
        _rooms.Do(folder, order);
    }

    private async Task LoadFactsAsync(string folder)
    {
        if (await _rooms.FactsAsync(folder) is { } facts && _workspaces.TryGetValue(folder, out var workspace))
            workspace.Take(facts);
    }

    /// <summary>マウスの戻る／進むボタン。</summary>
    public static void NavigateHistory(FilesColumnViewModel column, bool back)
    {
        var command = back ? column.GoBackCommand : column.GoForwardCommand;
        if (command.CanExecute(null))
            command.Execute(null);
    }

    private static bool SameFolder(string? a, string? b)
        => a is not null && b is not null && string.Equals(WorkspacePaths.Normalize(a), WorkspacePaths.Normalize(b), StringComparison.OrdinalIgnoreCase);

    public void Dispose()
    {
        Close();
        foreach (var workspace in _workspaces.Values)
            workspace.Dispose();
        _workspaces.Clear();
        _services.History.Clear();   // 上書きの退避を片付ける
        _store.Dispose();
    }
}
