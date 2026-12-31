using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using sk0ya.Loomo.Core.Files;

namespace sk0ya.Loomo.App.ViewModels;

public sealed partial class FolderTreeViewModel : FileOperationsViewModel
{
    private readonly FolderTreeQuery _query;
    /// <summary>リポジトリの印（§40.7）。null（テスト）なら印を出さない。</summary>
    private readonly GitRepositoryChips? _repositoryChips;
    private readonly GitService? _gitService;
    private IDisposable? _gitTracker;
    // ワークスペースフォルダーごとの表示状態（1つだけのときも1件持つ）。鍵は FolderTreeRootState.FolderPath。
    private Dictionary<string, FolderTreeRootState> _roots = new(StringComparer.OrdinalIgnoreCase);
    // ワークスペースの真のルート（ツール・ターミナルの基準。OpenFolder で確定し、表示切替では変えない）。
    private string? _workspaceRoot;

    /// <summary>プライマリフォルダーの状態。まだ何も開いていなければ null。</summary>
    private FolderTreeRootState? Primary => _workspaceRoot is not null ? _roots.GetValueOrDefault(_workspaceRoot) : null;

    // LoadRoot 内の _workspace.OpenFolder 呼び出しで発火する FoldersChanged を、LoadRoot 自身の
    // 初期化ロジックと二重処理しないよう抑止するフラグ（OpenFolder は LoadRoot からしか呼ばれない）。
    private bool _suppressFoldersChangedReaction;

    /// <summary>テスト用：進行中の git 状態読込＋ツリー反映が完了するまで待つ
    /// （この完了で <see cref="Nodes"/> が投入済みになる）。</summary>
    internal async Task WhenTreeLoadedAsync()
    {
        // 途中で監視が鳴ると、待っていた読み込みは取り消されて次が始まる。最後の読み込みが済むまで待つ。
        Task[] waited;
        do
        {
            waited = CurrentLoads();
            await Task.WhenAll(waited);
        }
        while (!waited.SequenceEqual(CurrentLoads()));

        Task[] CurrentLoads() => _roots.Values.Select(s => s.LoadTask).ToArray();
    }

    /// <summary>テスト用：フォルダーの監視が鳴ったときと同じ読み直しを始める。</summary>
    internal void RefreshFolderForTest(string folder) => RefreshRoot(_roots[folder]);

    /// <summary>複数フォルダーワークスペースか（true のとき <see cref="Nodes"/> はフォルダーごとの
    /// 見出しノードの並びになり、ルート切替 ComboBox は隠れる——ピン切替は見出しの右クリックに移る）。</summary>
    public bool IsMultiRootWorkspace => _roots.Count > 1;

    [ObservableProperty]
    private string _rootLabel = "(フォルダ未選択)";

    [ObservableProperty]
    private bool _hideIgnoredFiles = true;

    [ObservableProperty]
    private bool _showChangedOnly;

    [ObservableProperty]
    private string _filterStatus = "";

    [ObservableProperty]
    private bool _hasVisibleNodes;

    [ObservableProperty]
    private string _emptyMessage = "";

    /// <summary>フォルダーがまだ一つも開かれていない（空の表示に「フォルダーを開く…」を出す）。
    /// 既定は false——起動直後は部屋の復元中でフォルダーがまだ入っていないだけのことがあり、そこで「開かれていません」と
    /// 出すと嘘になる。部屋が一つも無い起動だけ <see cref="ShowNoFolder"/> で立てる。</summary>
    [ObservableProperty]
    private bool _needsFolder;

    private const string NoFolderMessage = "フォルダーが開かれていません。";

    /// <summary>空の表示の「フォルダーを開く…」が押された。開き方（ダイアログ・ワークスペースにする）は受け手が決める。</summary>
    public event EventHandler? OpenFolderRequested;

    [RelayCommand]
    private void RequestOpenFolder() => OpenFolderRequested?.Invoke(this, EventArgs.Empty);

