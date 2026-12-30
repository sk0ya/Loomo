using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.Core.Files;

namespace sk0ya.Loomo.App.ViewModels;

/// <summary>ワークスペースが抱えるフォルダー1件（一覧の行を開くと下にぶら下がる）。
/// プライマリ（<see cref="WorkspaceEntryViewModel.RootPath"/>）も含めて全部並べる——行にパスを出すのを
/// やめたぶん、開いたときに「このワークスペースが何を見ているか」が全部読めるようにする。</summary>
public sealed class WorkspaceFolderEntryViewModel(WorkspaceEntryViewModel owner, string path, bool isPrimary)
{
    /// <summary>このフォルダーを持つワークスペース（右クリック操作の対象を引くのに使う）。</summary>
    public WorkspaceEntryViewModel Owner { get; } = owner;

    public string Path { get; } = path;
    public string Name { get; } = WorkspaceListViewModel.DisplayName(path);

    /// <summary>ワークスペースのルート（＝取り除けないフォルダー）。</summary>
    public bool IsPrimary { get; } = isPrimary;

    /// <summary>「ルート」の印を出すか。単一フォルダーのワークスペースでは出さない
    /// ——並んでいるのがそれ1つなら、印は全行に付くだけで何も区別しない。</summary>
    public bool ShowPrimaryTag => IsPrimary && Owner.IsMultiRoot;
}

/// <summary>切替ポップアップ（<c>WorkspaceSwitcherView</c>）に並ぶ1行。フォルダ名・手で付けた表示名・
/// ピン留め・最終利用・フォルダの実在・ワークスペースのフォルダー一覧を持つ。</summary>
public sealed partial class WorkspaceEntryViewModel : ObservableObject
{
    public WorkspaceEntryViewModel(WorkspaceSnapshot snapshot)
    {
        Id = snapshot.Id;
        RootPath = snapshot.RootPath;
        _name = string.IsNullOrWhiteSpace(snapshot.Name)
            ? WorkspaceListViewModel.DisplayName(snapshot.RootPath)
            : snapshot.Name;
        _customName = snapshot.CustomName;
        _isPinned = snapshot.Pinned;
        _lastUsedUtc = snapshot.LastUsedUtc;
        WorktreeOf = snapshot.WorktreeOf;
        ApplyFolders(snapshot.FolderPaths);
    }

    public Guid Id { get; }
    public string RootPath { get; }

    /// <summary>git ワークツリー用に写して作った部屋なら、本体のワークツリーのパス（§24.17.1）。</summary>
    public string? WorktreeOf { get; }

    public bool IsWorktreeRoom => WorktreeOf is not null;

    /// <summary>一覧で本体の部屋の下に字下げして並べているか（本体が絞り込みで外れたら上の階層へ出る）。</summary>
    [ObservableProperty] private bool _isNested;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Label))]
    [NotifyPropertyChangedFor(nameof(ToolTip))]
    private string _name;

    /// <summary>ユーザーが付けた表示名（null ならフォルダ名を出す）。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Label))]
    [NotifyPropertyChangedFor(nameof(HasCustomName))]
    [NotifyPropertyChangedFor(nameof(ToolTip))]
    private string? _customName;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LastUsedLabel))]
    [NotifyPropertyChangedFor(nameof(ToolTip))]
    private DateTime _lastUsedUtc;

    [ObservableProperty] private bool _isActive;
    [ObservableProperty] private bool _isPinned;

    /// <summary>ルートフォルダが見つからない（消された・外付けドライブが外れた等）。
    /// 切り替えても中身が復元できないので、一覧では警告色で出して削除へ誘導する。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ToolTip))]
    private bool _isMissing;

    /// <summary>このワークスペースのフォルダー（プライマリ＋マルチルートの追加ぶん）。</summary>
    public ObservableCollection<WorkspaceFolderEntryViewModel> Folders { get; } = new();

    /// <summary>この行のフォルダーを出しているか。行のホバーで現れる「🗂」と、一覧全体の
    /// 「🗂 パス」の両方が触る。**その場かぎりの表示状態で、保存はしない**（開きっぱなしを
    /// 復元したいものではないし、索引に持たせるほどの情報でもない）。</summary>
    [ObservableProperty] private bool _isExpanded;

    public bool HasFolders => Folders.Count > 0;

    /// <summary>マルチルート（プライマリ以外のフォルダーがある）。フォルダーを出したときに
    /// 「ルート」の印を添えるかの判定にだけ使う（一覧の行そのものには何も出さない）。</summary>
    public bool IsMultiRoot => Folders.Count > 1;

    /// <summary>一覧・タイトルバーに出す名前。</summary>
    public string Label => string.IsNullOrWhiteSpace(CustomName) ? Name : CustomName!;

    public bool HasCustomName => !string.IsNullOrWhiteSpace(CustomName);

    public string LastUsedLabel => WorkspaceListViewModel.RelativeTime(LastUsedUtc);

    public string ToolTip
    {
        get
        {
            var lines = new List<string> { RootPath };
            if (IsWorktreeRoom)
                lines.Add("🌿 ワークツリーの部屋（ワークツリーが消えると一覧からも外れます）");
            if (HasCustomName)
                lines.Add($"フォルダ名: {Name}");
            lines.Add($"最終利用: {LastUsedUtc.ToLocalTime():yyyy/M/d HH:mm}（{LastUsedLabel}）");
            if (IsMultiRoot)
                lines.Add($"フォルダー {Folders.Count}（🗂 パスで表示）");
            if (IsMissing)
                lines.Add("⚠ このフォルダは見つかりません");
            return string.Join("\n", lines);
        }
    }

    /// <summary>フォルダー（プライマリ＋追加ぶん）を反映する。中身が同じなら触らない（開いている
    /// 一覧の行が保存のたびに作り直されて、開閉やホバーが飛ぶのを避ける）。</summary>
    internal void ApplyFolders(IReadOnlyList<string> additionalPaths)
    {
        var paths = new List<string>();
        if (!string.IsNullOrWhiteSpace(RootPath))
            paths.Add(RootPath);
        paths.AddRange(additionalPaths);

        if (Folders.Select(f => f.Path).SequenceEqual(paths, StringComparer.OrdinalIgnoreCase))
            return;

        Folders.Clear();
        for (var i = 0; i < paths.Count; i++)
            Folders.Add(new WorkspaceFolderEntryViewModel(this, paths[i], isPrimary: i == 0));

        OnPropertyChanged(nameof(HasFolders));
        OnPropertyChanged(nameof(IsMultiRoot));
        OnPropertyChanged(nameof(ToolTip));
    }

    /// <summary>相対時刻の表示は時間の経過だけで変わる（プロパティは変わらない）ので、
    /// ポップアップを開くたびに更新を促す。</summary>
    internal void RefreshLastUsedLabel() => OnPropertyChanged(nameof(LastUsedLabel));
}

