using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using Microsoft.VisualBasic.FileIO;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.Core.Abstractions;
using sk0ya.Loomo.Core.Files;
using sk0ya.Loomo.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace sk0ya.Loomo.App.ViewModels;

public sealed partial class FolderTreeViewModel : ObservableObject
{
    private readonly IWorkspaceService _workspace;
    private readonly FolderTreeCommandHandler _fileCommands;
    private readonly FolderTreeQuery _query;
    /// <summary>リポジトリの印（§40.7）。null（テスト）なら印を出さない。</summary>
    private readonly GitRepositoryChips? _repositoryChips;
    private readonly IShellFileOperations _shellOperations;
    private readonly IQuickAccessService _quickAccess;
    private readonly GitService? _gitService;
    private IDisposable? _gitTracker;
    private GitTreeState _gitState = GitTreeState.Empty;
    // ワークスペースの真のルート（ツール・ターミナルの基準。OpenFolder で確定し、表示切替では変えない）。
    private string? _workspaceRoot;
    // ツリーに表示中のルート。ピン留めフォルダへの切替で _workspaceRoot 配下のフォルダになり得る。
    private string? _currentRoot;
    // ピン留めフォルダ（正規化済みフルパス）。変更時はインスタンスごと差し替える
    // （enumeration 中の変更による例外を避ける）。
    private HashSet<string> _pinnedPaths = new(StringComparer.OrdinalIgnoreCase);
    // LoadRoot / ピン解除での選択肢再構築中に、ComboBox からの選択変更（SelectedRootOption）で
    // 表示切替・保存イベントが多重発火しないよう抑止するフラグ。
    private bool _suppressRootSelection;
    // ファイル監視（デバウンス・UIスレッドへのディスパッチ込み）。実体は DebouncedFolderWatcher。
    private DebouncedFolderWatcher? _watcher;
    // 進行中の git 状態読込（バックグラウンドの git プロセス起動）を、後続のルート切替・更新で
    // 打ち切るためのトークン。ワークスペース切替が git の同期起動で固まらないようにする。
    private CancellationTokenSource? _gitLoadCts;
    // 直近の git 状態読込タスク（読込→ツリー反映まで）。テストが反映完了を待つための継ぎ目。
    private Task _gitLoadTask = Task.CompletedTask;

    // マルチルート（複数ワークスペースフォルダー）時のフォルダーごとの表示状態。空＝単一フォルダー
    // （既存の _workspaceRoot/_currentRoot/_pinnedPaths/RootOptions/_gitState/_watcher 経路をそのまま使う）。
    private Dictionary<string, FolderTreeRootState> _multiRootStates = new(StringComparer.OrdinalIgnoreCase);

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

