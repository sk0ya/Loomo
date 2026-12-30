using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using System.Windows.Data;
using CommunityToolkit.Mvvm.Input;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.Core.Abstractions;
using sk0ya.Loomo.Core.Files;
using sk0ya.Loomo.Services;

namespace sk0ya.Loomo.App.ViewModels;

/// <summary>ファイル一覧の<b>1カラム</b>＝1フォルダーぶんの一覧。箱のファイル一覧（<see cref="FilesBoardViewModel"/>）は
/// これを最大4つ並べて見せる。カラムは現在地・履歴・並べ替え・絞り込み・選択を
/// それぞれ独立に持つ——2つ並べて左から右へ移す、が2カラムの主目的なので、状態を共有させない。
///
/// <para>操作の実体（作成・名前変更・削除・貼り付け）はツリーと同じ <see cref="FolderTreeCommandHandler"/>
/// に委譲する。ただしこちらは<b>ワークスペース外でも操作できる版</b>（<c>Unconfined</c>）を使う——
/// ワークスペース配下への限定はエージェントの手綱（§10）であって、人間のファイラに被せるものではない。
/// AI のツールは従来どおり <see cref="IWorkspaceService.ResolvePath"/> を通る。</para></summary>
public sealed partial class FilesColumnViewModel : ObservableObject, IDisposable
{
    private readonly IWorkspaceService _workspace;
    private readonly FolderTreeCommandHandler _commands;
    private readonly IFolderPinStore _pins;
    private readonly IFilePlacesProvider _places;
    private readonly IFileThumbnailService? _thumbnails;
    private readonly DebouncedFolderWatcher _watcher;
    private CancellationTokenSource? _thumbnailCts;
    private int _thumbnailGeneration;
    private CancellationTokenSource? _gitStatusCts;
    private CancellationTokenSource? _entriesCts;

    // 「戻る／進む」の履歴（フルパス）。ブラウザと同じ規則で、新しい移動は進む側を捨てる。
    private readonly List<string> _back = new();
    private readonly List<string> _forward = new();

    // 表示中フォルダーの生の一覧（絞り込み前）。絞り込み・並べ替えの変更で読み直さないために持つ。
    private List<FileEntryViewModel> _all = new();
    // 訪れたフォルダーごとの列レイアウト。ワークスペースに保存されるので、
    // 「既定のままのフォルダーは覚えない」＋「古い順に上限で捨てる」で必ず頭打ちにする
    // （_folderLayoutOrder は古い順。末尾が直近）。
    private readonly Dictionary<string, FilesColumnLayoutSnapshot> _folderLayouts =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _folderLayoutOrder = new();
    private const int MaxFolderLayouts = 100;
    private List<FilesColumnSettingSnapshot> _legacyLayout = new();
    private bool _restoringLayout;
    /// <summary>「場所」パネルで畳んでいるグループの見出し名。</summary>
    private readonly HashSet<string> _collapsedPlaceGroups = new(StringComparer.Ordinal);
    private readonly FilesGroupDescription _groupDescription;

    public FilesColumnViewModel(
        IWorkspaceService workspace,
        FolderTreeCommandHandler commands,
        IFolderPinStore pins,
        IFilePlacesProvider places,
        IFileThumbnailService? thumbnails = null,
        RecentItemsViewModel? recent = null,
        GitWorkspaceStatus? gitStatus = null,
        GitRepositoryChips? repositoryChips = null,
        IShellFileOperations? shellOperations = null,
        IQuickAccessService? quickAccess = null)
    {
        _gitStatus = gitStatus;
        _repositoryChips = repositoryChips;
        if (gitStatus is not null && repositoryChips is not null)
        {
            RepositoryOverview = new RepositoryOverviewViewModel(gitStatus, repositoryChips, workspace);
            RepositoryOverview.OpenRequested += (_, root) =>
            {
                IsRepositoryOverviewOpen = false;
                _ = NavigateAsync(root);
            };
        }
        _workspace = workspace;
        _commands = commands;
        _pins = pins;
        _shellOperations = shellOperations;
        _quickAccess = quickAccess;
        _places = places;
        _thumbnails = thumbnails;
        Recent = recent;
        _watcher = new DebouncedFolderWatcher(Refresh);
        // Git の状態は全リポジトリの共有（§40.6）から受ける。
        if (_gitStatus is not null)
            _gitStatus.StatusLoaded += OnRepositoryStatusLoaded;
        EntriesView = CollectionViewSource.GetDefaultView(Entries);
        _groupDescription = new FilesGroupDescription(this);
        foreach (var setting in CreateColumnSettings())
        {
            setting.PropertyChanged += OnColumnSettingPropertyChanged;
            ColumnSettings.Add(setting);
        }
        _pins.PinsChanged += OnPinsChanged;
        if (Recent is not null)
            Recent.Changed += OnRecentChanged;
        FileIcons.PaletteChanged += OnPaletteChanged;
    }

    private void OnPaletteChanged(object? sender, EventArgs e)
    {
        foreach (var entry in Entries)
            entry.RefreshIcon();
    }

    public ObservableCollection<FileEntryViewModel> Entries { get; } = new();

    // 作られた UI スレッド。背景からの知らせはここへ渡す（UiDispatch.Post の owner）。
    private readonly System.Windows.Threading.Dispatcher? _owner = UiDispatch.CurrentOwner();

    private readonly GitWorkspaceStatus? _gitStatus;
    private readonly GitRepositoryChips? _repositoryChips;

    /// <summary>「リポジトリ一覧」（§40.8.2）。全リポジトリの共有が無い（テスト）ときは null。</summary>
    public RepositoryOverviewViewModel? RepositoryOverview { get; }

    /// <summary>一覧の代わりにリポジトリ一覧の表を出しているか。どこかへ移れば閉じる（履歴には積まない）。</summary>
    [ObservableProperty] private bool _isRepositoryOverviewOpen;

    /// <summary>リポジトリ一覧を開く（場所の「リポジトリ一覧」から）。</summary>
    public void OpenRepositoryOverview()
    {
        if (RepositoryOverview is null) return;
        IsRepositoryOverviewOpen = true;
        _ = RepositoryOverview.RefreshAsync();
    }

    /// <summary>リポジトリ一覧を閉じて一覧へ戻る。</summary>
    public void CloseRepositoryOverview() => IsRepositoryOverviewOpen = false;

    // 共有の状態がリポジトリを読み終えた：今見ている場所にかかるなら印を引き直す（UI へ回して、続けて来ても1回に）。
    private int _statusRefreshQueued;
    private void OnRepositoryStatusLoaded(object? sender, string repositoryRoot)
    {
        var folder = CurrentFolder;
        if (folder.Length == 0 || _suspended
            || !(sk0ya.Loomo.Core.Files.WorkspacePaths.IsWithin(repositoryRoot, folder)
                 || sk0ya.Loomo.Core.Files.WorkspacePaths.IsWithin(folder, repositoryRoot)))
            return;
        if (Interlocked.Exchange(ref _statusRefreshQueued, 1) == 1) return;
        UiDispatch.Post(_owner, () =>
        {
            Interlocked.Exchange(ref _statusRefreshQueued, 0);
            if (CurrentFolder.Length > 0)
                StartGitStatusLoad(_all, CurrentFolder);
        });
    }

    /// <summary>行は <see cref="Entries"/> のままにし、表示側だけをグループ化するビュー。
    /// ListBox の選択項目が常に <see cref="FileEntryViewModel"/> であることを保つ。</summary>
    public ICollectionView EntriesView { get; }

    /// <summary>現在地のパンくず（住所欄）。ワークスペースの内外を問わず、常にドライブから並べる。</summary>
    public ObservableCollection<FilesBreadcrumb> Breadcrumbs { get; } = new();

    /// <summary>「場所」パネルの中身（ワークスペース／ピン留め／クイックアクセス／PC）。
    /// 開いている間だけ <see cref="LoadPlaces"/> で作り直す——シェルを毎回叩かないため。</summary>
    public ObservableCollection<FilesPlaceGroup> Places { get; } = new();

    /// <summary>場所Expanderへ最近／頻繁項目を供給する共有状態。開いている間は変化を反映する。</summary>
    public RecentItemsViewModel? Recent { get; }

    /// <summary>場所パネルが開いているか。項目を開いても畳まない常設パネルなので、
    /// 開いている間にピン留めや最近使ったファイルが変わったら、その場で作り直す。</summary>
    public bool IsPlacesOpen { get; private set; }

    /// <summary>場所パネルの開閉をビューから伝える。開いた時点の一覧を読む。</summary>
    public void SetPlacesOpen(bool open)
    {
        IsPlacesOpen = open;
        if (open)
            LoadPlaces();
    }

    private void OnPinsChanged(object? sender, EventArgs e)
    {
        OnPropertyChanged(nameof(CanPinCurrentFolder));
        if (IsPlacesOpen)
            LoadPlaces();
    }