public sealed partial class WorkspaceListViewModel : ObservableObject
{
    /// <summary>全体の情報：どのワークスペースがあるか。すべての Loomo で 1 つ（変えたことだけを排他で書く）。</summary>
    private readonly WorkspaceCatalogStore _catalog;

    /// <summary>ワークスペース個別の情報の置き場。</summary>
    private readonly WorkspaceRoomStore _rooms;

    /// <summary>手元の写し。どれを開いているか（<c>ActiveWorkspaceId</c>）はこの Loomo のもので、別の Loomo の切替では変わらない。</summary>
    private readonly WorkspaceState _state;

    /// <summary>登録されている全ワークスペース（追加順）。表示の並びは <see cref="FilteredWorkspaces"/> が持つ。</summary>
    public ObservableCollection<WorkspaceEntryViewModel> Workspaces { get; } = new();

    /// <summary>一覧に出すぶん。ピン留め→最終利用の新しい順に並べ、<see cref="Filter"/> で絞り込む。
    /// 要素は <see cref="Workspaces"/> と同じインスタンスなので、選択やバインドは壊れない。</summary>
    public ObservableCollection<WorkspaceEntryViewModel> FilteredWorkspaces { get; } = new();

    public event EventHandler<WorkspaceSnapshot>? WorkspaceActivated;

    /// <summary>ワークスペースを一覧から取り除いた（フォルダ自体は消さない）。引数は取り除いた Id。
    /// ShellWindow がこの Id のキャッシュ済みタブ実体（端末プロセス・WebView2）を破棄するために使う。</summary>
    public event EventHandler<Guid>? WorkspaceRemoved;

    /// <summary>アクティブなワークスペースから追加フォルダーを外してほしい（引数はパス）。
    /// 生きている FolderTree を持つ ShellWindow 側で <c>IWorkspaceService.RemoveFolder</c> を呼ぶ。</summary>
    public event EventHandler<string>? FolderRemoveRequested;

    /// <summary>切り替える前に聞く口：ほかの部屋で開いている等で、そちらを見せたなら true（ここでは切り替えない）。</summary>
    internal Func<WorkspaceSnapshot, bool>? OpenElsewhere { get; set; }

    /// <summary>フォルダーを外す前に聞く口：ほかの部屋が開いているワークスペースなら、その部屋に頼んで true。</summary>
    internal Func<WorkspaceFolderEntryViewModel, bool>? RemoveFolderElsewhere { get; set; }

    /// <summary>一覧の絞り込み（名前・パスの部分一致、空白区切りは AND）。</summary>
    [ObservableProperty] private string _filter = "";

    /// <summary>一覧で選択中（＝キーボードのカーソル位置）の行。選択しただけでは切り替わらない
    /// ——切替は明示的な起動操作（クリック／Enter）だけで起きる。
    /// 矢印キーで一覧をたどるたびにワークスペースが切り替わってしまうのを避けるため。</summary>
    [ObservableProperty] private WorkspaceEntryViewModel? _selectedWorkspace;

    /// <summary>現在アクティブな行（タイトルバーのボタン表示に使う）。</summary>
    [ObservableProperty] private WorkspaceEntryViewModel? _activeEntry;