        Task[] CurrentLoads() => _multiRootStates.Count > 0
            ? _multiRootStates.Values.Select(s => s.GitLoadTask).ToArray()
            : [_gitLoadTask];
    }

    /// <summary>テスト用：フォルダーの監視が鳴ったときと同じ読み直しを始める。</summary>
    internal void RefreshFolderForTest(string folder) => RefreshRootState(_multiRootStates[folder]);

    /// <summary>複数フォルダーワークスペースか（true のとき <see cref="Nodes"/> はフォルダーごとの
    /// 見出しノードの並びになり、ルート切替 ComboBox は隠れる——ピン切替は見出しの右クリックに移る）。</summary>
    public bool IsMultiRootWorkspace => _multiRootStates.Count > 0;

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
        if (_currentRoot is not null || _multiRootStates.Count > 0)
            return;
        HasVisibleNodes = false;
        NeedsFolder = true;
        EmptyMessage = NoFolderMessage;
    }

    public ObservableCollection<FileNodeViewModel> Nodes { get; } = new();

    // ルート切替 ComboBox の候補。先頭がワークスペースルート、以降がピン留めフォルダ。
    public ObservableCollection<FolderRootOption> RootOptions { get; } = new();

    [ObservableProperty]
    private FolderRootOption? _selectedRootOption;

    // ピン留めの追加/解除・表示ルートの切替があったとき。ShellWindow が購読して
    // ワークスペーススナップショットへ保存する。
    public event EventHandler? RootStateChanged;

    public event EventHandler<string>? FileActivated;

    // ファイル／フォルダのリネーム後（旧フルパス → 新フルパス）。ShellWindow が購読し、開いている
    // エディタタブのパス・タブ名を新パスへ追従させる。フォルダのリネームでは配下のファイルも対象。
    public event EventHandler<EntryRenamedEventArgs>? EntryRenamed;

    // ファイル／フォルダの削除後（ゴミ箱送り）。ShellWindow が購読し、該当（フォルダなら配下）の
    // エディタタブを閉じる。
    public event EventHandler<string>? EntryDeleted;

    // ファイルの単クリックでのプレビュー表示要求。ShellWindow がプレビュータブ
    // （編集するまで確定せず、次のクリックで中身が差し替わる）で開く。
    public event EventHandler<string>? FilePreviewRequested;

    // FolderTree の HTML をアプリ内ブラウザで開く要求。View（コンテキストメニュー）から発火し、
    // ShellWindow がブラウザペインに新規タブを開いて file:// URL をナビゲートする。
    public event EventHandler<string>? OpenInBrowserRequested;

    // FolderTree の項目を可視ターミナルへ「セット」する要求。View（コンテキストメニュー）から発火し、
    // ShellWindow が処理する：フォルダはそのフォルダへ cd、ファイルはパスをプロンプトへ入力（未実行）。
    public event EventHandler<TerminalSetRequest>? SetInTerminalRequested;

    // FolderTree の「Diff へ送る」要求（ファイルのみ）。View（コンテキストメニュー）から発火し、
    // ShellWindow が中身を読んで Diff ペインのアドホック比較として表示する。
    public event EventHandler<FileCompareRequest>? CompareRequested;

    // FolderTree の「このフォルダーで検索」要求（フォルダのみ）。View（コンテキストメニュー）から発火し、
    // ShellWindow が検索パネルを開いて、そのフォルダを検索の開始フォルダーに設定する。
    public event EventHandler<string>? SearchInFolderRequested;

    // 「ファイル一覧で表示」要求（§26.10）。ツリー＝階層の把握、一覧＝集合の処理なので、
    // 見つけた場所をそのまま一覧側へ渡せるようにする。フォルダーはそこを開き、ファイルは
    // 親フォルダーを開いてその行を選ぶ。
    public event EventHandler<string>? RevealInFilesPaneRequested;

    /// <summary>「ペインへ送る ▸ Viewer」（§44.2）。パスを Viewer ペインで開く（見せ方は Viewer が決める）。</summary>
    public event EventHandler<string>? OpenInViewerRequested;

    // 表示ルートが変わったとき（フォルダを開いた・ピンルートへ切替えた）。ShellWindow が購読して
    // 検索パネルの既定の開始フォルダーへ反映する。
    public event EventHandler<string>? CurrentRootChanged;

    /// <summary>Git状態の読込完了を、FolderTree以外の表示（FilesPane等）へ中継する。</summary>
    public event EventHandler? GitStatusChanged;

    /// <summary>ツリーに現在表示している（ピン留めで切替わり得る）ルート。検索の既定フォルダーに使う。</summary>
    public string? CurrentRoot => _currentRoot;

    // FolderTree の「Git」>「Git Blame」要求（ファイルのみ）。View（コンテキストメニュー）から発火し、
    // ShellWindow がエディタペインでファイルを開いて VimEditorControl のネイティブ Git Blame を
    // トリガーする。引数はファイルのフルパス。
    public event EventHandler<string>? GitBlameRequested;

    // FolderTree の「Git」>「履歴を表示」要求（ファイル・フォルダ両方）。View（コンテキストメニュー）から
    // 発火し、ShellWindow が Git ペインを前面に出して、そのパスの履歴（git log -- path）に絞る。
    // 引数は対象のフルパス。
    public event EventHandler<string>? GitHistoryRequested;

    // FolderTree の「現在のファイルを選択」ボタン／ショートカット。ShellWindow が購読し、
    // エディタでアクティブなファイルをツリーで展開・選択する（同期）。
    public event EventHandler? RevealCurrentFileRequested;

    /// <summary>FolderTree のプロパティ表示で使う、DI 管理の読み取りサービス。</summary>

    /// <summary>FolderTree の「既定のアプリ／アプリを選ぶ」で使う Shell アダプター。</summary>
    public IShellFileOperations ShellOperations => _shellOperations;

    /// <summary>Windows Explorer のクイックアクセス／ホームの実状態を操作するアダプター。
    /// WorkspaceStateStore には複製せず、Explorer を正本として扱う。</summary>
    public IQuickAccessService QuickAccess => _quickAccess;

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
    {
        _repositoryChips = repositoryChips;
        _settings = settings;
        _settingsStore = settingsStore;
        _workspace = workspace;
        _fileCommands = fileCommands;
        _query = query;
        _shellOperations = shellOperations ?? new ShellFileOperations();
        _quickAccess = quickAccess ?? new WindowsQuickAccessService();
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

        foreach (var state in _multiRootStates.Values)
            state.Watcher?.Dispose();
        _multiRootStates.Clear();

        BuildRootOptions(pinnedFolders ?? Array.Empty<string>());

        var initial = treeRootPath is null ? null : FindRootOption(treeRootPath);
        if (initial is not null)
            SelectRootOption(initial);
        else if (treeRootPath is { } savedShell
                 && FolderTreeShellNamespaces.IsShellPath(savedShell)
                 && _query.DirectoryExists(savedShell))
        {
            // 既知の入口ではないライブラリ内の仮想子項目も TreeRootPath として復元する。
            _suppressRootSelection = true;
            try { SelectedRootOption = null; }
            finally { _suppressRootSelection = false; }
            SetDisplayRoot(savedShell);
        }
        else
            SelectRootOption(RootOptions[0]);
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

    /// <summary>保存・復元でプライマリフォルダーの正本になる状態。複数フォルダー時はフォルダーごとの
    /// 状態（<see cref="_multiRootStates"/>）が正本で、単一フォルダー時のフィールド
    /// （<see cref="RootOptions"/>/<see cref="_currentRoot"/>）は LoadRoot 当時のまま止まっている
    /// ——そちらを保存すると、複数フォルダー化した後のピン留め・ルート切替が保存されない。</summary>
    private FolderTreeRootState? PrimaryRootState
        => _multiRootStates.Count > 0 && _workspaceRoot is not null
           && _multiRootStates.TryGetValue(_workspaceRoot, out var state)
            ? state
            : null;

    /// <summary>スナップショット保存用のピン一覧（フルパス）。プライマリフォルダーぶん
    /// （プライマリ以外は <see cref="CaptureAdditionalFolders"/> 側）。</summary>
    public IReadOnlyList<string> PinnedFolders
        => (PrimaryRootState is { } primary ? primary.RootOptions : (IEnumerable<FolderRootOption>)RootOptions)
            .Where(o => o.IsPinned).Select(o => o.FullPath).ToList();

    /// <summary>表示中ルートがワークスペースルートと異なるときだけそのパス（保存用）。</summary>
    public string? TreeRootOverride
    {
        get
        {
            if (PrimaryRootState is { } primary)
                return PathsEqual(primary.DisplayedPath, primary.FolderPath) ? null : primary.DisplayedPath;

            return _workspaceRoot is null || _currentRoot is null || PathsEqual(_currentRoot, _workspaceRoot)
                ? null
                : _currentRoot;
        }
    }

    [RelayCommand]
    private void Refresh()
    {
        if (_currentRoot is null) return;
        RefreshWorkspace();
    }

    [RelayCommand]
    private void RevealCurrentFile() => RevealCurrentFileRequested?.Invoke(this, EventArgs.Empty);

    partial void OnHideIgnoredFilesChanged(bool value) => RefreshWorkspace();

    partial void OnShowChangedOnlyChanged(bool value) => RefreshWorkspace();

    private void RefreshWorkspace()
    {
        if (_multiRootStates.Count == 0 && _currentRoot is null) return;
        if (_multiRootStates.Count == 0 && _currentRoot is not null
            && FolderTreeShellNamespaces.IsShellPath(_currentRoot))
        {
            // 仮想名前空間には FileSystemWatcher / Git の対応するルートがない。
            // シェル列挙を明示的な更新として扱い、通常パス側の監視を残さない。
            ReloadNodes();
            return;
        }
        if (_multiRootStates.Count == 0)
        {
            RefreshRootOptionAvailability(RootOptions);
            if (_currentRoot is not null)
                StartWatching(_currentRoot);
        }
        else
            foreach (var state in _multiRootStates.Values)
                RefreshRootOptionAvailability(state.RootOptions);
        // git 状態はバックグラウンドで読み、完了後に ReloadNodes でツリーへ反映する
        // （RefreshGitStateAsync の継続が ReloadNodes を呼ぶ）。
        RefreshGitStateAsync();
    }

    private void ReloadNodes()
    {
        // マルチルート時は各フォルダーの見出しの Children を Git.cs 側（状態ごとの読込完了）で
        // 個別に反映するため、ここでは何もしない（Nodes 自体の増減は RebuildMultiRootNodes の担当）。
        if (_multiRootStates.Count > 0)
            return;

        if (_currentRoot is null)
        {
            Nodes.Clear();
            HasVisibleNodes = false;
            NeedsFolder = true;
            EmptyMessage = NoFolderMessage;
            return;
        }

        // トップレベルのみ（遅延読込）なので同期で十分軽い。
        ReconcileChildren(Nodes, _currentRoot, _currentRoot);
        // 表示ルート（ワークスペース外のピンもあり得る）とワークスペースルートの配下を消費する。
        // 追加フォルダーぶんの保留は、複数フォルダー化したあとの見出し投入で使うので残す
        // （Shell 名前空間表示ではパスで切り分けられないので全部消費する）。
        if (FolderTreeShellNamespaces.IsShellPath(_currentRoot))
            ApplyPendingViewState(Nodes);
        else
            ApplyPendingViewState(Nodes, _currentRoot, _workspaceRoot);

        HasVisibleNodes = Nodes.Count > 0;
        NeedsFolder = false;
        EmptyMessage = CreateEmptyMessage();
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

    private void Reflect(FolderTreeSnapshot snapshot, Action reflect)
    {
        _reflecting = snapshot;
        try { reflect(); }
        finally { _reflecting = null; }
    }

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
        var state = ResolveGitState(rootKey);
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

    /// <summary>rootKey に対応する Git 状態を返す。単一フォルダー時は常に <see cref="_gitState"/>
    /// （rootKey は無視——一意なのでキー引きの必要がない）。複数フォルダー時はそのフォルダーの状態、
    /// 未読込／該当なしは空状態。</summary>
    private GitTreeState ResolveGitState(string rootKey)
    {
        if (_multiRootStates.Count == 0)
            return _gitState;
        return _multiRootStates.TryGetValue(rootKey, out var state) ? state.GitState : GitTreeState.Empty;
    }

    /// <summary>ツリーの行に出す問題の数の索引（§24.33）。新しく作るノードもこれを引く。</summary>
    internal ProblemFileCounts ProblemCounts { get; private set; } = ProblemFileCounts.Empty;

    /// <summary>問題の数が変わったとき、いま作られているノード（読み込み済みの枝）の印を差し替える。
    /// 畳んだ枝の中は作られていなければ歩かない——開いたときにノードの生成で引く。</summary>
    public void ApplyProblemCounts(ProblemFileCounts counts)
    {
        if (counts.SameAs(ProblemCounts)) return;
        ProblemCounts = counts;
        var stack = new Stack<FileNodeViewModel>(Nodes);
        while (stack.Count > 0)
        {
            var node = stack.Pop();
            if (node.FullPath.Length == 0) continue;   // 遅延読込のダミー
            node.ProblemMark = node.IsShellItem ? null : counts.For(node.FullPath);
            foreach (var child in node.Children)
                stack.Push(child);
        }
    }

    // ツリー上のノードに付ける差分マークの種別。フォルダは配下に変更を含むなら DirectoryChanged。
    internal GitChangeKind GitStatusFor(string fullPath, bool isDirectory, string rootKey)
    {
        if (FolderTreeShellNamespaces.IsShellPath(fullPath))
            return GitChangeKind.None;
        var state = ResolveGitState(rootKey);
        return state.GetStatus(fullPath, isDirectory);
    }

    /// <summary>FilesPaneから使うパス起点のGit状態。ワークスペース外はリポジトリ外として
    /// Noneを返し、複数ルートでは最も深い所属ルートの状態を使う。</summary>
    internal GitChangeKind GitStatusForPath(string fullPath, bool isDirectory)
    {
        if (FolderTreeShellNamespaces.IsShellPath(fullPath))
            return GitChangeKind.None;

        string normalized;
        try { normalized = Path.GetFullPath(fullPath); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        { return GitChangeKind.None; }

        // 全リポジトリの状態の共有（§40.6）があればそこから引く——ファイル一覧が見ている場所を、ツリーが
        // どの表示ルートで出しているか（ピン留めの切替等）に左右されない。
        if (_query.GitStatus is { } shared)
            return shared.StatusForPath(normalized, isDirectory);

        var state = ResolveGitStateForPath(normalized);
        if (state is null)
            return GitChangeKind.None;
        // ここでは<b>読み込み済みのキャッシュだけ</b>を見る。1件ずつ check-ignore を起動すると、
        // 呼び出し元（一覧の組み立て）が項目数ぶんの git プロセスを UI スレッドで順番に立てることに
        // なり、フォルダーを開くたびに画面が止まる。無視状態は GitStatusesForPaths が
        // バックグラウンドで一括照会して後から反映する。
        return state.GetStatus(normalized, isDirectory);
    }

    /// <summary>FilesPaneの現在地を1回のcheck-ignoreでまとめて判定する。ツリーがその枝を
    /// まだ展開していなくても、ignoredバッジを正しく出せるようにする。</summary>
    internal IReadOnlyDictionary<string, GitChangeKind> GitStatusesForPaths(
        IEnumerable<(string FullPath, bool IsDirectory)> entries)
    {
        if (_query.GitStatus is { } shared)
            return shared.StatusesForPaths(entries);

        var result = new Dictionary<string, GitChangeKind>(StringComparer.OrdinalIgnoreCase);
        var grouped = new Dictionary<GitTreeState, List<(string FullPath, bool IsDirectory)>>();
        foreach (var entry in entries)
        {
            string full;
            try { full = Path.GetFullPath(entry.FullPath); }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            { continue; }

            var state = ResolveGitStateForPath(full);
            if (state is null)
                continue;
            if (!grouped.TryGetValue(state, out var list))
                grouped[state] = list = new();
            list.Add((full, entry.IsDirectory));
        }

        foreach (var pair in grouped)
        {
            var state = pair.Key;
            var paths = pair.Value.Select(entry => entry.FullPath).ToArray();
            state.GetIgnoredPaths(paths);
            foreach (var entry in pair.Value)
                result[entry.FullPath] = state.GetStatus(entry.FullPath, entry.IsDirectory);
        }
        return result;
    }

    private GitTreeState? ResolveGitStateForPath(string normalized)
    {
        if (_multiRootStates.Count > 0)
            return _multiRootStates.Values
                .Where(candidate => IsPathWithin(normalized, candidate.FolderPath))
                .OrderByDescending(candidate => candidate.FolderPath.Length)
                .Select(candidate => candidate.GitState)
                .FirstOrDefault();

        var root = _workspace.PrimaryFolder;
        return root is not null && IsPathWithin(normalized, root) ? _gitState : null;
    }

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
        foreach (var repository in ResolveGitState(rootKey).Repositories) // 深い順
        {
            if (string.Equals(repository.Root, normalized, StringComparison.OrdinalIgnoreCase)
                || (isHeader && WorkspacePaths.IsWithin(repository.Root, normalized)))
                return _repositoryChips.For(repository.Root);
        }
        return null;
    }

    /// <summary>単一フォルダー時、表示ルートを含むリポジトリの印（ツリーの上の行に出す・§40.8.1）。</summary>
    [ObservableProperty] private RepositoryChipViewModel? _rootRepository;

    /// <summary>rootKey が属するフォルダーが Git リポジトリ配下か（FileNodeViewModel の「Git」メニュー
    /// 出し分けに使う）。</summary>
    internal bool IsGitRepositoryFor(string rootKey) => ResolveGitState(rootKey).IsGitRepository;

    /// <summary>ワークスペースのどこかが Git リポジトリ配下か。ノードに紐付かない汎用のゲート
    /// （エディタの右クリックメニューの Git 系項目出し分け等）に使う。</summary>
    internal bool IsGitRepository => _multiRootStates.Count == 0
        ? _gitState.IsGitRepository
        : _multiRootStates.Values.Any(s => s.GitState.IsGitRepository);

    private string CreateEmptyMessage()
    {
        if (_currentRoot is null)
            return NoFolderMessage;

        if (FolderTreeShellNamespaces.IsShellPath(_currentRoot)
            && !_query.DirectoryExists(_currentRoot))
            return "Windows Shell 名前空間を利用できません";

        if (!_query.DirectoryExists(_currentRoot))
            return "フォルダーが存在しません";

        if (ShowChangedOnly && !_gitState.IsGitRepository)
            return "Git リポジトリではありません";

        if (ShowChangedOnly)
            return "変更されたファイルはありません";

        return "表示する項目はありません";
    }

    private void StartWatching(string path)
    {
        if (FolderTreeShellNamespaces.IsShellPath(path))
            return;
        _watcher ??= new DebouncedFolderWatcher(RefreshWorkspace);
        _watcher.Watch(ExistingWatchPath(path, _workspaceRoot));
    }

    // ===== マルチルート（複数ワークスペースフォルダー） =====

    /// <summary>workspace.Folders の変化（追加・削除）に、既存フォルダーの状態（Git・監視・ピン）を
    /// 極力保ったまま追従する。Folders.Count が 1 以下へ戻ったときは単一フォルダー経路へ復帰する。
    /// 単一⇔複数の切替をまたいでプライマリフォルダーのピン留め・表示中サブフォルダーを引き継ぐ
    /// （さもないとフォルダーを追加/削除するたびにピン留め切替候補が失われ、ルートの入れ替えが
    /// できなくなる）。</summary>
    private void ReconcileRootStates()
    {
        var folders = _workspace.Folders;

        if (folders.Count <= 1)
        {
            // 複数フォルダー時にプライマリへ溜まっていたピン留め・表示中サブフォルダーを、
            // 単一フォルダー経路（RootOptions/ComboBox）へ引き継ぐ。
            IReadOnlyList<string> pinnedForRestore = Array.Empty<string>();
            string? displayedForRestore = null;
            if (folders.Count == 1 && _multiRootStates.TryGetValue(folders[0], out var primaryState))
            {
                pinnedForRestore = primaryState.RootOptions.Where(o => o.IsPinned).Select(o => o.FullPath).ToList();
                displayedForRestore = primaryState.DisplayedPath;
            }

            foreach (var state in _multiRootStates.Values)
                state.Watcher?.Dispose();
            _multiRootStates.Clear();
            OnPropertyChanged(nameof(IsMultiRootWorkspace));

            if (folders.Count == 1)
                _workspaceRoot = folders[0];
            // _currentRoot を明示的に null化し、SelectRootOption に必ず SetDisplayRoot
            // （watcher・git・Nodes の再構築）を実行させる（単一フォルダー化直後は両方とも
            // 古いマルチルート表示のままなので、素通りされると復旧できない）。
            _currentRoot = null;
            BuildRootOptions(pinnedForRestore);

            var toSelect = displayedForRestore is null ? null : FindRootOption(displayedForRestore);
            SelectRootOption(toSelect ?? RootOptions[0]);
            return;
        }

        // 単一フォルダー時に使っていたピン留め・表示中サブフォルダー（RootOptions/_currentRoot）は、
        // このタイミング（初めて複数化する瞬間）でしか引き継げない——次にここへ来たときは
        // 既にプライマリの FolderTreeRootState が存在するので、この分岐は通らない。
        var wasSingleRoot = _multiRootStates.Count == 0;

        var next = new Dictionary<string, FolderTreeRootState>(StringComparer.OrdinalIgnoreCase);
        foreach (var folder in folders)
        {
            if (_multiRootStates.TryGetValue(folder, out var existing))
            {
                next[folder] = existing;
                continue;
            }

            var state = new FolderTreeRootState(folder);
            var rootOption = new FolderRootOption(folder, LabelForWithin(folder, folder), isPinned: false);
            state.RootOptions.Add(rootOption);
            state.SelectedRootOption = rootOption;

            if (wasSingleRoot && _workspaceRoot is not null && PathsEqual(folder, _workspaceRoot))
            {
                foreach (var pinned in RootOptions.Where(o => o.IsPinned))
                    state.RootOptions.Add(new FolderRootOption(
                        pinned.FullPath, LabelForWithin(folder, pinned.FullPath), isPinned: true));
                RebuildPinnedSet(state);

                if (_currentRoot is { Length: > 0 } current)
                {
                    var displayedOption = state.RootOptions.FirstOrDefault(o => PathsEqual(o.FullPath, current));
                    if (displayedOption is not null)
                    {
                        state.SelectedRootOption = displayedOption;
                        state.DisplayedPath = Path.GetFullPath(current);
                    }
                }
            }

            next[folder] = state;
        }

        foreach (var kvp in _multiRootStates)
            if (!next.ContainsKey(kvp.Key))
                kvp.Value.Watcher?.Dispose();

        // 単一フォルダー時に使っていた監視・進行中読込は、複数化と同時に片付ける
        // （_currentRoot/_pinnedPaths/RootOptions 等は folders.Count<=1 へ戻ったときに作り直すので、
        // ここでは触れない）。
        _watcher?.Dispose();
        _watcher = null;
        _gitLoadCts?.Cancel();
        _gitLoadCts = null;

        _multiRootStates = next;
        OnPropertyChanged(nameof(IsMultiRootWorkspace));
        RebuildMultiRootNodes();
    }

    /// <summary>Nodes をフォルダーごとの見出しノードの並びへ再構成する（diff/reuse なので既存フォルダー
    /// の展開・フォーカス状態は保たれる）。その後、フォルダーごとに Git 状態の読込・監視を開始する。</summary>
    private void RebuildMultiRootNodes()
    {
        var desired = new List<FileNodeViewModel>();
        foreach (var folder in _workspace.Folders)
        {
            var state = _multiRootStates[folder];
            desired.Add(new FileNodeViewModel(state.DisplayedPath, true, this, state.FolderPath,
                isWorkspaceFolderRoot: true,
                rootSwitchOptions: state.RootOptions,
                selectedRootSwitchOption: state.SelectedRootOption));
            if (state.Watcher is null)
                StartWatchingRootState(state);
        }

        ReconcileChildrenCore(Nodes, desired);

        // diff/reuse で Nodes に入った実インスタンス（新規 or 再利用）を state.HeaderNode として記録する。
        foreach (var node in Nodes)
            if (_multiRootStates.TryGetValue(node.RootKey, out var state))
                state.HeaderNode = node;

        HasVisibleNodes = Nodes.Count > 0;
        NeedsFolder = false;
        EmptyMessage = Nodes.Count == 0 ? NoFolderMessage : "";

        RefreshGitStateAsync();
    }

    private void StartWatchingRootState(FolderTreeRootState state)
    {
        state.Watcher = new DebouncedFolderWatcher(() => RefreshRootState(state));
        state.Watcher.Watch(ExistingWatchPath(state.DisplayedPath, state.FolderPath));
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