    private void OnRecentChanged(object? sender, EventArgs e)
    {
        if (IsPlacesOpen)
            LoadPlaces();
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanGoUp))]
    [NotifyPropertyChangedFor(nameof(CanPinCurrentFolder))]
    private string _currentFolder = "";

    [ObservableProperty] private FilesSortColumn _sortColumn = FilesSortColumn.Name;

    [ObservableProperty] private bool _sortDescending;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(GroupByLabel))]
    private FilesGroupBy _groupBy;

    public IReadOnlyList<FilesGroupByOption> GroupByOptions => FilesGrouping.Options;

    /// <summary>グループ化・表示形式は素の ComboBox ではなく、ツールバーのアイコン＋ポップアップで
    /// 選ぶ（OS 既定のコンボは配色も行間もこのペインの作法から外れる）。開閉状態はここが持つ。</summary>
    [ObservableProperty] private bool _isGroupMenuOpen;

    [ObservableProperty] private bool _isDisplayMenuOpen;

    /// <summary>ツールチップに出す、いま選んでいるグループ化の名前。</summary>
    public string GroupByLabel =>
        GroupByOptions.FirstOrDefault(option => option.Value == GroupBy)?.Label ?? "グループ化なし";

    /// <summary>ツールチップに出す、いま選んでいる表示形式の名前。</summary>
    public string DisplayModeLabel =>
        DisplayModeOptions.FirstOrDefault(option => option.Value == DisplayMode)?.Label ?? "詳細";

    [RelayCommand]
    private void SelectGroupBy(FilesGroupByOption? option)
    {
        if (option is null)
            return;
        GroupBy = option.Value;
        IsGroupMenuOpen = false;
    }

    [RelayCommand]
    private void SelectDisplayMode(FilesDisplayModeOption? option)
    {
        if (option is null)
            return;
        DisplayMode = option.Value;
        IsDisplayMenuOpen = false;
    }

    /// <summary>このカラムの一覧表示形式。現在地・並べ替えと同じくワークスペースごとに保存する。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DisplayModeLabel))]
    private FilesDisplayMode _displayMode = FilesDisplayMode.Details;

    public IReadOnlyList<FilesDisplayModeOption> DisplayModeOptions => FilesDisplayModes.Options;

    /// <summary>詳細表示の列。順序はこのコレクション、表示・幅は各項目が持つ。</summary>
    public ObservableCollection<FilesColumnSetting> ColumnSettings { get; } = new();

    [ObservableProperty] private bool _isColumnSettingsOpen;

    public IReadOnlyList<FilesColumnSetting> VisibleColumnSettings
        => ColumnSettings.Where(setting => setting.IsVisible).ToList();

    public int NameColumnIndex => VisibleColumnIndex(FilesColumnKey.Name);
    public int SizeColumnIndex => VisibleColumnIndex(FilesColumnKey.Size);
    public int ModifiedColumnIndex => VisibleColumnIndex(FilesColumnKey.Modified);
    public int TypeColumnIndex => VisibleColumnIndex(FilesColumnKey.Type);
    public bool IsNameColumnVisible => IsColumnVisible(FilesColumnKey.Name);
    public bool IsSizeColumnVisible => IsColumnVisible(FilesColumnKey.Size);
    public bool IsModifiedColumnVisible => IsColumnVisible(FilesColumnKey.Modified);
    public bool IsTypeColumnVisible => IsColumnVisible(FilesColumnKey.Type);

    public GridLength Slot0Width => SlotWidth(0);
    public GridLength Slot1Width => SlotWidth(1);
    public GridLength Slot2Width => SlotWidth(2);
    public GridLength Slot3Width => SlotWidth(3);

    /// <summary>名前での絞り込み（部分一致。<c>*.cs</c> のようにワイルドカードも書ける）。
    /// 入力欄はツールバーに常設せず、一覧で <c>/</c> を押したときだけ下端に出す。</summary>
    [ObservableProperty] private string _filter = "";

    /// <summary>絞り込みバーを出しているか。効いている間は開いたままにする（閉じると
    /// 虫食いの一覧を「ファイルが消えた」と読み違える）。</summary>
    [ObservableProperty] private bool _isFilterBarOpen;

    /// <summary>絞り込みを解除してバーを畳む（Esc）。</summary>
    public void CloseFilter()
    {
        Filter = "";
        IsFilterBarOpen = false;
    }

    [ObservableProperty] private bool _showHiddenFiles;

    [ObservableProperty] private string _statusText = "";

    [ObservableProperty] private bool _isEmpty = true;

    [ObservableProperty] private string _emptyMessage = "フォルダーが開かれていません。";

    /// <summary>見ていたフォルダーが無くなった。理由と、ワークスペースへ戻るボタンを出す。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanReturnToWorkspace))]
    private bool _isFolderMissing;

    public bool CanReturnToWorkspace => IsFolderMissing && _workspace.Folders.Any(Directory.Exists);

    [RelayCommand]
    private void ReturnToWorkspace() => _ = NavigateAsync(_workspace.Folders.FirstOrDefault(Directory.Exists));

    /// <summary>このカラムが操作対象（キーボードの行き先・ペインの現在地）か。</summary>
    [ObservableProperty] private bool _isActive;

    public bool CanGoBack => _back.Count > 0;
    public bool CanGoForward => _forward.Count > 0;

    /// <summary>「上へ」が効くか。ワークスペース外も見られるので、親フォルダーがある限り上がれる。</summary>
    public bool CanGoUp => ParentOf(CurrentFolder) is not null;

    /// <summary>現在地をピン留めできるか（ツリーと共有・ワークスペース配下のみ）。</summary>
    public bool CanPinCurrentFolder => CurrentFolder.Length > 0 && _pins.CanPin(CurrentFolder);

    /// <summary>列見出しに出す並べ替えの向き（現在の列だけ ▲▼ が付く）。</summary>
    public string NameSortMark => MarkFor(FilesSortColumn.Name);
    public string SizeSortMark => MarkFor(FilesSortColumn.Size);
    public string ModifiedSortMark => MarkFor(FilesSortColumn.Modified);
    public string TypeSortMark => MarkFor(FilesSortColumn.Type);

    private string MarkFor(FilesSortColumn column)
        => SortColumn != column ? "" : SortDescending ? " ▼" : " ▲";

    // ファイルを開く要求（ダブルクリック／Enter）。そのワークスペースの部屋がエディタで開く。
    public event EventHandler<string>? FileActivated;
    public event EventHandler<EntryRenamedEventArgs>? EntryRenamed;
    public event EventHandler<string>? EntryDeleted;
    public event EventHandler<TerminalSetRequest>? SetInTerminalRequested;

    /// <summary>「ペインへ送る ▸ Viewer」（§44.2）。</summary>
    public event EventHandler<string>? OpenInViewerRequested;
    public event EventHandler<FileCompareRequest>? CompareRequested;
    public event EventHandler<string>? SearchInFolderRequested;
    public event EventHandler<string>? OpenInBrowserRequested;
    public event EventHandler<string>? FolderNavigated;

    /// <summary>現在地・並べ替え・絞り込みが変わったので保存してほしい。</summary>
    public event EventHandler? StateChanged;

    /// <summary>このカラムが操作された（ペインが現在のカラムを切り替えるため）。</summary>
    public event EventHandler? Activated;

    public void NotifyActivated() => Activated?.Invoke(this, EventArgs.Empty);

    // ===== 現在地とナビゲーション =====

    /// <summary>フォルダーを開く（履歴に積む）。ワークスペースの内外を問わず、実在すれば開ける。</summary>
    public void Navigate(string? path)
    {
        if (!TryNormalizeFolder(path, out var target) || PathsEqual(target, CurrentFolder))
            return;
        if (CurrentFolder.Length > 0)
            _back.Add(CurrentFolder);
        _forward.Clear();
        SetFolder(target);
    }

    /// <summary>フォルダーを切り替え、一覧の列挙はバックグラウンドで行う。
    /// 現在地・パンくず・履歴は先に切り替え、一覧ができた時点で同じフォルダーを表示中なら反映する。
    /// </summary>
    public Task NavigateAsync(string? path)
    {
        if (!TryNormalizeFolder(path, out var target) || PathsEqual(target, CurrentFolder))
            return Task.CompletedTask;
        if (CurrentFolder.Length > 0)
            _back.Add(CurrentFolder);
        _forward.Clear();
        return SetFolderAsync(target);
    }

    [RelayCommand]
    private void OpenFolder(string? path) => _ = NavigateAsync(path);

    // ===== 編集可能なアドレス欄（Ctrl+L） =====
    // エクスプローラーと同じく、ふだんはパンくずで、必要なときだけ同じ場所が入力欄になる。
    // 住所を「読む」のと「打ち込む」のは同じ一行の別の顔なので、行を2つに増やさない。

    private readonly FolderTreeAddressHistory _addressHistory = new();

    /// <summary>パンくずの代わりに入力欄を出しているか。</summary>
    [ObservableProperty] private bool _isAddressEditing;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAddressError))]
    private string _addressError = "";

    [ObservableProperty] private string _addressText = "";

    public bool HasAddressError => AddressError.Length > 0;

    /// <summary>入力履歴と、区切り文字まで打ったときの直下フォルダー。</summary>
    public ObservableCollection<string> AddressSuggestions { get; } = new();

    partial void OnAddressTextChanged(string value)
    {
        AddressError = "";
        RefreshAddressSuggestions(value);
    }

    /// <summary>入力欄を開き、現在地を初期値にする（Ctrl+L・パンくずの余白クリック）。</summary>
    public void BeginAddressEdit()
    {
        AddressText = CurrentFolder;
        AddressError = "";
        RefreshAddressSuggestions(AddressText);
        IsAddressEditing = true;
    }

    /// <summary>入力欄を畳んでパンくずへ戻す（Esc・フォーカスが外れたとき）。</summary>
    public void CancelAddressEdit()
    {
        IsAddressEditing = false;
        AddressError = "";
        AddressSuggestions.Clear();
    }

    /// <summary>入力されたパスへ移動する。相対パス・UNC パス・シェル名前空間も受ける。
    /// ワークスペースの内外は問わない——ファイル一覧はもともとワークスペース外も歩ける
    /// （§26）ので、ここでワークスペースを切り替えたり作ったりはしない。</summary>
    public bool NavigateAddress(string? input)
    {
        var basePath = CurrentFolder.Length > 0 ? CurrentFolder : null;
        if (!FolderTreeAddressHistory.TryNormalizePath(input, basePath, out var fullPath))
        {
            AddressError = "パスを解釈できません";
            return false;
        }

        // ファイルを指されたら、その親を開いてファイルを選ぶ（打ち間違いではなく近道なので）。
        if (File.Exists(fullPath))
        {
            var parent = Path.GetDirectoryName(fullPath);
            if (parent is { Length: > 0 })
            {
                _addressHistory.Add(parent);
                _ = NavigateAsync(parent);
                PendingSelection = fullPath;
                CancelAddressEdit();
                return true;
            }
        }

        if (!Directory.Exists(fullPath))
        {
            AddressError = $"フォルダーが存在しません: {fullPath}";
            return false;
        }

        _addressHistory.Add(fullPath);
        _ = NavigateAsync(fullPath);
        CancelAddressEdit();
        return true;
    }

    private void RefreshAddressSuggestions(string? input)
    {
        var basePath = CurrentFolder.Length > 0 ? CurrentFolder : null;
        var suggestions = _addressHistory.Suggest(input, basePath);
        AddressSuggestions.Clear();
        foreach (var suggestion in suggestions)
            AddressSuggestions.Add(suggestion);
    }

    [RelayCommand(CanExecute = nameof(CanGoBack))]
    private void GoBack()
    {
        if (_back.Count == 0)
            return;
        var target = _back[^1];
        _back.RemoveAt(_back.Count - 1);
        _forward.Add(CurrentFolder);
        _ = SetFolderAsync(target);
    }

    [RelayCommand(CanExecute = nameof(CanGoForward))]
    private void GoForward()
    {
        if (_forward.Count == 0)
            return;
        var target = _forward[^1];
        _forward.RemoveAt(_forward.Count - 1);
        _back.Add(CurrentFolder);
        _ = SetFolderAsync(target);
    }

    [RelayCommand(CanExecute = nameof(CanGoUp))]
    private void GoUp() => _ = NavigateAsync(ParentOf(CurrentFolder));

    /// <summary>一覧の外のファイル（自分のテンプレートなど）をエディタへ。</summary>
    public void OpenFile(string fullPath) => FileActivated?.Invoke(this, fullPath);

    /// <summary>項目を開く。フォルダーなら移動、ファイルならエディタへ。</summary>
    public void OpenEntry(FileEntryViewModel? entry)
    {
        if (entry is null)
            return;
        if (entry.IsDirectory)
            _ = NavigateAsync(entry.FullPath);
        else if (File.Exists(entry.FullPath))
            FileActivated?.Invoke(this, entry.FullPath);
    }

    /// <summary>そのパスの場所を開く（ファイルなら親フォルダー＋その行を選ぶ）。</summary>
    public void Reveal(string fullPath)
    {
        if (string.IsNullOrWhiteSpace(fullPath))
            return;
        var full = Path.GetFullPath(fullPath);
        var folder = Directory.Exists(full) ? full : Path.GetDirectoryName(full);
        if (folder is null)
            return;
        _ = NavigateAsync(folder);
        PendingSelection = full;
    }

    /// <summary>View に選ばせたい行（<see cref="Reveal"/> や作成・貼り付けの直後に一度だけ使われる）。</summary>
    [ObservableProperty] private string? _pendingSelection;

    [RelayCommand]
    private void Refresh() => LoadEntries(preserveSelection: true);

    private bool _suspended;

    /// <summary>画面に出ていない間は、フォルダーも git も見張らない。</summary>
    public void Suspend()
    {
        if (_suspended)
            return;
        _suspended = true;
        _watcher.Watch("");
        CancelThumbnailLoads();
        CancelGitStatusLoad();
    }

    /// <summary>また出す。閉じている間の変化を取り込む（選択と並びは保つ）。</summary>
    public void Resume()
    {
        if (!_suspended)
            return;
        _suspended = false;
        if (CurrentFolder.Length == 0)
            return;
        _watcher.Watch(CurrentFolder, includeSubdirectories: false);
        Refresh();
    }

    // ===== ピン留め（ツリーと共有・IFolderPinStore） =====
    // 対象は「選んでいるフォルダー行」または現在地。ワークスペース配下だけが対象で、
    // 外の場所は Windows のクイックアクセス側で辿る（ピンはワークスペースの持ち物なので）。

    public bool CanPin(string? path) => path is { Length: > 0 } && _pins.CanPin(path);

    public bool IsPinned(string? path) => path is { Length: > 0 } && _pins.IsPinned(path);

    /// <summary>ピン留め／解除。留まっていれば外し、留められるなら留める。</summary>
    public void TogglePin(string? path)
    {
        if (path is not { Length: > 0 })
            return;
        if (_pins.IsPinned(path))
            _pins.Unpin(path);
        else if (_pins.CanPin(path))
            _pins.Pin(path);
        OnPropertyChanged(nameof(CanPinCurrentFolder));
    }

    /// <summary>「場所」パネルの一覧を作り直す。ワークスペースフォルダー・ピン留め
    /// （ツリーと共有）・Windows のクイックアクセス・ドライブを、近いものから順に並べる。
    /// 中身が同じなら差し替えない——開いたまま作り直すので、スクロール位置を壊さない。</summary>
    public void LoadPlaces()
    {
        var groups = new List<FilesPlaceGroup>();

        // ワークスペース：フォルダーと、その下で見つけた入れ子のリポジトリ（字下げ）。末尾に「リポジトリ一覧」（§40.8.2）。
        // 一覧は作り済みのものだけを見る（場所パネルは UI スレッドで組む）。
        var known = _gitStatus?.Catalog.KnownRepositories ?? Array.Empty<GitRepositoryInfo>();
        var workspaceFolders = new List<FilesPlace>();
        foreach (var folder in _workspace.Folders.Where(Directory.Exists))
        {
            var enclosing = known
                .Where(r => sk0ya.Loomo.Core.Files.WorkspacePaths.IsWithin(r.Root, folder))
                .OrderByDescending(r => r.Root.Length)
                .FirstOrDefault();
            workspaceFolders.Add(new FilesPlace(NameOf(folder), folder, FilesPlaceKind.WorkspaceFolder)
            {
                Repository = enclosing is null ? null : _repositoryChips?.For(enclosing.Root),
            });
            foreach (var nested in known.Where(r => !PathsEqual(r.Root, folder)
                         && sk0ya.Loomo.Core.Files.WorkspacePaths.IsWithin(folder, r.Root)))
            {
                workspaceFolders.Add(new FilesPlace(
                    Path.GetRelativePath(folder, nested.Root).Replace(Path.DirectorySeparatorChar, '/'),
                    nested.Root, FilesPlaceKind.Repository)
                {
                    Repository = _repositoryChips?.For(nested.Root),
                    Indent = 1,
                });
            }
        }
        if (RepositoryOverview is not null && known.Count > 0)
            workspaceFolders.Add(new FilesPlace("リポジトリ一覧", "", FilesPlaceKind.RepositoryOverview));
        if (workspaceFolders.Count > 0)
            groups.Add(new FilesPlaceGroup("ワークスペース", workspaceFolders));

        var pinned = _pins.AllPins
            .Where(Directory.Exists)
            .Select(path => new FilesPlace(LabelForPin(path), path, FilesPlaceKind.Pinned))
            .ToList();
        if (pinned.Count > 0)
            groups.Add(new FilesPlaceGroup("ピン留め", pinned));

        var recentFiles = Recent?.RecentFiles
            .Where(item => File.Exists(item.FullPath))
            .Select(item => new FilesPlace(item.Name, item.FullPath, FilesPlaceKind.RecentFile))
            .ToList() ?? [];
        if (recentFiles.Count > 0)
            groups.Add(new FilesPlaceGroup("最近使ったファイル", recentFiles));

        var frequentFolders = Recent?.FrequentFolders
            .Where(item => Directory.Exists(item.FullPath))
            .Select(item => new FilesPlace(item.Name, item.FullPath, FilesPlaceKind.FrequentFolder))
            .ToList() ?? [];
        if (frequentFolders.Count > 0)
            groups.Add(new FilesPlaceGroup("よく使うフォルダー", frequentFolders));

        var quickAccess = _places.QuickAccess();
        if (quickAccess.Count > 0)
            groups.Add(new FilesPlaceGroup("クイックアクセス", quickAccess));

        var drives = _places.Drives();
        if (drives.Count > 0)
            groups.Add(new FilesPlaceGroup("PC", drives));

        ApplyPlaces(groups);
    }

    /// <summary>同じ中身なら <see cref="Places"/> をそのままにする。ItemsControl を丸ごと
    /// 作り直すと、開きっぱなしのパネルではスクロール位置とホバーが毎回飛ぶ。</summary>
    private void ApplyPlaces(List<FilesPlaceGroup> groups)
    {
        if (groups.Count == Places.Count
            && groups.Zip(Places, (next, current) => next.Name == current.Name
                && next.Items.SequenceEqual(current.Items)).All(same => same))
            return;
        foreach (var group in Places)
            group.PropertyChanged -= OnPlaceGroupPropertyChanged;
        Places.Clear();
        foreach (var group in groups)
        {
            // 畳んだかどうかは見出しの名前で覚える。作り直しても畳んだグループは畳んだまま。
            group.IsExpanded = !_collapsedPlaceGroups.Contains(group.Name);
            group.PropertyChanged += OnPlaceGroupPropertyChanged;
            Places.Add(group);
        }
    }

    private void OnPlaceGroupPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (sender is not FilesPlaceGroup group || e.PropertyName != nameof(FilesPlaceGroup.IsExpanded))
            return;
        var changed = group.IsExpanded
            ? _collapsedPlaceGroups.Remove(group.Name)
            : _collapsedPlaceGroups.Add(group.Name);
        if (changed && !_restoringLayout)
            StateChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>場所Expanderの項目を開く。最近使ったファイルだけは直接エディタへ渡す。</summary>
    public void OpenPlace(FilesPlace? place)
    {
        if (place is null)
            return;
        if (place.Kind == FilesPlaceKind.RepositoryOverview)
        {
            OpenRepositoryOverview();
            return;
        }
        if (place.Kind == FilesPlaceKind.RecentFile)
        {
            if (File.Exists(place.FullPath))
                FileActivated?.Invoke(this, place.FullPath);
            return;
        }
        _ = NavigateAsync(place.FullPath);
    }

    /// <summary>ピンの表示名。所属ワークスペースフォルダーからの相対パスで、同名フォルダーを区別する。</summary>
    private string LabelForPin(string path)
    {
        var owner = _workspace.FolderFor(path);
        if (owner is null)
            return path;
        var relative = Path.GetRelativePath(owner, path);
        return _workspace.Folders.Count > 1 ? $"{NameOf(owner)}/{relative.Replace('\\', '/')}" : relative.Replace('\\', '/');
    }

    /// <summary>ワークスペース切替・復元時の入り口。保存してあった現在地へ戻し、無ければ
    /// フォールバック（プライマリフォルダー）を開く。</summary>
    public void Restore(FilesColumnSnapshot? snapshot, string? fallbackFolder)
    {
        _restoringLayout = true;
        _folderLayouts.Clear();
        _folderLayoutOrder.Clear();
        if (snapshot?.FolderColumnSettings is not null)
            foreach (var pair in snapshot.FolderColumnSettings)
            {
                // 既定と同じぶんはここで落とす（上限が入る前に保存された太った状態も、開いた時点で痩せる）。
                if (string.IsNullOrWhiteSpace(pair.Key) || pair.Value is null || IsDefaultLayout(pair.Value))
                    continue;
                _folderLayouts[pair.Key] = pair.Value;
                TouchFolderLayout(pair.Key);
            }
        _legacyLayout = snapshot?.ColumnSettings?.ToList() ?? new();

        _collapsedPlaceGroups.Clear();
        foreach (var name in snapshot?.CollapsedPlaceGroups ?? [])
            if (!string.IsNullOrEmpty(name))
                _collapsedPlaceGroups.Add(name);
        foreach (var group in Places)
            group.IsExpanded = !_collapsedPlaceGroups.Contains(group.Name);

        _back.Clear();
        _forward.Clear();
        NotifyHistoryChanged();

        if (snapshot is not null)
        {
            SortColumn = snapshot.SortColumn;
            SortDescending = snapshot.SortDescending;
            GroupBy = FilesGrouping.Normalize(snapshot.GroupBy);
            ShowHiddenFiles = snapshot.ShowHidden;
            DisplayMode = FilesDisplayModes.Normalize(snapshot.DisplayMode);
        }
        else
        {
            DisplayMode = FilesDisplayMode.Details;
            GroupBy = FilesGroupBy.None;
        }
        Filter = "";   // 絞り込みは「今この瞬間の道具」なので持ち越さない
        IsFilterBarOpen = false;

        // 前回のフォルダーが無くなっていても黙って別の場所を出さず、そこにいたまま知らせる（IsFolderMissing）。
        var target = snapshot?.CurrentFolder;
        if (!TryNormalizeFolder(target, out var folder) && target is not null && Path.IsPathFullyQualified(target))
            folder = target;
        if (folder.Length == 0 && !TryNormalizeFolder(fallbackFolder, out folder))
        {
            IsFolderMissing = false;
            CurrentFolder = "";
            _all = new List<FileEntryViewModel>();
            Entries.Clear();
            _watcher.Watch("");
            UpdateBreadcrumbs();
            IsEmpty = true;
            EmptyMessage = "フォルダーが開かれていません。";
            StatusText = "";
            _restoringLayout = false;
            return;
        }
        SetFolder(folder, raiseStateChanged: false);
        if (_folderLayouts.ContainsKey(folder))
            ApplyFolderLayout(folder);
        else if (_legacyLayout.Count > 0)
            ApplyLayout(_legacyLayout);
        else
            ResetLayout();
        _restoringLayout = false;
        RequestAutoColumnWidths();
    }

    public FilesColumnSnapshot Capture()
    {
        SaveFolderLayout(CurrentFolder);
        return new FilesColumnSnapshot
        {
            CurrentFolder = CurrentFolder.Length > 0 ? CurrentFolder : null,
            SortColumn = SortColumn,
            SortDescending = SortDescending,
            GroupBy = GroupBy,
            ShowHidden = ShowHiddenFiles,
            DisplayMode = DisplayMode,
            // 中身に合わせただけの幅は書かない：書くと、次は人が決めた幅として戻り、大きさを変えても付いてこない。
            ColumnSettings = ColumnWidthsAreAuto && IsDefaultOrderAndVisibility(CaptureLayout()) ? [] : CaptureLayout().Columns,
            FolderColumnSettings = _folderLayouts.ToDictionary(
                pair => pair.Key,
                pair => new FilesColumnLayoutSnapshot
                {
                    Columns = pair.Value.Columns.Select(CloneSetting).ToList(),
                }, StringComparer.OrdinalIgnoreCase),
            CollapsedPlaceGroups = _collapsedPlaceGroups.Order(StringComparer.Ordinal).ToList(),
        };
    }

    private void PrepareFolder(string folder, bool preserveWidthsDuringLoad = false, bool clearEntries = false)
    {
        CancelThumbnailLoads();
        CancelGitStatusLoad();
        CancelEntriesLoad();
        if (!_restoringLayout)
            SaveFolderLayout(CurrentFolder);
        if (!PathsEqual(folder, CurrentFolder))
            IsRepositoryOverviewOpen = false; // どこかへ移ったらリポジトリ一覧は閉じる（§40.8.2）
        CurrentFolder = folder;
        if (!_restoringLayout)
            ApplyFolderLayout(folder, resetIfMissing: !preserveWidthsDuringLoad);
        // 表示するのは直下だけなので再帰監視はしない（リポジトリ全体を見張る必要はない）。
        _watcher.Watch(folder, includeSubdirectories: false);
        UpdateBreadcrumbs();
        if (clearEntries)
        {
            _all = new List<FileEntryViewModel>();
            Entries.Clear();
            EntriesView.Refresh();
            StatusText = "読み込み中…";
            IsEmpty = false;
        }
    }

    private void SetFolder(string folder, bool raiseStateChanged = true)
    {
        PrepareFolder(folder);
        LoadEntries(preserveSelection: false);
        NotifyHistoryChanged();
        // 幅を測れるのは中身が入ってから（レイアウトの適用は LoadEntries より前に走る）。
        RequestAutoColumnWidths();
        if (raiseStateChanged)
        {
            FolderNavigated?.Invoke(this, folder);
            StateChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private async Task SetFolderAsync(string folder, bool raiseStateChanged = true)
    {
        // 新しい内容が届くまで、既定幅へ戻さず現在の幅を保持する。
        PrepareFolder(folder, preserveWidthsDuringLoad: true, clearEntries: true);
        NotifyHistoryChanged();
        // 現在地と履歴は先に反映する。ファイル列挙の完了を待たずにパンくずを更新できる。
        if (raiseStateChanged)
        {
            FolderNavigated?.Invoke(this, folder);
            StateChanged?.Invoke(this, EventArgs.Empty);
        }

        if (await LoadEntriesAsync(folder).ConfigureAwait(true))
            RequestAutoColumnWidths();
    }

    /// <summary>「種類」列が拡張子（<c>MD</c>）を出していた頃の既定幅。保存済みレイアウトの
    /// 引き上げ判定にだけ使う（<see cref="ApplyLayout"/>）。</summary>
    private const double LegacyTypeColumnWidth = 72;

    private static IEnumerable<FilesColumnSetting> CreateColumnSettings()
    {
        yield return new FilesColumnSetting(FilesColumnKey.Name, "名前", 240, canHide: false);
        yield return new FilesColumnSetting(FilesColumnKey.Size, "サイズ", 86, canHide: true);
        yield return new FilesColumnSetting(FilesColumnKey.Modified, "更新日時", 124, canHide: true);
        yield return new FilesColumnSetting(FilesColumnKey.Type, "種類", 150, canHide: true);
    }

    private void OnColumnSettingPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is FilesColumnSetting setting && e.PropertyName == nameof(FilesColumnSetting.IsVisible)
            && !setting.CanHide && !setting.IsVisible)
            setting.IsVisible = true;

        NotifyColumnLayoutChanged();
        if (!_restoringLayout && !_draggingColumnWidth)
        {
            SaveFolderLayout(CurrentFolder);
            StateChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>いまの列幅は「中身に合わせた自動値」か。ユーザーが決めた幅ではないので、
    /// フォルダーには覚えず（＝訪れたぶんだけ workspaces.json を太らせない）、ペインの幅が
    /// 変わったら配り直してよい。掴んで動かした時点で false になり、そこからは指定として扱う。</summary>
    public bool ColumnWidthsAreAuto { get; private set; } = true;

    /// <summary>既定の列で開いたので、中身に合わせて幅を決めてほしいという合図。
    /// 文字の幅を測れるのは描く側だけなので、決めるのは View（<c>FilesColumnView</c>）。</summary>
    public event EventHandler? AutoColumnWidthsRequested;

    /// <summary>View が実測した幅を、ユーザーの指定として覚えずに当てる。</summary>
    public void ApplyAutoColumnWidths(IReadOnlyDictionary<FilesColumnKey, double> widths)
    {
        _restoringLayout = true;
        try
        {
            foreach (var setting in ColumnSettings)
                if (widths.TryGetValue(setting.Key, out var width))
                    setting.Width = ClampWidth(setting, width);
        }
        finally
        {
            _restoringLayout = false;
        }
        ColumnWidthsAreAuto = true;
        NotifyColumnLayoutChanged();
    }

    private void RequestAutoColumnWidths()
    {
        if (ColumnWidthsAreAuto)
            AutoColumnWidthsRequested?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>幅のドラッグ中。列は 1px 動くたびに変わるので、その間は保存とワークスペースへの
    /// 通知を止め、離した時に 1 回だけ書く（掴んだまま動かしている間じゅう
    /// workspaces.json を書き直させない）。</summary>
    private bool _draggingColumnWidth;

    public void BeginColumnWidthDrag() => _draggingColumnWidth = true;

    public void EndColumnWidthDrag()
    {
        _draggingColumnWidth = false;
        SaveFolderLayout(CurrentFolder);
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    private void NotifyColumnLayoutChanged()
    {
        OnPropertyChanged(nameof(VisibleColumnSettings));
        OnPropertyChanged(nameof(NameColumnIndex));
        OnPropertyChanged(nameof(SizeColumnIndex));
        OnPropertyChanged(nameof(ModifiedColumnIndex));
        OnPropertyChanged(nameof(TypeColumnIndex));
        OnPropertyChanged(nameof(IsNameColumnVisible));
        OnPropertyChanged(nameof(IsSizeColumnVisible));
        OnPropertyChanged(nameof(IsModifiedColumnVisible));
        OnPropertyChanged(nameof(IsTypeColumnVisible));
        OnPropertyChanged(nameof(Slot0Width));
        OnPropertyChanged(nameof(Slot1Width));
        OnPropertyChanged(nameof(Slot2Width));
        OnPropertyChanged(nameof(Slot3Width));
    }

    private int VisibleColumnIndex(FilesColumnKey key)
        => Math.Max(0, VisibleColumnSettings.ToList().FindIndex(setting => setting.Key == key));

    private bool IsColumnVisible(FilesColumnKey key)
        => ColumnSettings.Any(setting => setting.Key == key && setting.IsVisible);

    private GridLength SlotWidth(int index)
    {
        var visible = VisibleColumnSettings;
        return new GridLength(index < visible.Count ? visible[index].Width : 0);
    }

    public void SetColumnWidth(FilesColumnKey key, double width)
    {
        var setting = ColumnSettings.FirstOrDefault(candidate => candidate.Key == key);
        if (setting is null)
            return;
        ColumnWidthsAreAuto = false;   // ここから先はユーザーの指定
        setting.Width = ClampWidth(setting, width);
    }

    public double ColumnWidth(FilesColumnKey key)
        => ColumnSettings.FirstOrDefault(candidate => candidate.Key == key)?.Width ?? 0;

    [RelayCommand]
    private void MoveColumnUp(FilesColumnSetting? setting)
    {
        if (setting is null)
            return;
        var index = ColumnSettings.IndexOf(setting);
        if (index <= 0)
            return;
        ColumnSettings.Move(index, index - 1);
        NotifyColumnLayoutChanged();
        SaveFolderLayout(CurrentFolder);
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private void MoveColumnDown(FilesColumnSetting? setting)
    {
        if (setting is null)
            return;
        var index = ColumnSettings.IndexOf(setting);
        if (index < 0 || index >= ColumnSettings.Count - 1)
            return;
        ColumnSettings.Move(index, index + 1);
        NotifyColumnLayoutChanged();
        SaveFolderLayout(CurrentFolder);
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>いまのフォルダーの列（幅・並び・表示）を作りたてに戻す。</summary>
    [RelayCommand]
    private void ResetColumnLayout()
    {
        ResetLayout();
        RequestAutoColumnWidths();
        SaveFolderLayout(CurrentFolder);
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    private void SaveFolderLayout(string folder)
    {
        if (string.IsNullOrWhiteSpace(folder))
            return;

        var layout = CaptureLayout();
        // 既定のままのフォルダーは覚えない——復元しても ResetLayout と同じ結果なのに、
        // 訪れたフォルダーの数だけ workspaces.json が太り続ける。自動で合わせただけの幅も
        // 「既定のまま」に数える（開き直せば同じ幅が出る＝覚える意味がない）。
        if (IsDefaultLayout(layout) || (ColumnWidthsAreAuto && IsDefaultOrderAndVisibility(layout)))
        {
            ForgetFolderLayout(folder);
            return;
        }

        _folderLayouts[folder] = layout;
        TouchFolderLayout(folder);
    }

    private void ApplyFolderLayout(string folder, bool resetIfMissing = true)
    {
        if (_folderLayouts.TryGetValue(folder, out var saved))
        {
            TouchFolderLayout(folder);
            ApplyLayout(saved.Columns);
        }
        else if (resetIfMissing)
            ResetLayout();
        else
            // 保存のないフォルダーへ移動するときは、既定レイアウトを一度書き込まない。
            // 一覧の到着後に自動幅だけを更新し、移動中も現在の列構成を保つ。
            ColumnWidthsAreAuto = true;
    }

    /// <summary>直近に使ったフォルダーとして並べ直し、上限を超えたぶんを古い順に捨てる。</summary>
    private void TouchFolderLayout(string folder)
    {
        _folderLayoutOrder.RemoveAll(f => string.Equals(f, folder, StringComparison.OrdinalIgnoreCase));
        _folderLayoutOrder.Add(folder);
        while (_folderLayoutOrder.Count > MaxFolderLayouts)
        {
            _folderLayouts.Remove(_folderLayoutOrder[0]);
            _folderLayoutOrder.RemoveAt(0);
        }
    }

    private void ForgetFolderLayout(string folder)
    {
        _folderLayouts.Remove(folder);
        _folderLayoutOrder.RemoveAll(f => string.Equals(f, folder, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>列の並び・表示・幅がすべて既定どおりか。</summary>
    private static bool IsDefaultLayout(FilesColumnLayoutSnapshot layout)
    {
        var defaults = DefaultLayout;
        if (layout.Columns.Count != defaults.Count)
            return false;
        for (var i = 0; i < defaults.Count; i++)
        {
            var column = layout.Columns[i];
            if (column.Key != defaults[i].Key
                || !column.IsVisible
                || Math.Abs(column.Width - defaults[i].Width) > 0.5)
                return false;
        }
        return true;
    }

    /// <summary>並びと表示・非表示だけが既定どおりか（幅は見ない）。</summary>
    private static bool IsDefaultOrderAndVisibility(FilesColumnLayoutSnapshot layout)
    {
        var defaults = DefaultLayout;
        if (layout.Columns.Count != defaults.Count)
            return false;
        for (var i = 0; i < defaults.Count; i++)
            if (layout.Columns[i].Key != defaults[i].Key || !layout.Columns[i].IsVisible)
                return false;
        return true;
    }

    private static readonly IReadOnlyList<FilesColumnSettingSnapshot> DefaultLayout =
        CreateColumnSettings()
            .Select(setting => new FilesColumnSettingSnapshot
            {
                Key = setting.Key,
                IsVisible = true,
                Width = setting.DefaultWidth,
            })
            .ToList();

    private FilesColumnLayoutSnapshot CaptureLayout() => new()
    {
        Columns = ColumnSettings.Select(setting => new FilesColumnSettingSnapshot
        {
            Key = setting.Key,
            IsVisible = setting.IsVisible,
            Width = setting.Width,
        }).ToList(),
    };

    private static FilesColumnSettingSnapshot CloneSetting(FilesColumnSettingSnapshot setting)
        => new() { Key = setting.Key, IsVisible = setting.IsVisible, Width = setting.Width };

    private void ApplyLayout(IEnumerable<FilesColumnSettingSnapshot> saved)
    {
        var savedList = saved.ToList();
        var byKey = savedList
            .GroupBy(item => item.Key)
            .ToDictionary(group => group.Key, group => group.First());
        var orderedKeys = savedList
            .Select(item => item.Key)
            .Where(key => ColumnSettings.Any(setting => setting.Key == key))
            .Distinct()
            .ToList();
        orderedKeys.AddRange(ColumnSettings.Select(setting => setting.Key)
            .Where(key => !orderedKeys.Contains(key)));
        var ordered = orderedKeys
            .Select(key => ColumnSettings.Single(setting => setting.Key == key))
            .ToList();

        _restoringLayout = true;
        try
        {
            for (var i = 0; i < ordered.Count; i++)
                ColumnSettings.Move(ColumnSettings.IndexOf(ordered[i]), i);
            foreach (var setting in ColumnSettings)
            {
                if (!byKey.TryGetValue(setting.Key, out var item))
                {
                    setting.IsVisible = true;
                    setting.Width = setting.DefaultWidth;
                    continue;
                }
                setting.IsVisible = setting.Key == FilesColumnKey.Name || item.IsVisible;
                var width = item.Width;
                // 「種類」列の中身は拡張子（MD）から、エクスプローラーと同じ種類名
                // （Markdown ソース ファイル）へ変わった。旧既定幅のまま保存されている
                // レイアウトは、変更前の中身に合わせた幅なので新しい既定幅へ引き上げる
                // ——そのままだと保存済みのフォルダーだけ種類が読めないまま残る。
                // 自分で幅を変えた列（旧既定幅と違う値）はユーザーの指定なので触らない。
                if (setting.Key == FilesColumnKey.Type && Math.Abs(width - LegacyTypeColumnWidth) < 0.5)
                    width = setting.DefaultWidth;
                setting.Width = ClampWidth(setting, width > 0 ? width : setting.DefaultWidth);
            }
        }
        finally
        {
            _restoringLayout = false;
        }
        ColumnWidthsAreAuto = false;
        NotifyColumnLayoutChanged();
    }

    /// <summary>列を作りたて（幅・並び・表示すべて既定）へ戻す。空のレイアウトを流すのでは
    /// 並びだけ前のフォルダーのまま残るので、既定そのものを流す。既定の幅は仮置きで、
    /// このあと View が中身に合わせて配り直す（<see cref="AutoColumnWidthsRequested"/>）。</summary>
    private void ResetLayout()
    {
        ApplyLayout(DefaultLayout.Select(CloneSetting));
        ColumnWidthsAreAuto = true;
    }

    private static double ClampWidth(FilesColumnSetting setting, double width)
        => Math.Clamp(double.IsFinite(width) ? width : setting.DefaultWidth,
            setting.Key == FilesColumnKey.Name ? 120 : 40, 800);

    private void NotifyHistoryChanged()
    {
        OnPropertyChanged(nameof(CanGoBack));
        OnPropertyChanged(nameof(CanGoForward));
        GoBackCommand.NotifyCanExecuteChanged();
        GoForwardCommand.NotifyCanExecuteChanged();
        GoUpCommand.NotifyCanExecuteChanged();
    }

    /// <summary>現在地の親（無ければ null＝ドライブのルート）。</summary>
    private static string? ParentOf(string folder)
    {
        if (string.IsNullOrEmpty(folder))
            return null;
        var parent = Path.GetDirectoryName(folder);
        return string.IsNullOrEmpty(parent) || PathsEqual(parent, folder) ? null : parent;
    }

    private void UpdateBreadcrumbs()
    {
        Breadcrumbs.Clear();
        if (CurrentFolder.Length == 0)
            return;

        // 常にドライブから並べる。ここは住所欄なので、まず「フルパスとして読めること」を取る——
        // ワークスペースフォルダーを起点にすると、先頭が C:\Projects\Loomo なのか
        // D:\work\Loomo なのか分からないただの名前になる（同名のフォルダーはどこにでもある）。
        // 狭くて入りきらないぶんは View 側が右端（現在地）へ寄せて見せる。
        var segments = new List<string>();
        var current = CurrentFolder;
        while (true)
        {
            segments.Add(current);
            var parent = Path.GetDirectoryName(current);
            if (string.IsNullOrEmpty(parent) || PathsEqual(parent, current))
                break;
            current = parent;
        }
        segments.Reverse();

        for (var i = 0; i < segments.Count; i++)
        {
            var path = segments[i];
            Breadcrumbs.Add(new FilesBreadcrumb(NameOf(path), path, i == segments.Count - 1,
                _repositoryChips?.ForKnownRootPath(path)));
        }
    }

    private static string NameOf(string path)
    {
        var name = Path.GetFileName(path.TrimEnd('\\', '/'));
        return string.IsNullOrEmpty(name) ? path : name;
    }

    // ===== 一覧の読み込み・並べ替え・絞り込み =====

    private readonly record struct EntryLoadResult(
        List<FileEntryViewModel> Items, bool ReadFailed, bool Missing = false);

    private void LoadEntries(bool preserveSelection)
    {
        var result = EnumerateEntries(CurrentFolder, CancellationToken.None);
        ApplyLoadedEntries(result, preserveSelection, CurrentFolder);
    }

    private async Task<bool> LoadEntriesAsync(string folder)
    {
        var cts = new CancellationTokenSource();
        _entriesCts = cts;
        try
        {
            var result = await Task.Run(
                () => EnumerateEntries(folder, cts.Token), cts.Token);
            cts.Token.ThrowIfCancellationRequested();
            if (!ReferenceEquals(_entriesCts, cts) || !PathsEqual(CurrentFolder, folder))
                return false;

            ApplyLoadedEntries(result, preserveSelection: false, folder);
            return true;
        }
        catch (OperationCanceledException) when (cts.Token.IsCancellationRequested)
        {
            return false;
        }
        finally
        {
            if (ReferenceEquals(_entriesCts, cts))
                _entriesCts = null;
            cts.Dispose();
        }
    }

    private static EntryLoadResult EnumerateEntries(string folder, CancellationToken cancellationToken)
    {
        if (folder.Length == 0 || !Directory.Exists(folder))
            return new EntryLoadResult(new List<FileEntryViewModel>(), ReadFailed: false, Missing: folder.Length > 0);

        var items = new List<FileEntryViewModel>();
        try
        {
            foreach (var path in Directory.EnumerateFileSystemEntries(folder))
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    var info = Directory.Exists(path) ? new DirectoryInfo(path) : (FileSystemInfo)new FileInfo(path);
                    var isDirectory = info is DirectoryInfo;
                    var hidden = (info.Attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0;
                    var size = info is FileInfo file ? file.Length : 0L;
                    // Git 状態は一覧を集めた後に一括で照会する。ここで項目ごとに
                    // check-ignore を起動すると、件数ぶん同期プロセスを起動して UI を固めたうえ、
                    // 下の一括照会と同じ結果を二重に取得してしまう。
                    var entry = new FileEntryViewModel(path, isDirectory, size, info.LastWriteTime, hidden);
                    items.Add(entry);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // 読めない項目（別プロセスが消した直後など）はその1件だけ落とす。
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new EntryLoadResult(new List<FileEntryViewModel>(), ReadFailed: true);
        }

        return new EntryLoadResult(items, ReadFailed: false);
    }

    private void ApplyLoadedEntries(
        EntryLoadResult result, bool preserveSelection, string folder)
    {
        IsFolderMissing = result.Missing;
        if (result.ReadFailed)
        {
            _all = new List<FileEntryViewModel>();
            ApplyView(preserveSelection);
            EmptyMessage = "このフォルダーは読み取れません。";
            IsEmpty = true;
            return;
        }

        // 変更状態は既に読み込まれているキャッシュだけをここで使う。ignore 判定を含む
        // git プロセスの起動は StartGitStatusLoad でバックグラウンドに分離する。
        foreach (var entry in result.Items)
            entry.GitStatus = _gitStatus?.StatusForPath(entry.FullPath, entry.IsDirectory)
                ?? GitChangeKind.None;

        _all = result.Items;
        ApplyView(preserveSelection);
        StartGitStatusLoad(result.Items, folder, fresh: true);
    }

    /// <param name="fresh">見ているフォルダーのリポジトリは git から読み直す（ファイルの中身だけの変更は、.git の見張りに掛からない）。</param>
    private void StartGitStatusLoad(IReadOnlyList<FileEntryViewModel> entries, string folder, bool fresh = false)
    {
        if (_gitStatus is null || entries.Count == 0)
            return;

        CancelGitStatusLoad();
        var cts = new CancellationTokenSource();
        _gitStatusCts = cts;
        _ = LoadGitStatusesAsync(_gitStatus, entries, folder, fresh, cts);
    }

    private async Task LoadGitStatusesAsync(
        GitWorkspaceStatus git, IReadOnlyList<FileEntryViewModel> entries, string folder, bool fresh, CancellationTokenSource cts)
    {
        try
        {
            var (statuses, chips) = await Task.Run(() =>
            {
                var pairs = entries.Select(entry => (entry.FullPath, entry.IsDirectory)).ToList();
                if (fresh && git.Catalog.RepositoryFor(folder) is { } here)
                    git.Load(here.Root, fresh: true, cts.Token);
                var found = git.StatusesForPaths(pairs, cts.Token);
                // リポジトリの根のフォルダー行に印（§40.8.2）。一覧はここ（背景）で作ってよい。
                var repoChips = new Dictionary<string, RepositoryChipViewModel>(StringComparer.OrdinalIgnoreCase);
                if (_repositoryChips is not null)
                {
                    foreach (var entry in entries.Where(e => e.IsDirectory))
                    {
                        if (_repositoryChips.ForRootPath(entry.FullPath) is { } chip)
                            repoChips[entry.FullPath] = chip;
                    }
                }
                return (found, repoChips);
            }, cts.Token);
            cts.Token.ThrowIfCancellationRequested();
            if (!ReferenceEquals(_gitStatusCts, cts) || !PathsEqual(CurrentFolder, folder))
                return;

            foreach (var entry in entries)
            {
                entry.GitStatus = statuses.TryGetValue(entry.FullPath, out var status)
                    ? status : GitChangeKind.None;
                entry.Repository = chips.TryGetValue(entry.FullPath, out var chip) ? chip : null;
            }
            // 起こした直後は、パンくずを組んだ時点でリポジトリの一覧がまだ無い。
            if (Breadcrumbs.Any(b => b.Repository != _repositoryChips?.ForKnownRootPath(b.FullPath)))
                UpdateBreadcrumbs();
            ApplyView(preserveSelection: true);
        }
        catch (OperationCanceledException) { }
        catch { /* Git 不可用・権限エラー時はキャッシュ状態を表示したままにする。 */ }
        finally
        {
            if (ReferenceEquals(_gitStatusCts, cts))
                _gitStatusCts = null;
            cts.Dispose();
        }
    }

    private void CancelGitStatusLoad()
    {
        _gitStatusCts?.Cancel();
        _gitStatusCts = null;
    }

    private void CancelEntriesLoad()
    {
        _entriesCts?.Cancel();
        _entriesCts?.Dispose();
        _entriesCts = null;
    }

    private void ApplyView(bool preserveSelection)
    {
        var arranged = FilesListing.Arrange(_all, SortColumn, SortDescending, Filter, ShowHiddenFiles, GroupBy);
        if (preserveSelection)
            Reconcile(arranged);
        else
        {
            Entries.Clear();
            foreach (var entry in arranged)
                Entries.Add(entry);
        }
        EntriesView.Refresh();

        var folders = arranged.Count(e => e.IsDirectory);
        var files = arranged.Count - folders;
        var hiddenByFilter = _all.Count - arranged.Count;
        StatusText = CurrentFolder.Length == 0
            ? ""
            : $"{folders} フォルダー・{files} ファイル" + (hiddenByFilter > 0 ? $"（{hiddenByFilter} 件を非表示）" : "");

        IsEmpty = CurrentFolder.Length == 0 || arranged.Count == 0;
        if (CurrentFolder.Length > 0 && arranged.Count == 0)
            EmptyMessage = IsFolderMissing
                ? "このフォルダーは見つかりません。移動・削除されたか、ドライブがつながっていません。"
                : _all.Count == 0
                ? "このフォルダーは空です。"
                : Filter.Length == 0
                ? "隠しファイルのほかには何もありません。"
                : "絞り込みに一致する項目がありません。";

        UpdateThumbnails();
    }

    /// <summary>監視更新のとき、同じパスの行は既存インスタンスのまま位置と値だけ直す
    /// （作り直すと選択とスクロール位置が飛ぶ）。</summary>
    private void Reconcile(List<FileEntryViewModel> next)
    {
        var existing = new Dictionary<string, FileEntryViewModel>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in Entries)
            existing[entry.FullPath] = entry;

        for (var i = 0; i < next.Count; i++)
        {
            var target = next[i];
            if (existing.TryGetValue(target.FullPath, out var reused))
            {
                reused.Size = target.Size;
                reused.Modified = target.Modified;
                target = reused;
            }

            if (i < Entries.Count && ReferenceEquals(Entries[i], target))
                continue;

            var currentIndex = Entries.IndexOf(target);
            if (currentIndex >= 0)
                Entries.Move(currentIndex, i);
            else
                Entries.Insert(i, target);
        }

        while (Entries.Count > next.Count)
            Entries.RemoveAt(Entries.Count - 1);
    }

    partial void OnFilterChanged(string value) => ApplyView(preserveSelection: true);

    partial void OnGroupByChanged(FilesGroupBy value)
    {
        var normalized = FilesGrouping.Normalize(value);
        if (normalized != value)
        {
            GroupBy = normalized;
            return;
        }

        EntriesView.GroupDescriptions.Clear();
        if (GroupBy != FilesGroupBy.None)
            EntriesView.GroupDescriptions.Add(_groupDescription);
        if (_restoringLayout)
            return;
        ApplyView(preserveSelection: true);
        EntriesView.Refresh();
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    partial void OnShowHiddenFilesChanged(bool value)
    {
        ApplyView(preserveSelection: true);
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    partial void OnDisplayModeChanged(FilesDisplayMode value)
    {
        // バインディング以外から不正値が入っても、XAML側で全レイアウトが非表示にならないようにする。
        var normalized = FilesDisplayModes.Normalize(value);
        if (normalized != value)
        {
            DisplayMode = normalized;
            return;
        }
        UpdateThumbnails();
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>現在の表示世代だけにサムネイルを適用する。フォルダー移動や表示形式変更で
    /// 前の一覧の遅い Shell 応答が新しい一覧へ紛れ込まないよう、世代とキャンセルを二重に見る。</summary>
    private void UpdateThumbnails()
    {
        CancelThumbnailLoads();
        var edge = ThumbnailSupport.EdgeFor(DisplayMode);
        if (_thumbnails is null || edge == 0)
        {
            foreach (var entry in Entries)
                entry.ThumbnailImage = null;
            return;
        }

        var cts = new CancellationTokenSource();
        _thumbnailCts = cts;
        var generation = _thumbnailGeneration;
        foreach (var entry in Entries)
        {
            if (!ThumbnailSupport.IsSupported(entry.FullPath))
            {
                entry.ThumbnailImage = null;
                continue;
            }

            _ = LoadThumbnailAsync(entry, edge, generation, cts.Token);
        }
    }

    private async Task LoadThumbnailAsync(FileEntryViewModel entry, int edge, int generation, CancellationToken cancellationToken)
    {
        try
        {
            var image = await _thumbnails!.GetThumbnailAsync(entry.FullPath, edge, cancellationToken);
            if (!cancellationToken.IsCancellationRequested && generation == _thumbnailGeneration
                && Entries.Contains(entry))
                entry.ThumbnailImage = image;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // フォルダー移動・表示モード切替では通常の制御フロー。
        }
    }

    private void CancelThumbnailLoads()
    {
        _thumbnailGeneration++;
        _thumbnailCts?.Cancel();
        _thumbnailCts?.Dispose();
        _thumbnailCts = null;
    }

    /// <summary>列見出しのクリック。同じ列なら向きを反転、別の列なら昇順から。</summary>
    [RelayCommand]
    private void Sort(string? column)
    {
        if (!Enum.TryParse<FilesSortColumn>(column, out var target))
            return;
        if (SortColumn == target)
            SortDescending = !SortDescending;
        else
        {
            SortColumn = target;
            // 日時・サイズは「大きい／新しい方を見たい」ことが多いので、選んだ直後は降順から。
            SortDescending = target is FilesSortColumn.Modified or FilesSortColumn.Size;
        }
        OnPropertyChanged(nameof(NameSortMark));
        OnPropertyChanged(nameof(SizeSortMark));
        OnPropertyChanged(nameof(ModifiedSortMark));
        OnPropertyChanged(nameof(TypeSortMark));
        ApplyView(preserveSelection: true);
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    // ===== ファイル操作（ツリーと同じ FolderTreeCommandHandler へ委譲） =====

    /// <summary>新規作成の親フォルダー（＝現在地）。フォルダーを開いていなければ null。</summary>
    public string? TargetDirectory => CurrentFolder.Length > 0 && Directory.Exists(CurrentFolder)
        ? CurrentFolder
        : null;

    public string CreateEntry(string name, bool isDirectory)
    {
        var parent = TargetDirectory ?? throw new InvalidOperationException("フォルダーが開かれていません。");
        var created = _commands.Create(parent, name, isDirectory);
        Refresh();
        PendingSelection = created;
        return created;
    }

    /// <summary>新規作成の置き場所（現在地と、それを含む .NET プロジェクト）。</summary>
    public NewFileLocation NewFileLocationFor(string directory)
        => NewFileLocation.For(directory, _workspace.FolderFor(directory));

    /// <summary>テンプレートから現在地へ作る（取り消しは Ctrl+Z の 1 手）。作ったものを選ぶ。</summary>
    public async Task<NewFileCreation> CreateFromTemplateAsync(
        NewFileTemplate template, string name, NewFileLocation location, CancellationToken cancellationToken)
    {
        var creation = await NewFileTemplateCreator.CreateAsync(template, name, location, _commands, cancellationToken);
        Refresh();
        if (creation.Created.FirstOrDefault() is { } first)
            PendingSelection = first;
        return creation;
    }

    public string RenameEntry(FileEntryViewModel entry, string newName)
    {
        var oldPath = Path.GetFullPath(entry.FullPath);
        var newPath = _commands.Rename(oldPath, newName, entry.IsDirectory);
        EntryRenamed?.Invoke(this, new EntryRenamedEventArgs(oldPath, newPath, entry.IsDirectory));
        Refresh();
        PendingSelection = newPath;
        return newPath;
    }

    public void DeleteEntry(FileEntryViewModel entry)
    {
        var path = Path.GetFullPath(entry.FullPath);
        _commands.Delete(path, entry.IsDirectory);
        EntryDeleted?.Invoke(this, path);
        Refresh();
    }

    /// <summary>クリップボード／ドロップされた項目を現在地へコピー（move=false）または移動する。
    /// 貼り付け元・貼り付け先ともワークスペースの内外を問わない（エクスプローラーと同じ）。</summary>
    public string PasteEntry(string sourcePath, bool move) => PasteEntry(CurrentFolder, sourcePath, move);

    public string PasteEntry(string targetDirectory, string sourcePath, bool move)
    {
        var source = Path.GetFullPath(sourcePath);
        var isDirectory = _commands.DirectoryExists(source);
        var destination = _commands.Paste(targetDirectory, source, move);
        if (move)
            EntryRenamed?.Invoke(this, new EntryRenamedEventArgs(source, destination, isDirectory));
        Refresh();
        PendingSelection = destination;
        return destination;
    }

    /// <summary>競合解決付きの貼り付け。キャンセル／スキップ時は表示と選択を変更しない。</summary>
    public FilePasteResult PasteEntry(
        string targetDirectory,
        string sourcePath,
        bool move,
        Func<FileConflictContext, FileConflictDecision> resolver)
    {
        var source = Path.GetFullPath(sourcePath);
        var isDirectory = _commands.DirectoryExists(source);
        var result = _commands.PasteWithConflict(targetDirectory, source, move, resolver);
        if (result.DestinationPath is not { } destination)
            return result;

        if (move)
            EntryRenamed?.Invoke(this, new EntryRenamedEventArgs(source, destination, isDirectory));
        Refresh();
        PendingSelection = destination;
        return result;
    }

    public string DuplicateEntry(FileEntryViewModel entry)
    {
        var parent = Path.GetDirectoryName(Path.GetFullPath(entry.FullPath))
            ?? throw new InvalidOperationException("親フォルダーを特定できません。");
        var copied = _commands.Paste(parent, Path.GetFullPath(entry.FullPath), move: false);
        Refresh();
        PendingSelection = copied;
        return copied;
    }

    // ===== Undo / Redo =====
    // 履歴は箱のファイル一覧で 1 本（部屋のツリーとは別のプロセスなので、履歴も別）。

    /// <summary>ファイル操作の Undo／Redo 履歴。</summary>
    public FileOperationHistory History => _commands.History;

    /// <summary>複数選択ぶんを 1 回の Undo でまとめて戻すためのくくり。</summary>
    public IDisposable BeginFileOperationBatch() => History.BeginBatch();

    /// <summary>直近のファイル操作を元に戻す（戻せないときは <see cref="InvalidOperationException"/>）。</summary>
    public FileOperationResult UndoFileOperation() => ApplyHistoryResult(History.Undo());

    /// <summary>元に戻したファイル操作をやり直す。</summary>
    public FileOperationResult RedoFileOperation() => ApplyHistoryResult(History.Redo());

    /// <summary>ZIP の再生成を UI スレッドで塞がない非同期版。</summary>
    public async Task<FileOperationResult> RedoFileOperationAsync(CancellationToken cancellationToken = default)
        => ApplyHistoryResult(await History.RedoAsync(cancellationToken));

    private FileOperationResult ApplyHistoryResult(FileOperationResult result)
    {
        foreach (var effect in result.Effects)
        {
            if (effect.MovedFrom is not null && effect.MovedTo is not null)
                EntryRenamed?.Invoke(this, new EntryRenamedEventArgs(effect.MovedFrom, effect.MovedTo, effect.IsDirectory));
            if (effect.Removed is not null)
                EntryDeleted?.Invoke(this, effect.Removed);
        }
        Refresh();
        // 戻した先が今見ているフォルダーの中なら、その行を選ぶ（別フォルダーなら選択は動かさない）。
        if (result.RevealPath is { } reveal
            && string.Equals(Path.GetDirectoryName(reveal), CurrentFolder, StringComparison.OrdinalIgnoreCase))
            PendingSelection = reveal;
        return result;
    }

    /// <summary>「相対パスをコピー」用。基準は所属するワークスペースフォルダー（マルチルートで
    /// プライマリ固定にすると「..\..\」だらけの使えないパスになる）。外のファイルはフルパスのまま。</summary>
    public string RelativePathFor(FileEntryViewModel entry)
    {
        var full = Path.GetFullPath(entry.FullPath);
        var owner = _workspace.FolderFor(full);
        return owner is null ? full : Path.GetRelativePath(owner, full);
    }

    /// <summary>ドロップ先として妥当なフォルダー。行の上ならそのフォルダー、空き領域なら現在地。</summary>
    public string? DropTargetFor(FileEntryViewModel? entry)
    {
        var target = entry is { IsDirectory: true } ? entry.FullPath : CurrentFolder;
        return target.Length > 0 && Directory.Exists(target) ? target : null;
    }

    public void NotifySelected(string fullPath) => _workspace.SelectedPath = fullPath;

    public void RequestOpenInBrowser(string fullPath)
    {
        if (File.Exists(fullPath))
            OpenInBrowserRequested?.Invoke(this, fullPath);
    }

    public void RequestSetInTerminal(FileEntryViewModel entry)
    {
        if (_commands.EntryExists(entry.FullPath, entry.IsDirectory))
            SetInTerminalRequested?.Invoke(this, new TerminalSetRequest(entry.FullPath, entry.IsDirectory));
    }

    public void RequestOpenInViewer(FileEntryViewModel entry)
    {
        if (_commands.EntryExists(entry.FullPath, entry.IsDirectory))
            OpenInViewerRequested?.Invoke(this, entry.FullPath);
    }

    /// <summary>Diff ペインでの比較要求。<paramref name="rightPath"/> が null なら
    /// クリップボードとの比較（ツリーの「Diff へ送る」と同じ）。</summary>
    public void RequestCompare(string leftPath, string? rightPath)
    {
        if (!File.Exists(leftPath))
            return;
        if (rightPath is not null && !File.Exists(rightPath))
            return;
        CompareRequested?.Invoke(this, new FileCompareRequest(leftPath, rightPath));
    }

    /// <summary>フォルダー同士の比較を要求する（§24.5.3）。左＝先に選んだ方。どちらも実在フォルダーのときだけ。</summary>
    public void RequestCompareFolders(string leftPath, string rightPath)
    {
        if (Directory.Exists(leftPath) && Directory.Exists(rightPath))
            CompareRequested?.Invoke(this, new FileCompareRequest(leftPath, rightPath));
    }

    public void RequestSearchInFolder(string folder)
    {
        // 検索はワークスペースを対象にする道具なので、外のフォルダーは渡さない。
        if (Directory.Exists(folder) && _workspace.Contains(folder))
            SearchInFolderRequested?.Invoke(this, folder);
    }

    /// <summary>そのフォルダーを検索へ送れるか（コンテキストメニューの出し分け）。</summary>
    public bool CanSearchIn(string folder) => Directory.Exists(folder) && _workspace.Contains(folder);

    // ===== Windows シェル連携（アプリで開く／ZIP／クイックアクセス） =====
    private IShellFileOperations? _shellOperations;
    private IQuickAccessService? _quickAccess;

    public IShellFileOperations ShellOperations => _shellOperations ??= new ShellFileOperations();

    public IQuickAccessService QuickAccess => _quickAccess ??= new WindowsQuickAccessService();

    /// <summary>選択項目を同じ親フォルダーの ZIP にまとめ、生成物のフルパスを返す。
    /// Ctrl+Z で取り消せる。
    ///
    /// <para>一覧の読み直しはここではせず、呼び出し側（View）が UI スレッドで行う——
    /// <see cref="Entries"/> は Dispatcher スレッドの持ち物で、await の戻り先を
    /// このメソッドの都合で決めてしまうと、UI の無い呼び出し元から使えなくなる。</para></summary>
    public Task<string> CompressEntriesAsync(
        IEnumerable<FileEntryViewModel> entries,
        CancellationToken cancellationToken = default)
    {
        var paths = entries
            .Where(entry => entry is not null)
            .Select(entry => entry.FullPath)
            .ToArray();
        return _commands.CompressToZipAsync(paths, cancellationToken);
    }

    /// <summary>クイックアクセスへ留められる選択か（フォルダーで、まだ留まっていない）。</summary>
    public bool CanPinToQuickAccess(IEnumerable<FileEntryViewModel> entries)
        => QuickAccess.IsAvailable && entries.Any(entry =>
            entry.IsDirectory && QuickAccess.CanPin(entry.FullPath));

    public bool CanUnpinFromQuickAccess(IEnumerable<FileEntryViewModel> entries)
        => QuickAccess.IsAvailable && entries.Any(entry =>
            entry.IsDirectory && QuickAccess.IsPinned(entry.FullPath));

    /// <summary>ピン留め／解除は Explorer の照会と反映待ちで秒単位かかるので、UI スレッドの外で行う
    /// （FolderTree 側と同じ理由・同じ作法）。ピン済みかどうかの判定はサービス側の最新照会に任せる。</summary>
    public Task<QuickAccessBatchResult> PinToQuickAccessAsync(IEnumerable<FileEntryViewModel> entries)
        => QuickAccess.PinManyAsync(QuickAccessTargets(entries));

    public Task<QuickAccessBatchResult> UnpinFromQuickAccessAsync(IEnumerable<FileEntryViewModel> entries)
        => QuickAccess.UnpinManyAsync(QuickAccessTargets(entries));

    private static IReadOnlyList<string> QuickAccessTargets(IEnumerable<FileEntryViewModel> entries)
        => entries
            .Where(entry => entry.IsDirectory)
            .Select(entry => entry.FullPath)
            .ToList();

    public QuickAccessBatchResult PinToQuickAccess(IEnumerable<FileEntryViewModel> entries)
        => QuickAccess.PinMany(entries
            .Where(entry => entry.IsDirectory)
            .Select(entry => entry.FullPath)
            .Where(QuickAccess.CanPin));

    public QuickAccessBatchResult UnpinFromQuickAccess(IEnumerable<FileEntryViewModel> entries)
        => QuickAccess.UnpinMany(entries
            .Where(entry => entry.IsDirectory)
            .Select(entry => entry.FullPath)
            .Where(QuickAccess.IsPinned));

    /// <summary>クイックアクセスを変えた直後は「場所」の短期キャッシュを捨てる
    /// （捨てないと、留めたばかりのフォルダーが30秒間出てこない）。</summary>
    public void InvalidateQuickAccessCache()
        => (_places as IQuickAccessCacheInvalidator)?.InvalidateQuickAccessCache();

    /// <summary>Git のメニューを出せるか（ワークスペースのリポジトリの中）。</summary>
    public bool CanGitFor(FileEntryViewModel? entry) => entry is not null && RepositoryOf(entry.FullPath) is not null;

    public bool CanAddToGitignoreFor(FileEntryViewModel? entry)
        => entry is not null && RepositoryOf(Path.GetDirectoryName(entry.FullPath)) is not null;

    private GitRepositoryInfo? RepositoryOf(string? path)
        => path is not null && _workspace.Contains(path) ? _gitStatus?.Catalog.KnownRepositoryFor(path) : null;

    /// <summary>Git Blame・履歴を出してほしい（出すのは部屋のエディタと Git ペイン）。</summary>
    public event EventHandler<string>? GitBlameRequested;
    public event EventHandler<string>? GitHistoryRequested;

    public void RequestGitBlame(FileEntryViewModel entry)
    {
        if (!entry.IsDirectory && CanGitFor(entry) && File.Exists(entry.FullPath))
            GitBlameRequested?.Invoke(this, entry.FullPath);
    }

    public void RequestGitHistory(FileEntryViewModel entry)
    {
        if (CanGitFor(entry) && _commands.EntryExists(entry.FullPath, entry.IsDirectory))
            GitHistoryRequested?.Invoke(this, entry.FullPath);
    }

    /// <summary>それを中に持つリポジトリの根の .gitignore へ足す（入れ子のリポジトリ自身は、外側に書く・§40.8.1）。</summary>
    public void AddToGitignore(FileEntryViewModel entry)
    {
        if (RepositoryOf(Path.GetDirectoryName(entry.FullPath)) is { } repository
            && _commands.EntryExists(entry.FullPath, entry.IsDirectory)
            && _commands.AddToGitignore(repository.Root, entry.FullPath, entry.IsDirectory))
            Refresh();
    }

    private static bool TryNormalizeFolder(string? path, out string folder)
    {
        folder = "";
        if (string.IsNullOrWhiteSpace(path))
            return false;
        string full;
        try
        {
            full = Path.GetFullPath(path);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
        if (!Directory.Exists(full))
            return false;
        folder = full;
        return true;
    }

    private static bool PathsEqual(string a, string b)
        => string.Equals(
            a.TrimEnd('\\', '/'), b.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);

    public void Dispose()
    {
        CancelThumbnailLoads();
        CancelGitStatusLoad();
        CancelEntriesLoad();
        _watcher.Dispose();
        FileIcons.PaletteChanged -= OnPaletteChanged;
        _pins.PinsChanged -= OnPinsChanged;
        if (Recent is not null)
            Recent.Changed -= OnRecentChanged;
        if (_gitStatus is not null)
            _gitStatus.StatusLoaded -= OnRepositoryStatusLoaded;
    }
}