    public WorkspaceListViewModel(WorkspaceCatalogStore catalog, WorkspaceRoomStore rooms)
    {
        _catalog = catalog;
        _rooms = rooms;
        _state = WorkspaceStartupLoad.Load(catalog, rooms);

        foreach (var snapshot in _state.Workspaces
                     .Where(w => !string.IsNullOrWhiteSpace(w.RootPath))
                     .OrderByDescending(w => w.LastUsedUtc))
        {
            Workspaces.Add(new WorkspaceEntryViewModel(snapshot)
            {
                IsActive = snapshot.Id == _state.ActiveWorkspaceId
            });
        }

        RefreshEntries();
    }

    public WorkspaceSnapshot? ActiveWorkspace =>
        _state.ActiveWorkspaceId is { } id ? FindSnapshot(id) : null;

    partial void OnFilterChanged(string value) => RebuildFiltered();

    [RelayCommand]
    private void OpenFolder()
    {
        var dlg = new OpenFolderDialog { Title = "ワークスペースフォルダを選択" };
        if (dlg.ShowDialog() == true)
            ActivateFolder(dlg.FolderName);
    }

    [RelayCommand]
    private void ActivateWorkspace(WorkspaceEntryViewModel? entry)
    {
        if (entry is null)
            return;

        var snapshot = FindSnapshot(entry.Id);
        if (snapshot is not null)
            Activate(snapshot);
    }

    /// <summary>
    /// ワークスペース詳細を非同期で読み込んでから切り替える、アプリ本体向けの入口。
    /// 既存の同期コマンドはテスト・互換用に残し、UIからはこちらを使う。
    /// </summary>
    public async Task ActivateWorkspaceAsync(
        WorkspaceEntryViewModel? entry, CancellationToken ct = default)
    {
        if (entry is null)
            return;

        var snapshot = FindSnapshot(entry.Id);
        if (snapshot is null)
            return;

        if (_state.ActiveWorkspaceId == snapshot.Id)
        {
            snapshot.LastUsedUtc = DateTime.UtcNow;
            Record(snapshot);
            RefreshEntries();
            return;
        }
        if (OpenElsewhere?.Invoke(snapshot) == true)
            return;

        var loaded = await _rooms.LoadWorkspaceAsync(snapshot.Id, ct).ConfigureAwait(true);
        ct.ThrowIfCancellationRequested();
        if (loaded is not null && !ReferenceEquals(loaded, snapshot))
            snapshot = ReplaceWithLoaded(snapshot, loaded);

        ActivateLoaded(snapshot);
    }

    /// <summary>ピン留めの切替。ピン留めは一覧の並び（上部固定）だけに効き、切替の挙動は変わらない。</summary>
    [RelayCommand]
    private void TogglePin(WorkspaceEntryViewModel? entry)
    {
        if (entry is null || FindSnapshot(entry.Id) is not { } snapshot)
            return;

        snapshot.Pinned = !snapshot.Pinned;
        entry.IsPinned = snapshot.Pinned;
        var pinned = snapshot.Pinned;
        _catalog.Update(index => index.Edit(entry.Id, w => w.Pinned = pinned));
        RefreshEntries();
    }

    [RelayCommand]
    private void ClearFilter() => Filter = "";

    /// <summary>一覧をパス一覧として読むモード（絞り込み欄の隣のボタンの状態）。切り替えると
    /// 全行のフォルダー表示をまとめて合わせる。行ごとの「🗂」で個別に開き直せる。</summary>
    [ObservableProperty] private bool _showFolders;

    /// <summary>フォルダー表示の一括切替（絞り込み欄の隣のボタン）。</summary>
    [RelayCommand]
    private void ToggleFolders()
    {
        ShowFolders = !ShowFolders;
        foreach (var entry in Workspaces)
            entry.IsExpanded = ShowFolders;
    }

    /// <summary>1行ぶんのフォルダー表示切替（行のホバーで現れる「🗂」）。保存しない一時的な状態。</summary>
    [RelayCommand]
    private void ToggleRowFolders(WorkspaceEntryViewModel? entry)
    {
        if (entry is not null)
            entry.IsExpanded = !entry.IsExpanded;
    }

    /// <summary>追加フォルダーをワークスペースから取り除く（フォルダ自体は消さない）。
    /// アクティブなワークスペースは<em>生きている</em> FolderTree／WorkspaceService を通す必要があるので
    /// <see cref="FolderRemoveRequested"/> で購読側（ShellWindow）に任せ、スナップショットへの反映は
    /// 通常の保存経路（<c>CaptureInto</c>）に乗せる。非アクティブなものはここでスナップショットを直接直す。</summary>
    public void RemoveFolder(WorkspaceFolderEntryViewModel? folder)
    {
        // プライマリ（ルート）は外せない——それはワークスペースそのものを消すことになる。
        if (folder is null or { IsPrimary: true } || FindSnapshot(folder.Owner.Id) is not { } snapshot)
            return;

        if (RemoveFolderElsewhere?.Invoke(folder) == true)
            return;

        if (snapshot.Id == _state.ActiveWorkspaceId)
        {
            FolderRemoveRequested?.Invoke(this, folder.Path);
            return;
        }

        // 中身を読んでから直す（読まずに一覧だけ直すと、次に開いたとき中身のほうから戻ってくる）。
        if (!snapshot.IsDetailsLoaded && _rooms.LoadWorkspace(snapshot.Id) is { } loaded)
            snapshot = ReplaceWithLoaded(snapshot, loaded);
        snapshot.AdditionalFolders.RemoveAll(f =>
            string.Equals(f.FolderPath, folder.Path, StringComparison.OrdinalIgnoreCase));
        snapshot.CachedAdditionalFolders?.RemoveAll(p =>
            string.Equals(p, folder.Path, StringComparison.OrdinalIgnoreCase));
        if (snapshot.IsDetailsLoaded)
            _rooms.Save(snapshot);
        Record(snapshot);
        RefreshEntries();
    }