    /// <summary>部屋が一つも無い（＝本当にフォルダーが無い）ことを空の表示に出す。フォルダーを読み込めば消える。</summary>
    public void ShowNoFolder()
    {
        if (_roots.Count > 0)
            return;
        HasVisibleNodes = false;
        NeedsFolder = true;
        EmptyMessage = NoFolderMessage;
    }

    public ObservableCollection<FileNodeViewModel> Nodes { get; } = new();

    /// <summary>ルート切替 ComboBox の候補。先頭がワークスペースルート、以降がピン留めフォルダ。</summary>
    public ObservableCollection<FolderRootOption> RootOptions => Primary?.RootOptions ?? [];

    /// <summary>ComboBox の選択（フォルダーが1つのときだけ使う）。候補の作り直しで一時的に null が来たときは何もしない。</summary>
    public FolderRootOption? SelectedRootOption
    {
        get => Primary?.SelectedRootOption;
        set
        {
            if (value is null || IsMultiRootWorkspace || Primary is not { } primary
                || ReferenceEquals(value, primary.SelectedRootOption))
                return;
            Show(primary, value);
            RootStateChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    // ピン留めの追加/解除・表示ルートの切替があったとき。ShellWindow が購読して
    // ワークスペーススナップショットへ保存する。
    public event EventHandler? RootStateChanged;

    // ファイルの単クリックでのプレビュー表示要求。ShellWindow がプレビュータブ
    // （編集するまで確定せず、次のクリックで中身が差し替わる）で開く。
    public event EventHandler<string>? FilePreviewRequested;

    // 「ファイル一覧で表示」要求（§26.10）。ツリー＝階層の把握、一覧＝集合の処理なので、
    // 見つけた場所をそのまま一覧側へ渡せるようにする。フォルダーはそこを開き、ファイルは
    // 親フォルダーを開いてその行を選ぶ。
    public event EventHandler<string>? RevealInFilesPaneRequested;

    // 表示ルートが変わったとき（フォルダを開いた・ピンルートへ切替えた）。ShellWindow が購読して
    // 検索の画面の既定の開始フォルダーへ反映する。
    public event EventHandler<string>? CurrentRootChanged;

    /// <summary>Git状態の読込完了を、FolderTree以外の表示（FilesPane等）へ中継する。</summary>
    public event EventHandler? GitStatusChanged;

    /// <summary>ツリーに現在表示している（ピン留めで切替わり得る）ルート。検索の既定フォルダーに使う。</summary>
    public string? CurrentRoot => Primary?.DisplayedPath;

    // FolderTree の「現在のファイルを選択」ボタン／ショートカット。ShellWindow が購読し、
    // エディタでアクティブなファイルをツリーで展開・選択する（同期）。
    public event EventHandler? RevealCurrentFileRequested;

    // 作られた UI スレッド。背景からの知らせはここへ渡す（UiDispatch.Post の owner）。
    private readonly System.Windows.Threading.Dispatcher? _owner = UiDispatch.CurrentOwner();

    public FolderTreeViewModel(IWorkspaceService workspace,
        FolderTreeCommandHandler fileCommands, FolderTreeQuery query,
        IShellFileOperations? shellOperations = null,
        IQuickAccessService? quickAccess = null,
        GitService? gitService = null,
        LoomoSettings? settings = null,
        SettingsStore? settingsStore = null,
        GitRepositoryChips? repositoryChips = null)
        : base(workspace, fileCommands, shellOperations, quickAccess)
    {
        _repositoryChips = repositoryChips;
        _settings = settings;
        _settingsStore = settingsStore;
        _query = query;
        _gitService = gitService;
        if (_gitService is not null)
        {
            // Git パネルの対象の切替（ActiveRootChanged）では読み直さない——ツリーは全リポジトリを自分の表示ルートで
            // 見ていて、パネルが何を見ているかに依らない（§40.6）。
            _gitService.RepositoryChanged += OnGitRepositoryChanged;
        }
        // ターミナルでのコミット・チェックアウト・fetch は作業ツリーのファイルを変えないことがあるので、
        // git ディレクトリの変化（§40.6）でも読み直す。
        // 同じ知らせで GitService にも見比べさせる：エディタの変更の印や Git・差分の画面は、そちらの通知で追いつく（§40.6.2）。
        _query.GitRepositoryChanged += (_, _) =>
        {
            OnGitRepositoryChanged(this, EventArgs.Empty);
            _gitService?.CheckForChanges();
        };
        _workspace.FoldersChanged += OnWorkspaceFoldersChanged;
        // アプリと同じ寿命の ViewModel なので購読は解除しない。
        FileIcons.PaletteChanged += (_, _) => RefreshIcons();
    }

    // AddFolder/RemoveFolder（および RemoveFolder で単一フォルダーへ戻った場合）に反応する。
    // LoadRoot 内の OpenFolder 起因の発火は _suppressFoldersChangedReaction で無視する
    // （LoadRoot 自身が初期化を完結させるため、ここで二重に走らせない）。
    private void OnWorkspaceFoldersChanged(object? sender, EventArgs e)
    {
        if (_suppressFoldersChangedReaction || _workspaceRoot is null)
            return;
        ReconcileRootStates();
        // RestoreAdditionalFolders は AddFolder 呼び出し中 _suppressFoldersChangedReaction を立てて
        // ここを素通りさせる（復元中の保存イベント多重発火を避ける）。ここに来るのは実行時の
        // 追加・削除（ボタン／「ワークスペースから削除」）だけなので、常に保存イベントを出してよい。
        RootStateChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// ワークスペースルートを確定（ツールのパス制限・ターミナルの基準はこのルート）し、
    /// ピン留め候補を復元してツリーを表示する。treeRootPath が候補にあればそれを表示ルートにする。
    /// </summary>
    public void LoadRoot(string path, IReadOnlyList<string>? pinnedFolders = null, string? treeRootPath = null)
    {
        _suppressFoldersChangedReaction = true;
        try { _workspace.OpenFolder(path); }
        finally { _suppressFoldersChangedReaction = false; }
        _workspaceRoot = Path.GetFullPath(path);
        EnsureGitBackgroundTracking();

        foreach (var state in _roots.Values)
            state.Dispose();
        var root = new FolderTreeRootState(_workspaceRoot, pinnedFolders);
        SetRoots(new(StringComparer.OrdinalIgnoreCase) { [_workspaceRoot] = root });

        FolderRootOption? option = root.SelectedRootOption;
        // 保存データの不正パス・もう無い候補は無視してルートへ戻す。
        if (treeRootPath is not null && FolderTreeShellNamespaces.TryNormalize(treeRootPath, _workspaceRoot, out var saved))
        {
            option = root.FindOption(saved) ?? option;
            // 既知の入口ではないライブラリ内の仮想子項目も TreeRootPath として復元する（候補には無い）。
            if (FolderTreeShellNamespaces.IsShellPath(saved) && _query.DirectoryExists(saved))
                (option, root.DisplayedPath) = (null, saved);
        }
        Show(root, option);
    }

    private void SetRoots(Dictionary<string, FolderTreeRootState> roots)
    {
        _roots = roots;
        foreach (var name in new[] { nameof(IsMultiRootWorkspace), nameof(RootOptions), nameof(SelectedRootOption) })
            OnPropertyChanged(name);
    }

    /// <summary>ツリー自身はフォルダーと .git の監視で追いつくので、頼むのは長い間隔の安全網だけ。
    /// 短い間隔の確認は、Git・差分の画面が出ている間だけ各画面が頼む（§40.6.2）。</summary>
    private void EnsureGitBackgroundTracking()
    {
        if (_gitTracker is null && _gitService is not null)
            _gitTracker = _gitService.TrackChangesInBackground();
    }

    private void OnGitRepositoryChanged(object? sender, EventArgs e)
        => UiDispatch.Post(_owner, RefreshWorkspace);

    /// <summary>スナップショット保存用のピン一覧（フルパス）。プライマリフォルダーぶん
    /// （プライマリ以外は <see cref="CaptureAdditionalFolders"/> 側）。</summary>
    public IReadOnlyList<string> PinnedFolders => Primary?.Pins.ToList() ?? [];

    /// <summary>表示中ルートがワークスペースルートと異なるときだけそのパス（保存用）。</summary>
    public string? TreeRootOverride => Primary?.DisplayOverride;

    [RelayCommand]
    private void Refresh() => RefreshWorkspace();

    [RelayCommand]
    private void RevealCurrentFile() => RevealCurrentFileRequested?.Invoke(this, EventArgs.Empty);

    partial void OnHideIgnoredFilesChanged(bool value) => RefreshWorkspace();

    partial void OnShowChangedOnlyChanged(bool value) => RefreshWorkspace();

    private void RefreshWorkspace()
    {
        foreach (var state in _roots.Values)
            RefreshRoot(state);
    }

    // ファイル監視からの再描画で Nodes を丸ごと作り直すと、既存の TreeViewItem コンテナが
    // 破棄され、選択・展開状態とキーボードフォーカスが毎回失われる（監視は bin/obj/.git 等の
    // 更新で頻発するため、展開してもすぐ畳まれフォーカスも外れて見える）。そこで Clear せず、
    // FullPath をキーに既存インスタンスを再利用しながら、増減・並びの差分だけを反映する。
    // 内容が変わらなければコレクションは無変更＝コンテナもフォーカスも維持される。
    // マルチルートの見出しリスト（Nodes = フォルダーごとの見出し）も同じ diff/reuse ロジックで
    // 反映できるよう、実体は「desired（比較したい内容）を直接受け取る」 ReconcileChildrenCore
    // へ切り出してある。単一フォルダー時の呼び出し元はこのラッパーで挙動が変わらない。
    private void ReconcileChildren(ObservableCollection<FileNodeViewModel> target, string path, string rootKey)
        => ReconcileChildrenCore(target, EnumerateChildren(path, rootKey).ToList());

    private void ReconcileChildrenCore(ObservableCollection<FileNodeViewModel> target, List<FileNodeViewModel> desired)
    {
        var desiredPaths = new HashSet<string>(
            desired.Select(d => d.FullPath), StringComparer.OrdinalIgnoreCase);

        // 1. 消えた項目を除去する。
        for (var i = target.Count - 1; i >= 0; i--)
            if (!desiredPaths.Contains(target[i].FullPath))
                target.RemoveAt(i);

        // 2. desired の順に並べ替えつつ、既存インスタンスは再利用（新規だけ挿入）。
        for (var i = 0; i < desired.Count; i++)
        {
            var want = desired[i];
            var existingIndex = IndexOfPath(target, want.FullPath);
            if (existingIndex < 0)
            {
                target.Insert(i, want);
                continue;
            }

            var keep = target[existingIndex];
            if (existingIndex != i)
                target.Move(existingIndex, i);

            // 展開済みディレクトリは中身も差分更新する。畳まれている枝は表示されていないので
            // 走査せず、遅延読込状態へ戻して次に開いたとき最新を読み直させる。
            if (keep.IsDirectory)
            {
                if (keep.IsExpanded)
                    ReconcileChildren(keep.Children, keep.FullPath, keep.RootKey);
                else
                    keep.ResetToLazy();
            }
            else if (!ReferenceEquals(keep, want))
            {
                // まとめ表示の子ファイルも同じ差分更新で反映する（子の選択・親の開閉を監視更新で失わない）。
                // 子が居なくなった親は、次に子が増えたとき勝手に開いて見えないよう畳んでおく。
                ReconcileChildrenCore(keep.Children, want.Children.ToList());
                if (!keep.HasNestedChildren && keep.IsExpanded)
                    keep.IsExpanded = false;
            }

            // 再利用するインスタンスは git 状態が古い可能性があるのでマークを更新する
            // （まとめ表示の親は子の反映後に、子の状態を集約して決める）。
            keep.RefreshGitStatus();
        }
    }

    private static int IndexOfPath(ObservableCollection<FileNodeViewModel> nodes, string fullPath)
    {
        for (var i = 0; i < nodes.Count; i++)
            if (string.Equals(nodes[i].FullPath, fullPath, StringComparison.OrdinalIgnoreCase))
                return i;
        return -1;
    }

    // 読み直しの反映のあいだだけ置く、裏で読み終えた中身（UI スレッドだけが触る）。
    private FolderTreeSnapshot? _reflecting;

    /// <summary>表示ルートと、その下で開いているフォルダー（反映で一覧を読み直すもの）。</summary>
    private static List<string> ExpandedFolders(string root, IEnumerable<FileNodeViewModel> nodes)
    {
        var folders = new List<string> { root };
        var stack = new Stack<FileNodeViewModel>(nodes);
        while (stack.Count > 0)
        {
            var node = stack.Pop();
            if (!node.IsDirectory || !node.IsExpanded || !WorkspacePaths.IsWithin(root, node.FullPath)) continue;
            folders.Add(node.FullPath);
            foreach (var child in node.Children)
                stack.Push(child);
        }
        return folders;
    }

    private IEnumerable<FileNodeViewModel> EnumerateChildren(string path, string rootKey)
    {
        var state = GitStateFor(rootKey);
        // 読み直しの反映中は、裏で読んでおいた一覧と無視対象を使う（その後に開かれたフォルダーだけ、ここで読む）。
        var prepared = _reflecting;
        FolderTreeEntries? listed = null;
        prepared?.Folders.TryGetValue(path, out listed);
        var entries = listed ?? _query.EnumerateChildren(path);
        var directories = entries.Directories;
        var files = entries.Files;
        var isShell = FolderTreeShellNamespaces.IsShellPath(path);
        // 「変更のみ表示」では変更ファイル集合だけを通すため、ignore 判定は不要
        // （git が変更として報告するパスは ignore 対象になり得ない）。これにより、
        // 変更フォルダを再帰的に自動展開する際にディレクトリ階層ごとに
        // `git check-ignore` を同期起動して UI を固める問題を避ける。
        // 無視対象を隠す場合だけでなく、表示する場合も同じ一括照会の結果を
        // ノードの「I」バッジへ使う。ShowChangedOnly では Git が返した変更集合だけを
        // 通すため check-ignore を省き、変更ノードを無視扱いにしない。
        IReadOnlySet<string> ignoredPaths = ShowChangedOnly || !state.IsGitRepository
            ? new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            : listed is not null && prepared!.Ignored is { } known
                ? known
                : state.GetIgnoredPaths(directories.Concat(files));

        var visibleDirectories = directories
            .OrderBy(d => FolderTreeShellNamespaces.Name(d), StringComparer.OrdinalIgnoreCase)
            .Where(d => isShell || ShouldShow(d, isDirectory: true, ignoredPaths, state))
            .Select(d =>
            {
                var node = new FileNodeViewModel(d, true, this, rootKey, isShellItem: isShell);
                // 「変更のみ表示」では変更ファイルがフォルダの奥に埋もれて見えなくなるため、
                // 該当フォルダを自動展開して中の追加/変更ファイルをそのまま見せる。
                // （展開すると子も同じ経路でフィルタ＆自動展開され、末端まで再帰的に開く）
                if (ShowChangedOnly) node.IsExpanded = true;
                return node;
            });

        var visibleFiles = files
            .OrderBy(f => FolderTreeShellNamespaces.Name(f), StringComparer.OrdinalIgnoreCase)
            .Where(f => isShell || ShouldShow(f, isDirectory: false, ignoredPaths, state))
            .Select(f => new FileNodeViewModel(f, false, this, rootKey, isShellItem: isShell));

        // 関連ファイルのまとめ表示は、絞り込み（ignore 非表示・変更のみ）を通った後のファイルだけで決める
        // ——「変更のみ」で親が隠れたら、変更のある子はそのまま表に出る。Shell 名前空間は対象外。
        var fileNodes = isShell ? visibleFiles : NestFiles(visibleFiles.ToList());

        foreach (var node in visibleDirectories.Concat(fileNodes))
            yield return node;
    }

    /// <summary>同じフォルダーのファイルノードを、まとめ表示のルール（<see cref="FileNesting"/>）に従って
    /// 親ファイルの <see cref="FileNodeViewModel.Children"/> へ入れ、表に残るノードだけを返す。</summary>
    private IEnumerable<FileNodeViewModel> NestFiles(List<FileNodeViewModel> files)
    {
        var nesting = CurrentFileNesting();
        if (nesting.IsEmpty || files.Count < 2)
            return files;

        var childToParent = nesting.Resolve(files.Select(f => f.Name));
        if (childToParent.Count == 0)
            return files;

        var byName = files.ToDictionary(f => f.Name, StringComparer.OrdinalIgnoreCase);
        var topLevel = new List<FileNodeViewModel>(files.Count - childToParent.Count);
        foreach (var file in files)
        {
            if (childToParent.TryGetValue(file.Name, out var parentName)
                && byName.TryGetValue(parentName, out var parent))
                parent.Children.Add(file);   // files は名前順なので子も名前順に並ぶ
            else
                topLevel.Add(file);
        }
        foreach (var parent in topLevel)
            if (parent.HasNestedChildren)
                parent.RefreshGitStatus();   // 子の変更を親の印へ集約する
        return topLevel;
    }

    public IEnumerable<FileNodeViewModel> Children(string dirPath, string rootKey) => EnumerateChildren(dirPath, rootKey);

    private bool ShouldShow(string path, bool isDirectory, IReadOnlySet<string> ignoredPaths, GitTreeState state)
    {
        if (FolderTreeShellNamespaces.IsShellPath(path))
            return true;
        var fullPath = Path.GetFullPath(path);

        if (HideIgnoredFiles && ignoredPaths.Contains(fullPath))
            return false;

        if (!ShowChangedOnly)
            return true;

        return isDirectory
            ? state.ChangedDirectories.Contains(fullPath)
            : state.ChangedFiles.Contains(fullPath);
    }

    /// <summary>rootKey に対応する Git 状態を返す（未読込・該当なしは空状態）。</summary>
    private GitTreeState GitStateFor(string rootKey)
        => _roots.TryGetValue(rootKey, out var state) ? state.GitState : GitTreeState.Empty;

    /// <summary>ツリーの行に出す問題の数の索引（§24.33）。新しく作るノードもこれを引く。</summary>
    internal ProblemFileCounts ProblemCounts { get; private set; } = ProblemFileCounts.Empty;

    /// <summary>問題の数が変わったとき、いま作られているノード（読み込み済みの枝）の印を差し替える。
    /// 畳んだ枝の中は作られていなければ歩かない——開いたときにノードの生成で引く。</summary>
    public void ApplyProblemCounts(ProblemFileCounts counts)
    {
        if (counts.SameAs(ProblemCounts)) return;
        ProblemCounts = counts;
        foreach (var node in Walk(Nodes))
            if (node.FullPath.Length > 0)   // 遅延読込のダミーは飛ばす
                node.ProblemMark = node.IsShellItem ? null : counts.For(node.FullPath);
    }

    // ツリー上のノードに付ける差分マークの種別。フォルダは配下に変更を含むなら DirectoryChanged。
    internal GitChangeKind GitStatusFor(string fullPath, bool isDirectory, string rootKey)
        => FolderTreeShellNamespaces.IsShellPath(fullPath)
            ? GitChangeKind.None
            : GitStateFor(rootKey).GetStatus(fullPath, isDirectory);

    /// <summary>
    /// 行に添えるリポジトリの印（§40.8.1）。<paramref name="fullPath"/> がその表示ルートにかかるリポジトリの根なら
    /// その印、見出し行（<paramref name="isHeader"/>）ならそのフォルダーを含むリポジトリの印。どちらでもなければ null。
    /// 表示ルートの読み込み済みの状態（<see cref="GitTreeState.Repositories"/>）だけを見る——一覧を UI スレッドで
    /// 作らせない。
    /// </summary>
    internal RepositoryChipViewModel? RepositoryChipFor(string fullPath, string rootKey, bool isHeader)
    {
        if (_repositoryChips is null || FolderTreeShellNamespaces.IsShellPath(fullPath))
            return null;
        var normalized = WorkspacePaths.Normalize(fullPath);
        return GitStateFor(rootKey).Repositories // 深い順
            .FirstOrDefault(r => string.Equals(r.Root, normalized, StringComparison.OrdinalIgnoreCase)
                || (isHeader && WorkspacePaths.IsWithin(r.Root, normalized))) is { } repository
            ? _repositoryChips.For(repository.Root) : null;
    }

    /// <summary>単一フォルダー時、表示ルートを含むリポジトリの印（ツリーの上の行に出す・§40.8.1）。</summary>
    [ObservableProperty] private RepositoryChipViewModel? _rootRepository;


    /// <summary>ワークスペースのどこかが Git リポジトリ配下か。ノードに紐付かない汎用のゲート
    /// （エディタの右クリックメニューの Git 系項目出し分け等）に使う。</summary>
    internal bool IsGitRepository => _roots.Values.Any(s => s.GitState.IsGitRepository);

    // ===== ワークスペースフォルダーの増減 =====

    /// <summary>workspace.Folders の変化（追加・削除）に、既存フォルダーの状態（Git・監視・ピン・表示中の
    /// サブフォルダー）を保ったまま追従する。</summary>
    private void ReconcileRootStates()
    {
        if (_workspace.Folders.Count == 0)
            return;
        var next = _workspace.Folders.ToDictionary(folder => folder,
            folder => _roots.GetValueOrDefault(folder) ?? new FolderTreeRootState(folder), StringComparer.OrdinalIgnoreCase);
        foreach (var gone in _roots.Values.Except(next.Values))
            gone.Dispose();
        _workspaceRoot = _workspace.Folders[0];
        SetRoots(next);

        if (!IsMultiRootWorkspace)
        {
            Primary!.HeaderNode = null;
            ShowSingle(Primary);
            return;
        }
        foreach (var state in next.Values.Where(s => s.SelectedRootOption is null)) // 見出しは仮想フォルダーを映せない
            (state.SelectedRootOption, state.DisplayedPath) = (state.RootOptions[0], state.FolderPath);
        RebuildMultiRootNodes();
    }

    /// <summary>Nodes をフォルダーごとの見出しノードの並びへ再構成する（diff/reuse なので既存フォルダー
    /// の展開・フォーカス状態は保たれる）。その後、フォルダーごとに Git 状態の読込・監視を開始する。</summary>
    private void RebuildMultiRootNodes()
    {
        ReconcileChildrenCore(Nodes, _workspace.Folders.Select(folder => _roots[folder])
            .Select(state => new FileNodeViewModel(state.DisplayedPath, true, this, state.FolderPath,
                isWorkspaceFolderRoot: true,
                rootSwitchOptions: state.RootOptions,
                selectedRootSwitchOption: state.SelectedRootOption)).ToList());

        // diff/reuse で Nodes に入った実インスタンス（新規 or 再利用）を state.HeaderNode として記録する。
        foreach (var node in Nodes)
            if (_roots.TryGetValue(node.RootKey, out var state))
                state.HeaderNode = node;

        ShowEmptyMessage("");
        FilterStatus = DescribeFilter(GitTreeState.Empty);
        RefreshWorkspace();
    }

    // ピン先が消えている間は、作成を検知できる最寄りの既存親（ただしワークスペース内）を監視する。
    private static string ExistingWatchPath(string path, string? workspaceRoot)
    {
        if (FolderTreeShellNamespaces.IsShellPath(path))
            return path;
        var candidate = Path.GetFullPath(path);
        var boundary = workspaceRoot is null ? null : Path.GetFullPath(workspaceRoot);
        while (!Directory.Exists(candidate)
               && boundary is not null
               && !PathsEqual(candidate, boundary))
        {
            var parent = Directory.GetParent(candidate)?.FullName;
            if (parent is null)
                break;
            candidate = parent;
        }
        return candidate;
    }
}
