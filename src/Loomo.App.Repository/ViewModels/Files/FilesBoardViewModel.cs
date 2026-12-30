using CommunityToolkit.Mvvm.ComponentModel;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.Core.Files;

namespace sk0ya.Loomo.App.ViewModels;

/// <summary>開いているワークスペース 1 つ（箱のタブの左からの順で渡す）。</summary>
/// <param name="Folder">プライマリフォルダー。部屋を指す鍵でもある。</param>
/// <param name="IsActive">いま選んでいるタブか。</param>
public sealed record FilesTab(string Folder, string Label, IReadOnlyList<string> Folders, bool IsActive);

/// <summary>並んでいる 1 枚：どのワークスペースの、どの一覧か。</summary>
public sealed partial class FilesBoardColumn(FilesTab tab, FilesColumnViewModel content) : ObservableObject
{
    [ObservableProperty] private FilesTab _tab = tab;
    public FilesColumnViewModel Content { get; } = content;
}

/// <summary>
/// 箱のファイル一覧（§26.10）。1／2／4 枚のカラムが、開いているワークスペースを<b>タブの左から順に</b>受け持つ。
/// 1 枚のときだけは、いま選んでいるワークスペース。人が頭の名前から選び直した枚は、そのワークスペースに留まる。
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
    private readonly string?[] _chosen = new string?[MaxColumns];
    private IReadOnlyList<FilesTab> _tabs = [];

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
    }

    /// <summary>並んでいるカラム（左上から）。</summary>
    public IReadOnlyList<FilesBoardColumn> Columns { get; private set; } = [];

    /// <summary>並びが変わった（中身の入れ替わりも）。</summary>
    public event Action? Arranged;

    /// <summary>部屋で続きをする：一覧を閉じる。</summary>
    public event Action? CloseRequested;

    /// <summary>並べたい枚数（1・2・4）。開いているワークスペースのほうが少なければ、その数だけ並ぶ。</summary>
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
        Array.Clear(_chosen);
        _store.Update(s => s.ColumnCount = value);
        Arrange();
    }

    /// <summary>いま画面に出ているか。</summary>
    public bool IsShown { get; private set; }

    public void Open()
    {
        IsShown = true;
        Arrange();
        foreach (var column in Columns)
            column.Content.Resume();
        foreach (var folder in Columns.Select(c => c.Tab.Folder).Distinct(StringComparer.OrdinalIgnoreCase))
            _ = LoadFactsAsync(folder);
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
    }

    /// <summary>箱のタブが変わった（開いた・閉じた・並べ替えた・選んだ・フォルダーを足した）。</summary>
    public void SetTabs(IReadOnlyList<FilesTab> tabs)
    {
        // 1 枚のときは選んでいるタブに付いて行く。
        if (ColumnCount == 1 && !SameFolder(_tabs.FirstOrDefault(t => t.IsActive)?.Folder, tabs.FirstOrDefault(t => t.IsActive)?.Folder))
            _chosen[0] = null;
        _tabs = tabs;
        Arrange();
        foreach (var gone in _workspaces.Keys.Where(f => tabs.All(t => !SameFolder(t.Folder, f))).ToList())
        {
            _workspaces[gone].Dispose();
            _workspaces.Remove(gone);
        }
    }

    public IReadOnlyList<FilesTab> Tabs => _tabs;

    /// <summary>そのカラムを、別のワークスペースに替える。</summary>
    public void Choose(FilesBoardColumn column, FilesTab tab)
    {
        var index = Columns.ToList().IndexOf(column);
        if (index < 0)
            return;
        _chosen[index] = SameFolder(Default(index)?.Folder, tab.Folder) ? null : tab.Folder;
        Arrange();
        SetActive(Columns[index]);
        _ = LoadFactsAsync(tab.Folder);
    }

    /// <summary>そのワークスペースのカラムで、目的の場所を出す。並んでいなければ、操作しているカラムを替える。</summary>
    public void Reveal(string folder, string path)
    {
        if (_tabs.FirstOrDefault(t => SameFolder(t.Folder, folder)) is not { } tab || Columns.Count == 0)
            return;
        if (Columns.FirstOrDefault(c => SameFolder(c.Tab.Folder, folder)) is { } shown)
            SetActive(shown);
        else
            Choose(ActiveColumn ?? Columns[0], tab);
        ActiveColumn?.Content.Reveal(path);
    }

    private FilesTab? Default(int index)
        => ColumnCount == 1 ? _tabs.FirstOrDefault(t => t.IsActive) ?? _tabs.FirstOrDefault() : _tabs.ElementAtOrDefault(index);

    private void Arrange()
    {
        for (var i = 0; i < _chosen.Length; i++)
            if (_chosen[i] is { } folder && _tabs.All(t => !SameFolder(t.Folder, folder)))
                _chosen[i] = null;
        if (!IsShown)
            return;
        var next = new List<FilesBoardColumn>();
        for (var i = 0; i < Math.Min(ColumnCount, _tabs.Count); i++)
        {
            if ((_chosen[i] is { } chosen ? _tabs.FirstOrDefault(t => SameFolder(t.Folder, chosen)) : Default(i)) is not { } tab)
                continue;
            var content = WorkspaceOf(tab).Column(next.Count(c => SameFolder(c.Tab.Folder, tab.Folder)));
            if (Columns.FirstOrDefault(c => c.Content == content) is { } same)
            {
                same.Tab = tab;
                next.Add(same);
            }
            else
                next.Add(new FilesBoardColumn(tab, content));
        }
        if (next.SequenceEqual(Columns))
            return;
        var active = ActiveColumn;
        foreach (var hidden in Columns.Except(next))
        {
            if (_tabs.Any(t => SameFolder(t.Folder, hidden.Tab.Folder)))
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
        }
        workspace.SetFolders(tab.Folders);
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