    /// <summary>表示名を付け替える（空／フォルダ名と同じなら既定＝フォルダ名に戻す）。
    /// フォルダ名そのものは変えない。</summary>
    public void Rename(WorkspaceEntryViewModel? entry, string? name)
    {
        if (entry is null || FindSnapshot(entry.Id) is not { } snapshot)
            return;

        var trimmed = name?.Trim();
        snapshot.CustomName =
            string.IsNullOrEmpty(trimmed) || trimmed == DisplayName(snapshot.RootPath) ? null : trimmed;
        var customName = snapshot.CustomName;
        _catalog.Update(index => index.Edit(entry.Id, w => w.CustomName = customName));
        RefreshEntries();
    }

    /// <summary>ポップアップを開く直前の更新。フォルダの実在確認（消えたワークスペースの警告表示）と
    /// 相対時刻の振り直しは、ここでだけ行う（保存のたびにディスクを叩かないため）。</summary>
    public void Refresh()
    {
        TakeInOtherRooms();
        var probed = new Dictionary<Guid, List<string>>();
        PruneVanishedWorktreeRooms();
        foreach (var entry in Workspaces)
        {
            entry.IsMissing = !string.IsNullOrWhiteSpace(entry.RootPath) && !Directory.Exists(entry.RootPath);
            entry.RefreshLastUsedLabel();

            // 追加フォルダーが索引に無いぶん（この機能より前に書かれた workspaces.json）だけ、
            // 詳細から一度だけ拾って索引へ載せる。以後は索引にあるので読まない——開くたびに
            // 全ワークスペースの state.json を読みに行くのは重い。
            if (FindSnapshot(entry.Id) is { IsDetailsLoaded: false, CachedAdditionalFolders: null } stale)
            {
                stale.CachedAdditionalFolders = _rooms.LoadWorkspace(stale.Id)?.FolderPaths.ToList() ?? [];
                probed[stale.Id] = stale.CachedAdditionalFolders;
            }
        }
        if (probed.Count > 0)
            _catalog.Update(index =>
            {
                foreach (var (id, folders) in probed)
                    index.Edit(id, w => w.AdditionalFolders = folders);
            });
        RefreshEntries();
    }

    /// <summary>ワークスペースを一覧から取り除く（フォルダ自体は削除しない）。アクティブなものを取り除くときは、
    /// 先に最近使った別のワークスペースへ切り替えてから取り除く（切替で現在の内容が退避され、タブ実体が安全に外れる）。</summary>
    [RelayCommand(CanExecute = nameof(CanRemoveWorkspace))]
    private void RemoveWorkspace(WorkspaceEntryViewModel? entry)
    {
        if (entry is null)
            return;

        var snapshot = FindSnapshot(entry.Id);
        if (snapshot is null)
            return;

        if (_state.ActiveWorkspaceId == entry.Id)
        {
            var next = _state.Workspaces
                .Where(w => w.Id != entry.Id && !string.IsNullOrWhiteSpace(w.RootPath))
                .OrderByDescending(w => w.LastUsedUtc)
                .FirstOrDefault();

            if (next is null)
                ForgetActive();
            else
                Activate(next);
        }

        Drop([entry]);
    }

    /// <summary>一覧から削除してよいかの問い。フォルダ自体は消さないが、保存状態は外れる（30 日のあいだ戻せる・§24.135）。</summary>
    internal static string RemoveQuestion(string label)
        => $"ワークスペース「{label}」を一覧から削除しますか？\nフォルダ自体は削除されません。\n"
           + "タブ・レイアウト・未保存の編集は、30 日のあいだパレットの「削除したワークスペースを戻す…」で戻せます。";

    /// <summary>（アクティブでない）部屋を一覧と保存から消す。何件でも保存と一覧の組み直しは1回。</summary>
    private void Drop(IReadOnlyList<WorkspaceEntryViewModel> entries)
    {
        if (entries.Count == 0)
            return;
        foreach (var entry in entries)
        {
            var summary = FindSnapshot(entry.Id) is { } snapshot ? WorkspaceSummary.From(snapshot) : null;
            _state.Workspaces.RemoveAll(w => w.Id == entry.Id);
            Workspaces.Remove(entry);
            _rooms.DeleteWorkspace(entry.Id, summary);
        }
        var dropped = entries.Select(e => e.Id).ToHashSet();
        _catalog.Update(index => index.Workspaces.RemoveAll(w => dropped.Contains(w.Id)));
        RemoveWorkspaceCommand.NotifyCanExecuteChanged();
        RefreshEntries();

        foreach (var entry in entries)
            WorkspaceRemoved?.Invoke(this, entry.Id);
    }

    /// <summary>一覧から削除して、まだ戻せるワークスペース（§24.135）。</summary>
    public IReadOnlyList<RemovedWorkspace> RemovedWorkspaces() => _rooms.ListRemoved();

    /// <summary>削除したワークスペースを、配置・タブ・未保存の編集ごと一覧へ戻して開く。同じフォルダーを開き直していたら、
    /// そちらと入れ替える（入れ替えたほうも戻せる側へ回る）。</summary>
    public bool RestoreRemoved(RemovedWorkspace removed)
    {
        TakeInOtherRooms();
        if (!_rooms.RestoreRemoved(removed.Summary.Id))
            return false;
        var replaced = FindByRoot(removed.Summary.RootPath)?.Id;
        var snapshot = removed.Summary.ToSnapshot();
        AddRoom(snapshot);
        Activate(snapshot);
        if (replaced is { } id)
            Drop(Workspaces.Where(w => w.Id == id).ToList());
        return true;
    }

    /// <summary>
    /// ワークツリーへ「ブランチを切り替えるように」移る（§24.17.1）。そのワークツリーの部屋があれば
    /// タブ・キャレット・ツリーは前回の状態のまま、<b>画面のレイアウトだけ今の部屋から</b>持ってきて戻る
    /// （<see cref="WorktreeRoomSeed.CopyLayout"/>）。無ければ<b>今の部屋を写して</b>作ってから移る（<see cref="WorktreeRoomSeed"/>）。
    /// </summary>
    /// <param name="current">写し元＝今の部屋（呼び出し側が直前に最新の状態を捕まえておく）。</param>
    public void ActivateWorktree(
        WorktreeSwitchRequest request, WorkspaceSnapshot? current, Func<string, bool> exists)
    {
        TakeInOtherRooms();
        var fullPath = Path.GetFullPath(request.Target);
        if (FindByRoot(fullPath) is { } existing)
        {
            // 写すのは読み込んだ<b>後</b>の実体へ（未読込の索引の写しへ入れても、読み込みで差し替わって消える）。
            Activate(existing, current is { IsDetailsLoaded: true } && current.Id != existing.Id
                ? loaded => WorktreeRoomSeed.CopyLayout(current, loaded)
                : null);
            return;
        }
        if (current is not { IsDetailsLoaded: true })
        {
            ActivateFolder(fullPath);
            return;
        }

        var seed = WorktreeRoomSeed.Seed(current, request, exists);
        // 畳み先は本体のワークツリー。本体へ移るときは（ワークツリーの部屋から写したとしても）子にしない。
        seed.WorktreeOf = SamePath(fullPath, request.Main) ? null : Path.GetFullPath(request.Main);
        AddRoom(seed);
        _rooms.SaveDeferred(seed);
        Activate(seed);
    }

    /// <summary>ワークツリーを Loomo から消し終えたら、写して作ったその部屋も片付ける
    /// （開いている部屋そのものは消さない——Git ペインは「いま」のワークツリーを消させない）。</summary>
    public void RemoveWorktreeRoom(string worktreePath)
    {
        if (FindByRoot(Path.GetFullPath(worktreePath)) is not { WorktreeOf: not null } snapshot
            || snapshot.Id == _state.ActiveWorkspaceId
            || Workspaces.FirstOrDefault(w => w.Id == snapshot.Id) is not { } entry)
            return;
        Drop([entry]);
    }

    /// <summary>
    /// ワークツリーを動かして繋ぎ直した（§24.75）：旧い場所の部屋を新しい場所へ付け替える。中身（配置・タブ・ツリーの開き具合）は
    /// ワークツリーへ切り替えるときと同じ写し方（<see cref="WorktreeRoomSeed"/>）で新しい場所へ読み替え、名前・ピン・畳み先・最後に使った時刻は引き継ぐ。
    /// 旧い部屋は消す（そのままだとフォルダーが無いので、次の読み直しで外される）。開いている部屋そのものは動かさない。
    /// </summary>
    public bool MoveWorktreeRoom(string oldPath, string newPath, Func<string, bool> exists)
    {
        if (FindByRoot(Path.GetFullPath(oldPath)) is not { WorktreeOf: { } main } snapshot
            || snapshot.Id == _state.ActiveWorkspaceId
            || FindByRoot(Path.GetFullPath(newPath)) is not null
            || Workspaces.FirstOrDefault(w => w.Id == snapshot.Id) is not { } entry)
            return false;
        var full = snapshot.IsDetailsLoaded ? snapshot : _rooms.LoadWorkspace(snapshot.Id) ?? snapshot;
        var moved = WorktreeRoomSeed.Seed(full,
            new WorktreeSwitchRequest(newPath, oldPath, main, [oldPath, newPath, main]), exists);
        moved.WorktreeOf = main;
        moved.CustomName = snapshot.CustomName;
        moved.Pinned = snapshot.Pinned;
        moved.LastUsedUtc = snapshot.LastUsedUtc;
        AddRoom(moved, Math.Max(0, Workspaces.IndexOf(entry)));
        _rooms.Save(moved);
        Drop([entry]);   // 一覧の組み直しはここで 1 回
        return true;
    }

    /// <summary>
    /// フォルダーが消えたワークツリーの部屋を一覧から外す。Claude Code などはセッションを閉じると
    /// ワークツリーを自分で消すので、Loomo の外で消えたものはここで拾う。普通の部屋は「見つかりません」の
    /// 警告で残す（ワークツリーの部屋は写しなので戻す意味がない）。<b>本体のワークツリーが見えているときだけ</b>
    /// 外す——ドライブごと見えない（外付け・ネットワークが一時的に外れた）なら、消えたのではない。
    /// </summary>
    private void PruneVanishedWorktreeRooms()
        => Drop(Workspaces
            .Where(w => w.WorktreeOf is { } main && Directory.Exists(main)
                        && w.Id != _state.ActiveWorkspaceId
                        && !string.IsNullOrWhiteSpace(w.RootPath) && !Directory.Exists(w.RootPath))
            .ToList());

    /// <summary>そのフォルダーを根にする部屋を最後に開いた時刻（部屋が無ければ null）。ワークツリーの片付け（§24.55）用。</summary>
    public DateTime? LastUsedOfRoot(string path)
    {
        try
        {
            return FindByRoot(Path.GetFullPath(path)) is { LastUsedUtc: var used } && used != default ? used : null;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }

    private static bool SamePath(string a, string? b)
        => WorkspacePaths.IsWithin(a, b) && WorkspacePaths.IsWithin(b, a);

    private WorkspaceSnapshot? FindByRoot(string fullPath)
        => _state.Workspaces.FirstOrDefault(w => SamePath(w.RootPath, fullPath));

    private bool CanRemoveWorkspace(WorkspaceEntryViewModel? entry)
        => entry is not null;

    public void ActivateFolder(string path)
    {
        TakeInOtherRooms();   // 別の Loomo が同じフォルダーを載せていたら、それを開く（同じフォルダーの行を 2 つ作らない）
        var fullPath = Path.GetFullPath(path);
        var snapshot = _state.Workspaces.FirstOrDefault(w =>
            string.Equals(Path.GetFullPath(w.RootPath), fullPath, StringComparison.OrdinalIgnoreCase));

        if (snapshot is null)
        {
            snapshot = new WorkspaceSnapshot
            {
                RootPath = fullPath,
                Name = DisplayName(fullPath),
                LastUsedUtc = DateTime.UtcNow,
                // 新しい部屋の既定はドック（WorkspaceSessionCoordinator.DefaultDisplayMode）。
                Mode = WorkspaceSessionCoordinator.DefaultDisplayMode,
            };
            AddRoom(snapshot);
            _rooms.SaveDeferred(snapshot);
        }

        Activate(snapshot);
    }

    /// <summary>アクティブなワークスペースの現在の状態を書き戻す（ShellWindow の定期保存の受け口）。
    /// 一覧に無いものは<em>足さない</em>——取り除いたワークスペースを復活させないため。切替は
    /// 「出ていくワークスペースを捕まえてから」行うので、アクティブなものを一覧から削除すると、
    /// 削除の<em>後</em>にその捕獲＝この保存が届く。ここで足していたせいで workspaces.json と
    /// state.json が書き戻り、消したはずのワークスペースが次の起動で戻ってきていた。
    /// 新しいワークスペースは <see cref="ActivateFolder"/> が先に一覧へ載せるので、足す口はここには要らない。</summary>
    public void SaveSnapshot(WorkspaceSnapshot snapshot) => SaveSnapshot(snapshot, immediate: true);

    /// <param name="immediate">false なら、ディスクへの書き出しだけを書き出し専用スレッドへ回す
    /// （状態の組み立てと一覧の更新はこのスレッドのまま）。打鍵・タブ切替ごとの定期保存はこちら。</param>
    public void SaveSnapshot(WorkspaceSnapshot snapshot, bool immediate)
    {
        var index = _state.Workspaces.FindIndex(w => w.Id == snapshot.Id);
        if (index < 0)
            return;

        _state.Workspaces[index] = snapshot;
        if (immediate) _rooms.Save(snapshot);
        else _rooms.SaveDeferred(snapshot);
        Record(snapshot, immediate);
        RefreshEntries();
    }

    /// <summary>開いているワークスペースを書き、積んである書き込みも終わらせる。</summary>
    public void Persist()
    {
        if (ActiveWorkspace is { IsDetailsLoaded: true } active)
            SaveSnapshot(active);
        _rooms.Flush();
        _catalog.Flush();
    }

    /// <summary>一覧で「いま開いている」とする行を変える（箱の一覧：開くのは部屋なので、ここでは印だけ）。</summary>
    internal void SetShown(Guid? id)
    {
        if (id is { } shown && FindSnapshot(shown) is null)
            TakeInOtherRooms();
        if (_state.ActiveWorkspaceId == id)
            return;
        _state.ActiveWorkspaceId = id;
        RefreshEntries();
    }

    /// <summary>どのワークスペースも開いていない、と覚える（次に起こす部屋は何も開かずに始まる）。</summary>
    internal void ForgetActive()
    {
        _state.ActiveWorkspaceId = null;
        _catalog.Update(index => index.ActiveWorkspaceId = null);
        RefreshEntries();
    }

    /// <summary>積んである書き込みを終わらせる（このあと起こす部屋が読む）。</summary>
    internal void Flush()
    {
        _rooms.Flush();
        _catalog.Flush();
    }

    /// <summary>1 件の様子（場所・最終利用・フォルダー）を全体の一覧へ載せる。</summary>
    private void Record(WorkspaceSnapshot snapshot, bool immediate = true)
    {
        var summary = WorkspaceSummary.From(snapshot);
        if (immediate) _catalog.Update(index => index.Record(summary));
        else _catalog.UpdateDeferred(index => index.Record(summary));
    }

    /// <summary>新しいワークスペースを手元と全体の一覧に載せる。</summary>
    private void AddRoom(WorkspaceSnapshot snapshot, int at = 0)
    {
        _state.Workspaces.Add(snapshot);
        Workspaces.Insert(at, new WorkspaceEntryViewModel(snapshot));
        Record(snapshot, immediate: false);
        RemoveWorkspaceCommand.NotifyCanExecuteChanged();
    }

    /// <summary>別の Loomo が全体の一覧へ加えた変更（足した・外した・ピン留め・名前）を手元へ取り込む。
    /// この Loomo が開いているものは、よそで一覧から外されていても残す（次の保存で一覧へ戻る）。</summary>
    private void TakeInOtherRooms()
    {
        if (_catalog.Read() is not { } index)
            return;
        foreach (var summary in index.Workspaces)
        {
            if (FindSnapshot(summary.Id) is not { } mine)
            {
                var added = summary.ToSnapshot();
                _state.Workspaces.Add(added);
                if (!string.IsNullOrWhiteSpace(added.RootPath))
                    Workspaces.Add(new WorkspaceEntryViewModel(added));
                continue;
            }
            (mine.Pinned, mine.CustomName) = (summary.Pinned, summary.CustomName);
            if (mine.Id == _state.ActiveWorkspaceId)
                continue;
            if (summary.LastUsedUtc > mine.LastUsedUtc)
                mine.LastUsedUtc = summary.LastUsedUtc;
            if (!mine.IsDetailsLoaded)
                mine.CachedAdditionalFolders = summary.AdditionalFolders;
        }
        var alive = index.Workspaces.Select(w => w.Id).ToHashSet();
        var gone = _state.Workspaces.Where(w => !alive.Contains(w.Id) && w.Id != _state.ActiveWorkspaceId).Select(w => w.Id).ToList();
        foreach (var id in gone)
        {
            _state.Workspaces.RemoveAll(w => w.Id == id);
            if (Workspaces.FirstOrDefault(w => w.Id == id) is { } entry)
                Workspaces.Remove(entry);
        }
        RemoveWorkspaceCommand.NotifyCanExecuteChanged();
        RefreshEntries();
        foreach (var id in gone)
            WorkspaceRemoved?.Invoke(this, id);
    }

    /// <param name="adjust">読み込んだ実体を開く直前に手を入れる（ワークツリーの部屋へレイアウトを持ってくる等）。
    /// 今開いている部屋そのものなら呼ばない。</param>
    private void Activate(WorkspaceSnapshot snapshot, Action<WorkspaceSnapshot>? adjust = null)
    {
        if (_state.ActiveWorkspaceId == snapshot.Id)
        {
            snapshot.LastUsedUtc = DateTime.UtcNow;
            Record(snapshot);
            RefreshEntries();
            return;
        }
        if (OpenElsewhere?.Invoke(snapshot) == true)
            return;

        var loaded = _rooms.LoadWorkspace(snapshot.Id);
        if (loaded is not null && !ReferenceEquals(loaded, snapshot))
            snapshot = ReplaceWithLoaded(snapshot, loaded);

        if (adjust is not null)
        {
            adjust(snapshot);
            _rooms.SaveDeferred(snapshot);
        }
        ActivateLoaded(snapshot);
    }

    private WorkspaceSnapshot ReplaceWithLoaded(
        WorkspaceSnapshot indexSnapshot, WorkspaceSnapshot loaded)
    {
        // ピン留め・表示名は索引（workspaces.json）側が正。未読込のあいだに変更されていると
        // state.json は古いままなので、読み込んだ実体へ引き継いでから差し替える。
        loaded.Pinned = indexSnapshot.Pinned;
        loaded.CustomName = indexSnapshot.CustomName;
        var index = _state.Workspaces.FindIndex(w => w.Id == indexSnapshot.Id);
        if (index >= 0) _state.Workspaces[index] = loaded;
        return loaded;
    }

    private void ActivateLoaded(WorkspaceSnapshot snapshot)
    {
        if (_state.ActiveWorkspaceId == snapshot.Id)
        {
            snapshot.LastUsedUtc = DateTime.UtcNow;
            Record(snapshot);
            RefreshEntries();
            return;
        }

        snapshot.LastUsedUtc = DateTime.UtcNow;
        _state.ActiveWorkspaceId = snapshot.Id;
        // 一覧には「最後に開いたもの」（次の起動で開くワークスペース）も載る。中身は購読側（ShellWindow）が書く。
        var summary = WorkspaceSummary.From(snapshot);
        _catalog.UpdateDeferred(index =>
        {
            index.Record(summary);
            index.ActiveWorkspaceId = summary.Id;
        });
        RefreshEntries();
        WorkspaceActivated?.Invoke(this, snapshot);
    }

    private WorkspaceSnapshot? FindSnapshot(Guid id)
        => _state.Workspaces.FirstOrDefault(w => w.Id == id);

    private void RefreshEntries()
    {
        WorkspaceEntryViewModel? active = null;

        foreach (var entry in Workspaces)
        {
            var snapshot = FindSnapshot(entry.Id);
            if (snapshot is null)
                continue;

            entry.Name = string.IsNullOrWhiteSpace(snapshot.Name)
                ? DisplayName(snapshot.RootPath)
                : snapshot.Name;
            entry.CustomName = snapshot.CustomName;
            entry.IsPinned = snapshot.Pinned;
            entry.LastUsedUtc = snapshot.LastUsedUtc;
            entry.ApplyFolders(snapshot.FolderPaths);
            entry.IsActive = entry.Id == _state.ActiveWorkspaceId;
            if (entry.IsActive)
                active = entry;
        }

        ActiveEntry = active;
        if (SelectedWorkspace is null || !Workspaces.Contains(SelectedWorkspace))
            SelectedWorkspace = active;

        RebuildFiltered();
    }

    /// <summary>絞り込み・並べ替えの結果を <see cref="FilteredWorkspaces"/> へ反映する。
    /// 中身が同じなら触らない（開いたままのポップアップで選択やスクロールが飛ばないように）。</summary>
    private void RebuildFiltered()
    {
        var terms = Filter.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var matched = Workspaces
            .Where(w => terms.All(t =>
                w.Label.Contains(t, StringComparison.OrdinalIgnoreCase) ||
                w.RootPath.Contains(t, StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(w => w.IsPinned)
            .ThenByDescending(w => w.LastUsedUtc)
            .ToList();

        // ワークツリーの部屋は本体の部屋の直下へ畳む（§24.17.1）。本体が絞り込みで外れたら上の階層へ出す。
        // 親は「本体のワークツリーをルートに持つ部屋」。目印はパスなので、親の部屋が後から作られても畳める。
        var next = new List<WorkspaceEntryViewModel>(matched.Count);
        foreach (var top in matched.Where(w => w.WorktreeOf is not { } main
                                               || !matched.Any(p => p != w && SamePath(p.RootPath, main))))
        {
            top.IsNested = false;
            next.Add(top);
            foreach (var child in matched.Where(w => w != top && w.WorktreeOf is { } main
                                                     && SamePath(top.RootPath, main)))
            {
                child.IsNested = true;
                next.Add(child);
            }
        }
        // 親子が入れ子になった（本来作らない形の）保存でも、行を落とさない。
        foreach (var orphan in matched.Where(w => !next.Contains(w)))
        {
            orphan.IsNested = false;
            next.Add(orphan);
        }

        if (FilteredWorkspaces.SequenceEqual(next))
            return;

        FilteredWorkspaces.Clear();
        foreach (var entry in next)
            FilteredWorkspaces.Add(entry);

        // 絞り込んで選択が候補から外れたら、先頭へ寄せる（Enter がそのまま効くように）。
        if (SelectedWorkspace is null || !next.Contains(SelectedWorkspace))
            SelectedWorkspace = next.FirstOrDefault();
    }

    internal static string DisplayName(string path)
    {
        var trimmed = path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var name = Path.GetFileName(trimmed);
        return string.IsNullOrWhiteSpace(name) ? path : name;
    }

    /// <summary>最終利用の相対表記（「たった今」「3時間前」…、1か月以上前は日付）。</summary>
    internal static string RelativeTime(DateTime utc)
    {
        var span = DateTime.UtcNow - utc;
        if (span < TimeSpan.Zero)
            span = TimeSpan.Zero;
        if (span.TotalMinutes < 1) return "たった今";
        if (span.TotalHours < 1) return $"{(int)span.TotalMinutes}分前";
        if (span.TotalDays < 1) return $"{(int)span.TotalHours}時間前";
        if (span.TotalDays < 7) return $"{(int)span.TotalDays}日前";
        if (span.TotalDays < 30) return $"{(int)(span.TotalDays / 7)}週間前";
        return utc.ToLocalTime().ToString("yyyy/M/d");
    }
}
