using sk0ya.Loomo.App.Views;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using sk0ya.Loomo.Core.Abstractions;
using sk0ya.Loomo.Core.Diff;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.Services;
using sk0ya.Loomo.Services.Settings;

namespace sk0ya.Loomo.App.ViewModels;

/// <summary>作業ツリー、コミット範囲、アドホック比較の差分表示を調停する。</summary>
public sealed partial class DiffSessionViewModel : ObservableObject, IDisposable
{
    private readonly GitService _git;
    private readonly IEditorService _editor;
    private readonly IWorkspaceService _workspace;
    private readonly DiffFileGateway _files;
    public DiffConflictViewModel Conflict { get; }
    private readonly DiffSessionQuery _query;
    private readonly DiffSessionCommandHandler _commands;
    /// <summary>Markdown レンダリング差分の配色（プレビューと同じ <c>Appearance.MarkdownPreviewTheme</c>）を
    /// 引くために持つ。<b>必須</b>——既定へ落ちるオーバーロードを置くと、既定値の写しが増えて
    /// プレビューと静かにズレる（LSP のテーブルで踏んだのと同じ轍）。</summary>
    private readonly LoomoSettings _settings;
    private readonly SettingsStore? _settingsStore;
    /// <summary>比較基準（作業ツリー／ブランチ／分岐点）。サイドバー Git パネルと共有する Singleton
    /// なので、どちらのヘッダーで切り替えても一覧と差分本体の両方がその基準になる。</summary>
    public GitCompareBaseViewModel CompareBase { get; }
    private bool _loaded;

    private (string? From, string To)? _commitRange;

    /// <summary>まだハッシュに解決していない2点比較（次の読み込みで進捗と中止付きで解決する）。</summary>
    private DiffOpenTarget.PointsRange? _pendingRange;

    /// <summary>2点比較を解決できなかった・中止された理由。ここに居る間は一覧を空にして理由を出し続ける
    /// ——作業ツリーへ黙って落とすと、自動の読み直しのたびに「比べたつもりの物」と違う一覧が出る。
    /// 「✕ 作業ツリーへ」で解除する。</summary>
    private string? _rangeFailure;

    /// <summary><see cref="_pendingRange"/> を解決している照会（読み込みが重なっても1回だけ走らせる）。</summary>
    private Task<GitCompareRange>? _pendingRangeTask;
    private DiffOpenTarget.PointsRange? _pendingRangeTaskFor;

    /// <summary>
    /// コミット範囲・2点比較を<b>開いたときのリポジトリ</b>。範囲はハッシュでしか覚えていないので、読み直しのたびに
    /// 「Git パネルでいま選んでいるリポジトリ」で引くと、対象を切り替えた途端に別のリポジトリでハッシュを探して
    /// 一覧が空になる。見ている差分は対象の切替で変わらない——開いた時点のリポジトリに固定して引き続ける。
    /// </summary>
    private string? _rangeRepository;

    /// <summary>これから開く範囲を、いま選んでいるリポジトリに固定する。</summary>
    private void PinRangeRepository() => _rangeRepository = DiffRepositoryRouting.SelectedRepository(_git);

    /// <summary>範囲を引く窓口（固定したリポジトリ。選んでいるリポジトリと同じなら共有の窓口）。</summary>
    private GitService RangeGit => _git.ForRepository(_rangeRepository);

    /// <summary>作業ツリー（または比較基準）以外の何か——コミット範囲・解決待ちの2点比較・その失敗——を見ているか。</summary>
    private bool HasGitTarget => _commitRange is not null || _pendingRange is not null || _rangeFailure is not null;

    /// <summary>Git の表示対象を差し替える唯一の入口。解決待ち・失敗の状態も一緒に片づける
    /// （片づけ忘れると、別の差分を開いた後に古い2点比較が割り込んで一覧を書き換える）。</summary>
    private void SetCommitRange((string? From, string To)? range)
    {
        _commitRange = range;
        ForgetLineOriginTrace();
        _pendingRange = null;
        _rangeFailure = null;
        _liveRange = null;
    }

    /// <summary>いま見ているコミット範囲の元になった、端が作業中の状態の 2 点比較（Claude の変更の範囲など）。範囲の端は
    /// 開いたときの作業ツリーを固めた tree なので、そのままではあとの書き込みが一覧に入らない。リポジトリが変わったら
    /// これで固め直して追いかける（§24.118）。</summary>
    private DiffOpenTarget.PointsRange? _liveRange;

    /// <summary>差分の出どころ（Git／アドホック比較）。ヘッダーのラジオボタンで切り替わる。</summary>
    [ObservableProperty] private DiffSource _source = DiffSource.Git;
    // ラジオボタン用の相互排他プロキシ。true を書いたものへ切り替わり、false 書き込みは無視する
    // （RadioButton は選択が移るとき旧選択に false を書くので、ここで捨てないと二重に切り替わる）。
    public bool IsGitMode { get => Source == DiffSource.Git; set { if (value) Source = DiffSource.Git; } }
    public bool IsCompareMode { get => Source == DiffSource.Compare; set { if (value) Source = DiffSource.Compare; } }
    private bool _suppressModeChangeRefresh;
    [ObservableProperty] private bool _isSideBySide = true;

    /// <summary>左右並びの下に「行の詳細」（キャレットの行を左右2段・折り返しで）を出すか。長い行の違いを
    /// 横スクロールせずに読むためのもの（WinMerge の詳細ペイン）。既定で出す。</summary>
    [ObservableProperty] private bool _showLineDetail = true;

    /// <summary>ファイル一覧をフォルダーの階層で分けるか（切ると、ファイル名を頭に出してフォルダーは後ろへ淡く）。
    /// 正本は設定の <see cref="LoomoSettings.DiffGroupFilesByFolder"/>（既定は分ける）で、切り替えたら書き戻す。</summary>
    [ObservableProperty] private bool _groupFilesByFolder;

    partial void OnGroupFilesByFolderChanged(bool value)
    {
        if (_settings.DiffGroupFilesByFolder != value)
        {
            _settings.DiffGroupFilesByFolder = value;
            try { _settingsStore?.Save(_settings); }
            catch { /* 永続化に失敗しても表示の切り替え自体は効かせる */ }
        }
        if (Files.Count == 0) return;
        var selected = SelectedFile;
        ReplaceFileTree(DiffFileTreeNode.Build(Files.ToList(), value));
        SyncTreeSelection(selected);
    }

    /// <summary>
    /// 空白の比べ方（WinMerge と同じ：比べる／量の違いを無視 <c>-b</c>／すべて無視 <c>-w</c>）。字下げの付け直し・
    /// 整形だけの変更を消して、本当の変更だけを読むためのもの。行番号は実ファイルのままなので、ステージ・破棄・
    /// 行へ飛ぶはそのまま使える。
    /// <para>既定は「量の違いを無視」（<c>-b</c>）。要素で包み直しただけの字下げの付け直しで、中身の同じ行まで
    /// 赤と緑のかたまりに入り、本当の変更が埋もれていた。字下げを足した・消した（0 ↔ あり）行は -b でも残る。</para>
    /// </summary>
    [ObservableProperty] private DiffWhitespace _whitespace = DiffWhitespace.IgnoreChange;

    /// <summary>改行コード（CRLF／LF）の違いを無視する（<c>--ignore-cr-at-eol</c>）。改行コードを付け替えただけの行を消す。</summary>
    [ObservableProperty] private bool _ignoreLineEndings;

    /// <summary>改行コードが変わった行があるときの知らせ（「LF → CRLF」・§24.137）。無ければ空。</summary>
    [ObservableProperty] private string _lineEndingNotice = "";

    /// <summary>いまの比べ方。行を取り直す計算・git の差分はすべてこれで比べる。</summary>
    public DiffOptions DiffOptions => new(Whitespace, IgnoreLineEndings);

    // 空白の 3 択の選択肢用（true を書いたものへ切り替え、false は捨てる：RadioButton は旧選択へ false を書く）。
    public bool IsWhitespaceCompare
    {
        get => Whitespace == DiffWhitespace.Compare;
        set { if (value) Whitespace = DiffWhitespace.Compare; }
    }

    public bool IsWhitespaceIgnoreChange
    {
        get => Whitespace == DiffWhitespace.IgnoreChange;
        set { if (value) Whitespace = DiffWhitespace.IgnoreChange; }
    }

    public bool IsWhitespaceIgnoreAll
    {
        get => Whitespace == DiffWhitespace.IgnoreAll;
        set { if (value) Whitespace = DiffWhitespace.IgnoreAll; }
    }

    /// <summary>帯に 1 つだけ出す、いまの比べ方の名前（マウスを乗せると選択肢が出る）。</summary>
    public string ComparisonLabel
    {
        get
        {
            var space = Whitespace switch
            {
                DiffWhitespace.IgnoreChange => "空白の量は無視",
                DiffWhitespace.IgnoreAll => "空白無視",
                _ => IgnoreLineEndings ? "" : "空白も比べる",
            };
            if (!IgnoreLineEndings) return space;
            return space.Length == 0 ? "改行コード無視" : space + "・改行コード無視";
        }
    }
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanReturnToGitTarget))]
    private string _gitTargetLabel = "";

    /// <summary>札の × で作業ツリーへ戻る直前に見ていたコミット範囲（戻り先）。× で解除すると、もう一度見るには
    /// Git ペインで探し直すしかなかった——ブラウザの「戻る」と同じく、直前の 1 件だけは手元に残す。
    /// 別のコミットを開く・比較へ移ると捨てる（戻り先が古いものを指したまま残らないように）。</summary>
    private ReturnableGitTarget? _returnableGitTarget;
    private sealed record ReturnableGitTarget(
        (string? From, string To) Range, string Label, string? Repository, string? SelectedDisplayPath);

    /// <summary>戻り先の札の文字（無ければ空）。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanReturnToGitTarget))]
    private string _returnableGitTargetLabel = "";

    /// <summary>作業ツリーを見ていて、× で外した直前のコミットへ戻れるか。</summary>
    public bool CanReturnToGitTarget => ReturnableGitTargetLabel.Length > 0 && GitTargetLabel.Length == 0;

    private void ForgetReturnableGitTarget()
    {
        _returnableGitTarget = null;
        ReturnableGitTargetLabel = "";
    }

    /// <summary>単一コミットの差分を表示中なら、そのコミットを Git 一覧で選択できる。</summary>
    public bool CanOpenCommitInGit => _commitRange is { From: null };

    [ObservableProperty] private DiffFileItem? _selectedFile;
    [ObservableProperty] private string _emptyMessage = "";
    [ObservableProperty] private string _statusMessage = "";
    [ObservableProperty] private bool _statusIsError;
    [ObservableProperty] private bool _canDiscardSelected;
    [ObservableProperty] private bool _canDiscardLines;

    /// <summary>選んだ行・範囲だけをステージ／アンステージできるか（作業ツリーの追跡済みファイルだけ）。
    /// 向きは行ごとの印で決まる——未ステージの行はステージ、ステージ済みの行はアンステージ。</summary>
    [ObservableProperty]
    private bool _canStageLines;


    /// <summary>比較の照会が長引いている（帯と「中止」を出す）。すぐ終わる読み込みでは出さない——
    /// 出たり消えたりするとちらつくだけなので、<see cref="BusyDelay"/> を過ぎたものだけ。</summary>
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string _busyMessage = "";

    /// <summary>変更ファイルのフラットな一覧（選択・「次／前のファイル」の正本）。並びは <see cref="FileTree"/> の深さ優先順。</summary>
    public ObservableCollection<DiffFileItem> Files { get; } = new();

    /// <summary>一覧の見せ方：<see cref="Files"/> をフォルダ階層に組んだもの（Git パネルの変更ツリーと同じ組み方）。</summary>
    [ObservableProperty] private IReadOnlyList<DiffFileTreeNode> _fileTree = Array.Empty<DiffFileTreeNode>();

    /// <summary><see cref="Files"/> の項目 → その行のノード（VM 側から選択を移すときに引く）。</summary>
    private readonly Dictionary<DiffFileItem, DiffFileTreeNode> _fileNodes = new();
    private DiffFileTreeNode? _selectedNode;
    public RowCollection<DiffRowVm> DiffRows { get; } = new();
    public RowCollection<DiffSideRowVm> SideRows { get; } = new();

    public event EventHandler<string>? CommitOpenInGitRequested;

    private int _refreshGeneration;

    /// <param name="settings">Markdown レンダリング差分の配色（<c>Appearance.MarkdownPreviewTheme</c>）を
    /// 引くための設定。Markdown プレビューと同じ見え方にするための一次情報なので必須。</param>
    public DiffSessionViewModel(
        GitService git, IEditorService editor, IWorkspaceService workspace,
        DiffFileGateway files, DiffSessionQuery query, DiffSessionCommandHandler commands,
        LoomoSettings settings, GitCompareBaseViewModel compareBase, DiffViewedStore? viewed = null,
        SettingsStore? settingsStore = null)
    {
        _viewed = viewed;
        _settingsStore = settingsStore;
        _groupFilesByFolder = settings.DiffGroupFilesByFolder;
        _git = git;
        _editor = editor;
        _workspace = workspace;
        _files = files;
        _query = query;
        _commands = commands;
        _settings = settings;
        CompareBase = compareBase;
        // 基準の切替は git status の出力には現れない（ポーリング署名も動かない）ので、
        // ここで明示的に読み直さないと古い基準の一覧・差分が残る。
        // 購読先（比較基準・GitService）はどちらも共有の Singleton なので、あとで外せるよう
        // ハンドラーを持っておく（<see cref="Dispose"/>：切り離しウィンドウ用の複製を閉じるとき）。
        _onCompareBaseChanged = (_, _) =>
        {
            // Git パネルで基準を変えた：一覧の範囲はもう合わない（一覧の中から作業ツリーへ戻したときは除く）。
            if (!_applyingScope)
                ResetCommitScope();
            UpdateCanDiscard();
            DispatchRefresh();
        };
        CompareBase.Changed += _onCompareBaseChanged;
        Conflict = new DiffConflictViewModel(files, git, ClearDiffForConflict, SetStatus, (filePath, hash) =>
        {
            // Git ペインは選んでいるリポジトリでコミットを探すので、そのファイルのリポジトリへ合わせてから渡す。
            _git.SetActiveRootForPath(filePath);
            CommitOpenInGitRequested?.Invoke(this, hash);
        });
        // コンフリクト解消表示に入る／出ると、レンダリング表示を出せるかどうかが変わる（§24.10）。
        Conflict.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(DiffConflictViewModel.IsConflictMode))
                NotifyMarkdownRenderState();
        };
        // リポジトリが変わった（Claude や人が書いた・git を動かした）ときの読み直しは人が頼んだものではないので、
        // 「比較の準備中…」の帯は出さず、組み上がるまで今の一覧を出したままにする。
        _onRepositoryChanged = (_, _) =>
        {
            if (_loaded)
                UiDispatch.Post(_owner, () => _ = RefreshAfterRepositoryChangeAsync());
        };
        _git.RepositoryChanged += _onRepositoryChanged;
        _onCompareProgress = (_, message) => UiDispatch.Post(_owner, () => _busyStep = message);
        _git.CompareProgress += _onCompareProgress;
    }

    /// <summary>作られたスレッド。読み直しはここへ寄せる（<see cref="UiDispatch.Post(System.Windows.Threading.Dispatcher?, Action)"/>）。</summary>
    private readonly System.Windows.Threading.Dispatcher? _owner = UiDispatch.CurrentOwner();

    private readonly EventHandler _onCompareBaseChanged;
    private readonly EventHandler _onRepositoryChanged;
    private readonly EventHandler<string> _onCompareProgress;

    /// <summary>
    /// 共有 Singleton（比較基準・<see cref="GitService"/>）への購読を外し、監視を止める。
    /// ペインの VM は部屋と同じ寿命なので破棄しない——これを呼ぶのは<b>切り離しウィンドウ用に
    /// もう1つ立てた複製</b>を閉じるとき。外さないと GitService 側がこの VM を握り続け、
    /// 閉じた窓の VM とビューがプロセス終了まで生き残って、リポジトリが動くたびに読み直し続ける。
    /// </summary>
    public void Dispose()
    {
        StopLiveTracking();
        CompareBase.Changed -= _onCompareBaseChanged;
        _git.RepositoryChanged -= _onRepositoryChanged;
        _git.CompareProgress -= _onCompareProgress;
        _busyTimer?.Stop();
    }

    // ===== 長引く比較の進捗と中止 =====

    /// <summary>この時間を過ぎても終わらない読み込みだけ帯を出す。</summary>
    private static readonly TimeSpan BusyDelay = TimeSpan.FromMilliseconds(400);

    /// <summary>重い読み込みの重なり数（自動の読み直しと人の操作が重なり得る）。0 になったら帯を消す。</summary>
    private int _busyDepth;
    private DateTime _busyStarted;
    /// <summary>照会が最後に知らせてきた段階（「…を固めています」など）。</summary>
    private string _busyStep = "";
    private DispatcherTimer? _busyTimer;

    /// <summary>重い読み込みの区間を始める。破棄で終わる。帯は <see cref="BusyDelay"/> 後に出し、
    /// 以後は1秒ごとに経過秒を更新する（大きなリポジトリでは「止まっているのか待っているのか」が要る）。</summary>
    private IDisposable BeginBusy()
    {
        if (_busyDepth++ == 0)
        {
            _busyStarted = DateTime.UtcNow;
            _busyStep = "比較の準備中…";
            _busyTimer ??= CreateBusyTimer();
            _busyTimer.Start();
        }
        return new BusyScope(this);
    }

    private DispatcherTimer CreateBusyTimer()
    {
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        timer.Tick += (_, _) =>
        {
            var elapsed = DateTime.UtcNow - _busyStarted;
            if (elapsed < BusyDelay) return;
            BusyMessage = elapsed.TotalSeconds < 1 ? _busyStep : $"{_busyStep}（{elapsed.TotalSeconds:0}秒）";
            IsBusy = true;
        };
        return timer;
    }

    private void EndBusy()
    {
        if (_busyDepth == 0 || --_busyDepth > 0) return;
        _busyTimer?.Stop();
        IsBusy = false;
        BusyMessage = "";
    }

    private sealed class BusyScope(DiffSessionViewModel owner) : IDisposable
    {
        private DiffSessionViewModel? _owner = owner;

        public void Dispose()
        {
            _owner?.EndBusy();
            _owner = null;
        }
    }

    /// <summary>
    /// 走っている比較を止める。止められた照会は「比較を中止しました。」を返し、受け取った読み込みが
    /// 表示を片づける（<see cref="RefreshAsync"/>）。照会は Git パネルと共有なので、止めるのは比較の照会ぜんぶ。
    /// </summary>
    [RelayCommand]
    private void CancelBusy()
    {
        _busyStep = "中止しています…";
        _git.CancelCompareWork();
    }

    private void ClearDiffForConflict()
    {
        DiffRows.Clear();
        SetSideRowsItem(null);
        SetSideShown(DiffShownSides.Both);
        SideRows.Clear();
    }

    private IDisposable? _live;

    public void EnsureLoaded()
    {
        if (_loaded) return;
        _loaded = true;
        _ = RefreshAsync();
    }

    /// <summary>
    /// 監視を始める前に読み取りキャッシュを捨てる。Git 系ペインが全部隠れている間はポーリングが
    /// 止まっているので、その間にターミナルからコミットされても誰も無効化しない——開いた瞬間に
    /// 古いスナップショットを配ってしまい、ポーリング再開後の初回は基準値なので通知も上がらない
    /// （<see cref="GitPanelViewModel.StartLiveTracking"/> / <see cref="GitSessionViewModel.StartLiveTracking"/> と同じ）。
    /// </summary>
    public void StartLiveTracking()
    {
        _git.InvalidateReadCache();
        _live ??= _git.TrackLiveChanges();
        TrackOtherRepositories();
    }

    public void StopLiveTracking()
    {
        _live?.Dispose();
        _live = null;
        foreach (var tracker in _liveOthers.Values) tracker.Dispose();
        _liveOthers.Clear();
    }

    /// <summary>一覧に出ている、選んでいるリポジトリ以外のリポジトリの監視（§40.8.5）。作業ツリーの編集を拾うポーリングは
    /// 窓口ごとなので、横断の一覧ではリポジトリごとに張る。変更は固定の窓口からワークスペースの窓口へ知らされる。</summary>
    private readonly Dictionary<string, IDisposable> _liveOthers = new(StringComparer.OrdinalIgnoreCase);

    private void TrackOtherRepositories()
    {
        if (_live is null) return;
        var wanted = Files.Select(f => f.RepositoryRoot).OfType<string>()
            .Where(root => !ReferenceEquals(_git.ForItem(Files.First(f => f.RepositoryRoot == root)), _git))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        // 作業中まで追いかける範囲のリポジトリ（Claude の変更のワークツリーなど・選んでいるリポジトリでなければ）。
        if (_liveRange is not null && _rangeRepository is { } rangeRoot
            && !string.Equals(rangeRoot, DiffRepositoryRouting.SelectedRepository(_git), StringComparison.OrdinalIgnoreCase))
            wanted.Add(rangeRoot);
        foreach (var root in _liveOthers.Keys.Where(k => !wanted.Contains(k)).ToList())
        {
            _liveOthers[root].Dispose();
            _liveOthers.Remove(root);
        }
        foreach (var root in wanted.Where(r => !_liveOthers.ContainsKey(r)))
            _liveOthers[root] = _git.For(root).TrackLiveChanges();
    }

    /// <summary>リポジトリが変わったときの読み直し（帯を出さない・作業中まで見る範囲は固め直す・作り変えられたコミットへ
    /// 範囲を付け直す）。テストから直に呼ぶ入口。</summary>
    internal async Task RefreshAfterRepositoryChangeAsync()
    {
        if (await FollowRewrittenScopeAsync()) return;   // 付け直したら本文もそちらで出し直している
        await RefreshAsync(quiet: true);
    }

    private void DispatchRefresh(bool quiet = false)
    {
        if (!_loaded) return;
        UiDispatch.Post(_owner, () => _ = RefreshAsync(quiet: quiet));
    }

    partial void OnSourceChanged(DiffSource value)
    {
        OnPropertyChanged(nameof(IsGitMode));
        OnPropertyChanged(nameof(IsCompareMode));
        OnPropertyChanged(nameof(HasSessionFileFilter));   // 「この会話のファイル／すべて」は Git の表示のときだけ
        // 比較を見ているかどうかで意味が変わる（帯を畳む・比較専用の操作を殺す・一覧の見出し）。
        OnPropertyChanged(nameof(HasComparison));
        OnPropertyChanged(nameof(CompareCaption));
        OnPropertyChanged(nameof(FileListHeader));
        NotifyStockedComparisons();
        ResetChangeCursor();
        if (value != DiffSource.Git)
        {
            ResetCommitScope();
            ForgetReturnableGitTarget();
            SetCommitRange(null);
            OnPropertyChanged(nameof(CanOpenCommitInGit));
            GitTargetLabel = "";
        }
        UpdateCanDiscard();
        if (!_suppressModeChangeRefresh)
            _ = RefreshAsync();
    }

    partial void OnSelectedFileChanged(DiffFileItem? value)
    {
        ResetChangeCursor(); // ファイルが変わったら次/前ジャンプの位置をリセット
        OnPropertyChanged(nameof(FileListHeader));   // 何番目のファイルか
        // 「今どの比較を見ているか」は選択中の項目が正本（複数ストックできるので、素材を1つ覚えるのでは足りない）。
        OnPropertyChanged(nameof(HasComparison));
        OnPropertyChanged(nameof(CompareCaption));
        // Markdown かどうかで表示モードの切り替え自体の出し入れが変わる。
        NotifyMarkdownRenderState();
        if (_pendingJumpFile is not null && !ReferenceEquals(value, _pendingJumpFile))
        {
            _pendingJumpFile = null;
            _pendingJumpNewLine = -1;
        }
        SyncTreeSelection(value);
        UpdateCanDiscard();
        // 章で読んでいる間の本文は章のもの（選んでいるファイルでは変わらない・§15.4.4）。
        if (IsChapterView) return;
        // 通しで読んでいる間は、組み上がった 1 本の中でそのファイルの見出しへ移るだけ（§24.50）。
        if (IsContinuous && !_reselectingSameFile && TryScrollToContinuousFile(value))
            return;
        InvalidateWorkingTreePatch(value); // 開き直すたびに作業ツリーの最新内容を読み直す
        // 読み直しで同じファイルを選び直しただけ（ステージで一覧の印が変わった等）なら、読んでいた位置を動かさない。
        _ = LoadAndAutoJumpAsync(value, autoJump: !_reselectingSameFile);
    }

    /// <summary>
    /// 一覧を組み直す唯一の入口。フォルダの開閉は読み直しをまたいで引き継ぐ（ステージや自動の読み直しの
    /// たびに畳んだフォルダが開き直ると、見ていた場所を見失う）。
    /// </summary>
    private void ReplaceFileTree(IReadOnlyList<DiffFileTreeNode> tree)
    {
        var collapsed = DiffFileTreeNode.Directories(FileTree)
            .Where(d => !d.IsExpanded).Select(d => d.Key)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var dir in DiffFileTreeNode.Directories(tree))
            dir.IsExpanded = !collapsed.Contains(dir.Key);

        var viewedStates = SnapshotViewedStates();
        _viewedGeneration++;   // 古い一覧への照らし合わせは捨てる
        _selectedNode = null;
        _fileNodes.Clear();
        Files.Clear();
        var leaves = DiffFileTreeNode.Leaves(tree).ToList();
        foreach (var leaf in leaves)
        {
            _fileNodes[leaf.File!] = leaf;
            Files.Add(leaf.File!);
        }
        CarryViewedStates(viewedStates, leaves);
        FileTree = tree;
    }

    /// <summary>同じ並びの一覧の項目を差し替える（ツリーの行はそのまま・行が持つ項目だけ替える）。選んでいた項目も新しいものへ。</summary>
    private void ReplaceFilesInPlace(IReadOnlyList<DiffFileItem> items)
    {
        var selectedIndex = SelectedFile is { } selected ? Files.IndexOf(selected) : -1;
        for (var i = 0; i < items.Count; i++)
        {
            var old = Files[i];
            var item = items[i];
            if (_fileNodes.Remove(old, out var node))
            {
                node.ReplaceFile(item);
                _fileNodes[item] = node;
            }
            Files[i] = item;
        }
        if (selectedIndex >= 0)
        {
            // 選んでいたファイルの中身も変わったので本文を読み直す（読んでいた位置は動かさない）。ツリーの行は同じなので選択はそのまま。
            _reselectingSameFile = true;
            try { SelectedFile = items[selectedIndex]; }
            finally { _reselectingSameFile = false; }
        }
    }

    /// <summary>選択の正本（<see cref="SelectedFile"/>）をツリーの行へ映す。畳まれたフォルダの中なら開いて見せる。</summary>
    private void SyncTreeSelection(DiffFileItem? value)
    {
        var node = value is not null && _fileNodes.TryGetValue(value, out var found) ? found : null;
        if (ReferenceEquals(node, _selectedNode)) return;
        if (_selectedNode is not null) _selectedNode.IsSelected = false;
        _selectedNode = node;
        if (node is null) return;
        for (var parent = node.Parent; parent is not null; parent = parent.Parent)
            parent.IsExpanded = true;
        node.IsSelected = true;
        FileRowSelected?.Invoke(node, _reselectingSameFile);
    }

    /// <summary>一覧で選んでいる行（画面を後から繋いだとき、その行を見せるため）。</summary>
    internal DiffFileTreeNode? SelectedFileNode => _selectedNode;

    /// <summary>一覧で選ぶ行が替わった。2 つ目は、一覧を組み直して同じファイルを選び直しただけか（読んでいた位置を動かさない）。</summary>
    internal event Action<DiffFileTreeNode, bool>? FileRowSelected;

    /// <summary><see cref="RefreshAsync"/> が一覧を作り直して、同じパスの項目を選び直している最中。</summary>
    private bool _reselectingSameFile;

    private void UpdateCanDiscard()
    {
        // 破棄も行・範囲単位の適用も「作業ツリー vs インデックス／HEAD」の概念。基準がブランチ／分岐点の
        // ときは存在しないので、ビュー側の表示ごと消す（無効化して押せるのに何も起きない項目にしない）。
        // 判定は GitCompareCapabilities 一箇所（Git パネル側のゲートと同じもの）。
        var capabilities = CompareBase.Capabilities;
        var gitWorkingTree = IsGitMode && !HasGitTarget;
        CanDiscardSelected = gitWorkingTree && capabilities.CanDiscard && SelectedFile?.Entry is not null
            && !IsChapterView;   // 章の本文は複数のファイルの一部なので、どのファイルを破棄するのかが見えない
        // 通しで読んでいる間は行が複数のファイルにまたがるので、行単位のステージ・破棄は出さない（§24.50）。
        CanStageLines = gitWorkingTree && capabilities.CanApplyLines && SupportsLineStaging(SelectedFile) && !IsContinuous;
        CanDiscardLines = CanStageLines;
    }

    partial void OnWhitespaceChanged(DiffWhitespace value)
    {
        OnPropertyChanged(nameof(IsWhitespaceCompare));
        OnPropertyChanged(nameof(IsWhitespaceIgnoreChange));
        OnPropertyChanged(nameof(IsWhitespaceIgnoreAll));
        OnComparisonChanged();
    }

    partial void OnIgnoreLineEndingsChanged(bool value) => OnComparisonChanged();

    private void OnComparisonChanged()
    {
        // パッチの取り方（-b／-w／--ignore-cr-at-eol）が変わるので、覚えている git の出力は使えない。
        _patchCache.Clear();
        OnPropertyChanged(nameof(DiffOptions));
        OnPropertyChanged(nameof(ComparisonLabel));
        ResetChangeCursor();
        _ = LoadAndAutoJumpAsync(SelectedFile);
    }

    partial void OnIsSideBySideChanged(bool value)
    {
        if (_switchingLayout) return;   // 表示形式の 3 択から切り替えている途中（SetLayout が最後にまとめて済ませる）
        OnLayoutChanged();
    }

    /// <summary>差分を読み込み、最初の変更への自動ジャンプを要求する。</summary>
    private async Task LoadAndAutoJumpAsync(DiffFileItem? item, bool autoJump = true)
    {
        if (IsChapterView)
        {
            await Conflict.LoadAsync(null, LoadDiffAsync);
            return;
        }
        await Conflict.LoadAsync(item, LoadDiffAsync);
        if (item is not null && autoJump)
            AutoJumpRequested?.Invoke();
    }

    /// <summary>最後に開いた要求（窓のタブ名をいま見ているものに合わせる——コミット一覧で場所を移ると変わる）。</summary>
    [ObservableProperty] private DiffOpenTarget? _lastTarget;

    /// <summary>いま見ている差分を見せた Claude Code のタブ（「Claude Code に頼む」の宛先）。Claude と関わりが無ければ null。</summary>
    public Guid? ClaudeTabId => LastTarget?.ClaudeTabId;

    /// <summary>
    /// 表示要求（<see cref="DiffOpenTarget"/>）を、この VM の対応する表示へ振り分ける唯一の入口。
    /// ペインの VM と切り離しウィンドウの VM が<b>同じ要求を同じように</b>開けることが要点——
    /// ここが1本でないと「ペインが隠れていたら別ウィンドウ」が出し先ごとに別機能になってしまう。
    /// ペインの表示・フォーカス・窓を開くのは呼び出し側（ShellWindow）の仕事。
    /// </summary>
    public Task ShowAsync(DiffOpenTarget target) => ShowCoreAsync(target, keepShownScope: false);

    /// <param name="keepShownScope">コミット帯の点・場所の段を、新しい範囲が揃うまで出したままにする（帯の中で場所を移るとき）。</param>
    private Task ShowCoreAsync(DiffOpenTarget target, bool keepShownScope)
    {
        // 外から来た要求は、コミット一覧の範囲を作り直す（一覧の中で選び直すのはこの入口を通らない）。
        ResetCommitScope(keepShownScope);
        LastTarget = target;
        switch (target)
        {
            case DiffOpenTarget.CommitScope scope:
                return ShowCommitScopeAsync(scope);
            case DiffOpenTarget.Comparison c:
                ShowComparison(c.Value);
                return Task.CompletedTask;
            case DiffOpenTarget.ComparisonSet set:
                ShowComparisons(set.Values);
                return Task.CompletedTask;
            case DiffOpenTarget.Request request:
                ShowComparisons(request.Values);
                return Task.CompletedTask;
            case DiffOpenTarget.CommitRange r:
                ShowCommitRange(r.FromHash, r.ToHash, r.Label);
                return Task.CompletedTask;
            case DiffOpenTarget.CommitFile f:
                return ShowCommitFileAsync(f.Hash, f.Label, f.Path, f.LineInCommit, f.FromHash);
            case DiffOpenTarget.WorkingTreeFile w:
                return ShowWorkingTreeFileAsync(w.Entry);
            case DiffOpenTarget.CompareBase b:
                ShowCompareBase(b.Selection);
                return Task.CompletedTask;
            case DiffOpenTarget.PointsRange p:
                ShowPointsRange(p);
                _scopeSeed = p;
                return Task.CompletedTask;
            default:
                return Task.CompletedTask;
        }
    }

    /// <summary>
    /// 比較基準に対する作業ツリーの差分を表示する（ワークツリー一覧の「このワークツリーと比較」、
    /// コミットの「作業ツリーと比較」など）。コミット範囲を見ていたら解除する——範囲表示中は
    /// 基準が効かないので、基準だけ書き換えても画面は範囲のままになる。
    /// </summary>
    public void ShowCompareBase(GitCompareBaseSelection selection)
    {
        _loaded = true;
        SetCommitRange(null);
        OnPropertyChanged(nameof(CanOpenCommitInGit));
        GitTargetLabel = "";
        // 基準の切替は Changed 経由でこの VM も読み直す。Git モードへの切替も読み直しを出すので、
        // 二重になった分は RefreshAsync の世代番号が古い方の適用を捨てる。
        CompareBase.Apply(selection);
        UpdateCanDiscard();
        if (!IsGitMode)
            IsGitMode = true;
        else
            _ = RefreshAsync();
    }

    /// <summary>
    /// 2点比較を表示する。ハッシュへの解決（作業ツリーを固める・分岐点）は次の読み込みで行う——
    /// ペインはすぐ出て、長引けば進捗と「中止」が出る。
    /// </summary>
    public void ShowPointsRange(DiffOpenTarget.PointsRange range)
    {
        _loaded = true;
        ForgetReturnableGitTarget();
        SetCommitRange(null);
        PinRangeRepository();
        _pendingRange = range;
        OnPropertyChanged(nameof(CanOpenCommitInGit));
        GitTargetLabel = range.Label;
        ReplaceFileTree(Array.Empty<DiffFileTreeNode>());
        SelectedFile = null;
        EmptyMessage = "";
        UpdateCanDiscard();
        if (!IsGitMode)
            IsGitMode = true;
        else
            _ = RefreshAsync();
    }

    /// <summary>Git コミット範囲の差分を表示する。</summary>
    public void ShowCommitRange(string? fromHash, string toHash, string label)
    {
        _loaded = true;
        ForgetReturnableGitTarget();
        PinRangeRepository();
        SetCommitRange((fromHash, toHash));
        OnPropertyChanged(nameof(CanOpenCommitInGit));
        GitTargetLabel = label;
        UpdateCanDiscard();
        if (!IsGitMode)
            IsGitMode = true;  // OnIsGitModeChanged 経由で更新が走る
        else
            _ = RefreshAsync();
    }

    /// <summary>
    /// エディタの blame クリックから：1コミットの差分を表示し、そのファイルを選択して、
    /// コミット時点の行番号 <paramref name="lineInCommit"/>（新側・1始まり）の行へスクロールする。
    /// ファイルが一致しない（リネーム等）ときは既定の選択、行が差分に見つからないときは
    /// 通常の「最初の変更へ」の自動ジャンプにフォールバックする。
    /// ペインの表示は呼び出し側（ShellWindow）が行う。
    /// </summary>
    public async Task ShowCommitFileAsync(
        string hash, string label, string? filePath, int lineInCommit, string? fromHash = null)
    {
        // マルチルート：filePath が現在の Git 操作対象と違うワークスペースフォルダーに属していたら、
        // そのフォルダーのリポジトリへ切り替えてからコミットを引く（さもないと hash が別リポジトリの
        // ものとして解決され、コミット範囲の変更に一致しない＝下の target が見つからない）。
        if (!string.IsNullOrEmpty(filePath))
            _git.SetActiveRootForPath(filePath);
        _loaded = true;
        ForgetReturnableGitTarget();
        PinRangeRepository();
        SetCommitRange((fromHash, hash));
        OnPropertyChanged(nameof(CanOpenCommitInGit));
        GitTargetLabel = label;
        UpdateCanDiscard();
        if (!IsGitMode)
        {
            // 生成された setter を通すと OnIsGitModeChanged が RefreshAsync を fire-and-forget で
            // 走らせて下の await と競合するため、この変更での自動更新だけ抑止する。
            _suppressModeChangeRefresh = true;
            try
            {
                IsGitMode = true;
            }
            finally
            {
                _suppressModeChangeRefresh = false;
            }
        }
        await RefreshAsync();

        var display = _query.ToDisplayPath(filePath ?? "", _rangeRepository);
        var target = Files.FirstOrDefault(f =>
            string.Equals(f.DisplayPath, display, StringComparison.OrdinalIgnoreCase));
        if (target is null) return;

        _pendingJumpNewLine = lineInCommit;
        _pendingJumpFile = target;
        if (!ReferenceEquals(SelectedFile, target))
            SelectedFile = target;              // OnSelectedFileChanged → 読込 → 自動ジャンプで消費
        else
            await LoadAndAutoJumpAsync(target); // 既に選択済みでも読み直してジャンプさせる
    }

    /// <summary>
    /// サイドバー Git パネルから：作業ツリーの特定ファイルの差分を表示する。
    /// コミット範囲を解除して作業ツリー（Git）モードへ切り替え、一覧を読み直してそのファイルを選択する。
    /// ペインの表示は呼び出し側（ShellWindow）が行う。
    /// </summary>
    /// <remarks>ステージ済み／未ステージのどちらの行から開かれても同じ1項目を選ぶ——差分は HEAD↔作業ツリーの
    /// 1枚で、どこまでステージしたかは行の印で見せる。</remarks>
    public async Task ShowWorkingTreeFileAsync(GitChangeEntry entry)
    {
        _loaded = true;
        SetCommitRange(null);
        GitTargetLabel = "";
        IsGitMode = true;
        UpdateCanDiscard();  // 既に Git モードだと IsGitMode の setter は何も通知しない
        await RefreshAsync();
        SelectedFile = Files.FirstOrDefault(f =>
                string.Equals(f.DisplayPath, entry.Path, StringComparison.OrdinalIgnoreCase))
            ?? SelectedFile;
    }

    // ===== アドホック比較（クリップボード ↔ 選択範囲 など） =====

    /// <summary>ストックした比較。新しいものが先頭。<b>作るたびに積み増し、閉じるまで残る</b>——
    /// 見比べたいものは1件とは限らず（案A・案B・保存前後…）、次の比較を作った瞬間に前のが消えるなら
    /// 「並べて見比べる」ができないため。Git へ切り替えても保持するが、永続化はしない。</summary>
    private readonly List<DiffComparison> _comparisons = new();

    /// <summary>次の <see cref="RefreshAsync"/> で選び直す比較。一覧の項目は更新のたびに作り直されるので、
    /// 「どれを選ぶか」は項目ではなく素材そのもので覚える。</summary>
    private DiffComparison? _pendingCompareSelect;

    /// <summary>今見ている比較（比較モードで、選択中の項目が比較のときだけ）。</summary>
    private DiffComparison? CurrentComparison
        => Source == DiffSource.Compare ? SelectedFile?.Comparison : null;

    /// <summary>今見ている比較があるか（左右入替・比較し直し・閉じるが使えるか）。
    /// 素材は Git へ切り替えても保持するが、<b>今それを見ていない間は false</b>——
    /// git 差分を見ているときに「左右を入れ替える」が押せると、押した瞬間に見ていた差分が消えるため。</summary>
    public bool HasComparison => CurrentComparison is not null;

    /// <summary>差分本体の上に出す「どちらが左でどちらが右か」の帯。比較を見ていなければ空
    /// （空でないと帯が出たままになり、git 差分を別の何かだと名乗ってしまう）。</summary>
    public string CompareCaption => CurrentComparison?.Caption ?? "";

    /// <summary>一覧の見出し。比較モードだけストック数を出す（何件溜まっているかが一目で分かる）。
    /// 変更に含む語で絞っている間は「絞った数／元の数」を添える（§24.85）。</summary>
    public string FileListHeader
    {
        get
        {
            if (IsChapterView) return "";
            // 「変更ファイル」とは書かない（一覧そのものが見えているので言うことが無い）。言うことがあるときだけ並べる。
            var parts = new List<string>(3);
            if (Source == DiffSource.Compare) parts.Add($"比較（{_comparisons.Count}件）");
            if (ActiveChangeFilter is { } term) parts.Add($"「{term}」を含む {Files.Count}/{_unfilteredFileCount}");
            // 何番目のファイルを見ているか。∧∨ はファイルをまたいで進むので、変更の番号だけだと一覧全体のどこにいるかを見失う
            // （本文のツールバーは幅が足りないので、一覧の見出しに置く）。通しで読むときは全ファイルを 1 枚に並べるので出さない。
            if (!IsContinuous && Files.Count > 1 && SelectedFile is { } selected && Files.IndexOf(selected) is >= 0 and var index)
                parts.Add($"ファイル {index + 1}/{Files.Count}");
            // 見た数（§24.107）。見たものが無いうちは何も足さない。
            if (_viewedSummary.Length > 0) parts.Add(_viewedSummary);
            return string.Join("・", parts);
        }
    }

    /// <summary>
    /// 変更に含む語（§24.85・WinMerge 2.16.57 の display line filter）。入れると、追加・削除の行にその語を含むファイルだけを一覧に残し、
    /// 本文（左右並び）ではその語を塗る。比べ方（<see cref="DiffOptions"/>）には触れない。打つたびに読み直さないよう少し待ってから効かせる。
    /// 通しで読む（§24.50）は一覧の全ファイルを並べるので、「この語に触った変更だけを全ファイル分読む」になる。
    /// </summary>
    [ObservableProperty] private string _changeFilter = "";

    /// <summary>効いている絞り込みの語（前後の空白を除く）。空なら null。</summary>
    public string? ActiveChangeFilter => ChangeFilter.Trim() is { Length: > 0 } term ? term : null;

    private int _unfilteredFileCount;
    private int _changeFilterGeneration;

    partial void OnChangeFilterChanged(string value) => _ = ApplyChangeFilterSoonAsync();

    private async Task ApplyChangeFilterSoonAsync()
    {
        var generation = ++_changeFilterGeneration;
        await Task.Delay(300);
        if (generation != _changeFilterGeneration) return;
        OnPropertyChanged(nameof(ActiveChangeFilter));
        await RefreshAsync(force: true);
        OnPropertyChanged(nameof(FileListHeader));
    }

    [RelayCommand]
    private void ClearChangeFilter() => ChangeFilter = "";

    /// <summary>そのファイルの変更（追加・削除の行）に語があるか。パッチは本文の表示と同じ引き方なのでキャッシュがそのまま効く。</summary>
    private async Task<bool> ChangeMatchesAsync(DiffFileItem item, string term)
    {
        try
        {
            if (item.Comparison is { } comparison)
                return DiffChangeFilter.TextsMatch(comparison.LeftText, comparison.RightText, term, DiffOptions);
            if (item.OldContent is not null || item.NewContent is not null)
                return DiffChangeFilter.TextsMatch(item.OldContent ?? "", item.NewContent ?? "", term, DiffOptions);
            return DiffChangeFilter.PatchMatches(await GetPatchTextAsync(item, 3, DiffOptions), term);
        }
        catch (Exception)
        {
            return true;   // 調べられなかったものは隠さない（隠すと「無い」に見える）
        }
    }

    /// <summary>Git の差分を見ている間も比較が残っているか。ヘッダーに Git／比較の切り替えは置かない
    /// （見せるものは開いた側が決める）ので、残っている比較へ戻る口はこれが出す——無いと、Git パネルから
    /// 差分を開いた瞬間に積んだ比較が手の届かないところへ行く。</summary>
    public bool HasStockedComparisons => IsGitMode && _comparisons.Count > 0;

    /// <summary>残っている比較へ戻るボタンの文言（一覧の見出しと同じ「比較（N件）」）。</summary>
    public string StockedComparisonsLabel => $"比較（{_comparisons.Count}件）";

    private void NotifyStockedComparisons()
    {
        OnPropertyChanged(nameof(HasStockedComparisons));
        OnPropertyChanged(nameof(StockedComparisonsLabel));
    }

    /// <summary>Git の差分から、残っている比較の一覧へ戻る。</summary>
    [RelayCommand]
    private void ShowStockedComparisons()
    {
        if (_comparisons.Count == 0) return;
        _pendingCompareSelect ??= _comparisons[0];
        IsCompareMode = true;   // OnSourceChanged 経由で読み直しが走る
    }

    /// <summary>
    /// 任意のテキスト2つを比較して表示する（左＝旧・右＝新）。<b>今ある比較は消さずに積み増す</b>
    /// （設計書 §24.5）。ペインの表示・フォーカスは呼び出し側が行う——「素材を別のペインへ渡す」動線の
    /// 受け口なので、渡す側が見せ方を決める（設計書 §23.3）。
    /// </summary>
    public void ShowComparison(DiffComparison comparison) => StockAndShow(comparison, replacing: null);

    /// <summary>まとまった比較（フォルダー同士の比較の各ファイル、§24.5.3）を、並びを保ったまま先頭へ積み、
    /// 最初の1件を選ぶ。既にある素材は積み直さない。</summary>
    public void ShowComparisons(IReadOnlyList<DiffComparison> comparisons)
    {
        if (comparisons.Count == 0) return;
        var fresh = comparisons.Where(c => !_comparisons.Contains(c)).ToList();
        _comparisons.InsertRange(0, fresh);
        StockAndShow(comparisons[0], replacing: null);
    }

    /// <summary>比較をストックへ入れて、それを選んだ状態で表示する。</summary>
    /// <param name="replacing">作り直し（左右入替・再比較）の元。指定するとその<b>同じ位置</b>へ置き換える
    /// ——先頭へ積み直すと、入れ替えるたびに一覧の中で行が飛んで見失うため。</param>
    private void StockAndShow(DiffComparison comparison, DiffComparison? replacing)
    {
        var slot = replacing is null ? -1 : _comparisons.IndexOf(replacing);
        if (slot >= 0)
            _comparisons.RemoveAt(slot);
        // record の値等価で重複を弾く：同じ素材を二度送っても2行に増やさず、既にある方を選び直す。
        var same = _comparisons.IndexOf(comparison);
        if (same >= 0)
            comparison = _comparisons[same];
        else
            _comparisons.Insert(slot >= 0 ? slot : 0, comparison);

        _pendingCompareSelect = comparison;
        _loaded = true;
        // Source の変更で走る自動更新は抑止して、下の force 付き1回にまとめる
        // （同じ内容の一覧に見えても本文が変わり得るので、こちらは必ず組み直す）。
        _suppressModeChangeRefresh = true;
        try
        {
            Source = DiffSource.Compare;
        }
        finally
        {
            _suppressModeChangeRefresh = false;
        }
        SetStatus("", isError: false);
        NotifyStockedComparisons();
        _ = RefreshAsync(force: true);
    }

    /// <summary>ストックした比較を1件閉じる（一覧から消える。ほかの比較は残る）。</summary>
    [RelayCommand]
    private void CloseComparison(DiffFileItem? item)
    {
        item ??= SelectedFile;
        if (item?.Comparison is not { } comparison) return;
        var index = _comparisons.IndexOf(comparison);
        if (index < 0) return;
        _comparisons.RemoveAt(index);
        // 閉じた位置の次（無ければ手前）へ選択を寄せる＝閉じても一覧の同じあたりを見続けられる。
        _pendingCompareSelect = _comparisons.Count == 0
            ? null
            : _comparisons[Math.Min(index, _comparisons.Count - 1)];
        RefreshAfterComparisonsChanged();
    }

    /// <summary>比較の一覧が変わったあとの読み直し。最後の1件を閉じたら作業ツリーの差分へ戻る——
    /// ヘッダーに Git／比較の切り替えは無いので、空の比較一覧に取り残すとペインの中から戻る手段が無い。</summary>
    private void RefreshAfterComparisonsChanged()
    {
        NotifyStockedComparisons();
        if (_comparisons.Count == 0 && IsCompareMode)
            IsGitMode = true;   // OnSourceChanged 経由で読み直しが走る
        else
            _ = RefreshAsync(force: true);
    }

    /// <summary>ストックした比較をすべて閉じる。</summary>
    [RelayCommand]
    private void CloseAllComparisons()
    {
        if (_comparisons.Count == 0) return;
        _comparisons.Clear();
        _pendingCompareSelect = null;
        RefreshAfterComparisonsChanged();
    }

    private DiffFileList LoadComparison()
        => _comparisons.Count > 0
            ? new DiffFileList(_comparisons.Select(BuildCompareItem).ToList(), "")
            : new DiffFileList(
                Array.Empty<DiffFileItem>(),
                "比較する内容がありません。エディタやターミナルで選択して右クリック →"
                + "「Diff へ送る（クリップボードと比較）」から作れます。");

    private static DiffFileItem BuildCompareItem(DiffComparison comparison)
    {
        var (added, removed) = comparison.Stat ?? DiffUtil.Stat(comparison.LeftText, comparison.RightText);
        return new DiffFileItem
        {
            FullPath = comparison.FilePath,
            DisplayPath = comparison.DisplayPath,
            // 一覧自体が比較モードだと分かるため、各項目で「比較」を繰り返さない。
            Badge = comparison.Badge is { Length: > 0 } badge ? badge : added == 0 && removed == 0 ? "同一" : "",
            Stats = $"+{added} −{removed}",
            Comparison = comparison,
            FileIsLeft = comparison.FileIsLeft,
            OldContent = comparison.LeftText,
            NewContent = comparison.RightText,
        };
    }

    /// <summary>
    /// 一覧で選んでいるファイルの「今のディスク上の内容」をクリップボードと比較する
    /// （Git 差分の一覧から、そのファイルとコピーしてきた案をそのまま突き合わせられる）。
    /// </summary>
    [RelayCommand]
    private async Task CompareFileWithClipboardAsync(DiffFileItem? item)
    {
        item ??= SelectedFile;
        if (item is not { FullPath.Length: > 0 })
        {
            SetStatus("比較できるファイルが選ばれていません。", isError: true);
            return;
        }
        if (ClipboardText.TryGet() is not { } clipboard)
        {
            SetStatus("クリップボードにテキストがありません。", isError: true);
            return;
        }
        string content;
        try
        {
            content = await _files.ReadTextAsync(item.FullPath);
        }
        catch (Exception ex)
        {
            SetStatus($"ファイルを読めませんでした: {ex.Message}", isError: true);
            return;
        }
        ShowComparison(new DiffComparison(
            Path.GetFileName(item.FullPath), content, "クリップボード", clipboard,
            item.FullPath, FileIsLeft: true));
    }

    /// <summary>左右を入れ替えて比較し直す（どちらを「元」と見るかは見ている人が決める）。
    /// 積み増しではなく<b>今見ている比較の置き換え</b>——入れ替えのたびにストックが増えるのは見比べの邪魔。</summary>
    [RelayCommand]
    private void SwapComparison()
    {
        if (CurrentComparison is { } comparison)
            StockAndShow(comparison.Swapped(), replacing: comparison);
    }

    /// <summary>右側だけ今のクリップボードで置き換えて比較し直す（コピーし直したときの一手）。</summary>
    [RelayCommand]
    private void RecompareWithClipboard()
    {
        if (CurrentComparison is not { } comparison) return;
        if (ClipboardText.TryGet() is not { } text)
        {
            SetStatus("クリップボードにテキストがありません。", isError: true);
            return;
        }
        StockAndShow(comparison.WithRight("クリップボード", text), replacing: comparison);
    }

    [RelayCommand]
    private void ClearGitTarget()
    {
        if (!HasGitTarget) return;
        ResetCommitScope();
        // 解決済みの範囲だけを戻り先に残す（解決待ち・失敗の 2 点比較は戻っても同じ所で止まるだけ）。
        if (_commitRange is { } range)
        {
            _returnableGitTarget = new ReturnableGitTarget(
                range, GitTargetLabel, _rangeRepository, SelectedFile?.DisplayPath);
            ReturnableGitTargetLabel = GitTargetLabel;
        }
        SetCommitRange(null);
        OnPropertyChanged(nameof(CanOpenCommitInGit));
        GitTargetLabel = "";
        UpdateCanDiscard();
        _ = RefreshAsync();
    }

    /// <summary>× で外した直前のコミット範囲へ戻る（見ていたファイルも選び直す）。</summary>
    [RelayCommand]
    private async Task ReturnToGitTargetAsync()
    {
        if (_returnableGitTarget is not { } target || HasGitTarget) return;
        ForgetReturnableGitTarget();
        ResetCommitScope();
        _loaded = true;
        _rangeRepository = target.Repository;   // 開いたときのリポジトリへ固定し直す（いま選んでいるものではなく）
        SetCommitRange(target.Range);
        OnPropertyChanged(nameof(CanOpenCommitInGit));
        GitTargetLabel = target.Label;
        UpdateCanDiscard();
        await RefreshAsync();
        if (target.SelectedDisplayPath is { } path
            && Files.FirstOrDefault(f => string.Equals(f.DisplayPath, path, StringComparison.OrdinalIgnoreCase)) is { } file)
            SelectedFile = file;
    }

    [RelayCommand]
    private void OpenCommitInGit()
    {
        if (_commitRange is not { From: null, To: var hash }) return;
        // Git ペインは選んでいるリポジトリでコミットを探すので、範囲のリポジトリへ戻してから渡す。
        if (_rangeRepository is { } repository)
            _git.SetActiveRootForPath(repository);
        CommitOpenInGitRequested?.Invoke(this, hash);
    }

    /// <summary>点の段の「Git で開く」：選んでいるコミット（範囲なら新しい側の端・無ければ範囲の最後のコミット）を Git ペインの履歴で選ぶ。</summary>
    [RelayCommand]
    private void OpenPickedCommitInGit()
    {
        if (_scope is not { } scope) return;
        var picked = IsWholeScopeShown ? null
            : CommitRows.FirstOrDefault(r => r is { IsSelected: true, IsWorking: false, Hash.Length: > 0 })?.Hash;
        IsCommitListOpen = false;
        _git.SetActiveRootForPath(scope.Root);
        CommitOpenInGitRequested?.Invoke(this, picked ?? scope.Tip);
    }

    /// <param name="force">一覧の中身が同じでも組み直す。アドホック比較の作り直しのように、
    /// 見出しが同じまま本文だけ変わり得るときに使う。</param>
    /// <param name="quiet">裏での読み直し（リポジトリが変わった）：長引いても帯を出さない。</param>
    private async Task RefreshAsync(bool force = false, bool quiet = false)
    {
        _loaded = true;
        var refreshGeneration = Interlocked.Increment(ref _refreshGeneration);
        _patchCache.Clear();
        var selectedPath = SelectedFile?.FullPath;
        // 比較はパスを持たないことがあり、同じパスで複数ストックもできるので、選び直しはパスでは引けない。
        var keepComparison = _pendingCompareSelect ?? SelectedFile?.Comparison;

        DiffFileList result;
        if (Source == DiffSource.Compare)
        {
            result = LoadComparison();
        }
        else
        {
            // 作業ツリー（git status）以外は大きなリポジトリで長引き得るので、帯と「中止」を出せるようにする。
            using var busy = !quiet && (HasGitTarget || !CompareBase.IsWorkingTree) ? BeginBusy() : null;
            // 端が作業中の範囲：リポジトリが変わったら作業ツリーを固め直す（固めている途中にまた変わったら、新しく固め直す）。
            if (quiet && _liveRange is { } live && _commitRange is not null)
                _pendingRange = live with { };
            if (_pendingRange is { } pending && !await ResolvePendingRangeAsync(pending, refreshGeneration))
                return;
            if (_rangeFailure is { } failure)
                result = new DiffFileList(Array.Empty<DiffFileItem>(), failure);
            else
                result = await _query.LoadAsync(
                    _commitRange,
                    _commitRange is null ? await CompareBase.ResolveAsync() : null,
                    _rangeRepository);
        }
        // 基準変更などで先行した読み込みが後から完了しても、最新の選択状態を上書きさせない。
        if (refreshGeneration != Volatile.Read(ref _refreshGeneration)) return;
        if (result.IsCanceled && OnCompareCanceled(result.EmptyMessage))
            return;
        _chapterFilesReady = _chapterPlan.Count > 0;
        // この会話のファイルだけにする（札から開いた Claude の変更・§15.4）。語で絞る前に。
        result = ApplySessionFileFilter(result);
        // 変更に含む語で絞る（§24.85）。絞る前の件数は見出しに出す（何件から絞ったかが分からないと、無いのか隠れているのかが分からない）。
        _unfilteredFileCount = result.Items.Count;
        if (ActiveChangeFilter is { } term && result.Items.Count > 0)
        {
            var kept = new List<DiffFileItem>();
            foreach (var candidate in result.Items)
            {
                if (await ChangeMatchesAsync(candidate, term))
                    kept.Add(candidate);
                if (refreshGeneration != Volatile.Read(ref _refreshGeneration)) return;
            }
            result = result with
            {
                Items = kept,
                EmptyMessage = kept.Count == 0 ? $"「{term}」を含む変更はありません（{result.Items.Count} ファイル中）。" : result.EmptyMessage,
            };
        }
        // フラットな Files も画面に並ぶ順（階層なら深さ優先）に揃える——「次／前のファイル」が一覧を上から下へ辿るように。
        var tree = DiffFileTreeNode.Build(result.Items, GroupFilesByFolder);
        var items = DiffFileTreeNode.Leaves(tree).Select(n => n.File!).ToList();
        var emptyMessage = result.EmptyMessage;

        if (!force && DiffSessionQuery.SameFiles(items, Files))
        {
            EmptyMessage = Files.Count > 0 ? "" : emptyMessage;
            // 一覧が同じでも中身は変わり得る（増減の行数が同じ書き換え）。見た印は照らし直す（§24.107）。
            _ = RecheckViewedAsync();
            if (IsChapterView)
                await LoadAndAutoJumpAsync(null);
            else if (IsGitMode && _commitRange is null)
                await Conflict.LoadAsync(SelectedFile, LoadDiffAsync);
            return;
        }
        _pendingCompareSelect = null;

        // 並ぶファイルが同じで、増減の行数・印だけが変わった（Claude や人が書き足している最中）：ツリーを作り直さず行の中身だけ
        // 差し替える。作り直すと一覧が丸ごと出直してチカチカし、スクロールも戻る。
        if (!force && DiffSessionQuery.SamePaths(items, Files))
        {
            ReplaceFilesInPlace(items);
            EmptyMessage = Files.Count > 0 ? "" : emptyMessage;
            UpdateViewedSummary();
            OnPropertyChanged(nameof(FileListHeader));
            _ = RecheckViewedAsync();
            if (IsChapterView) await LoadAndAutoJumpAsync(null);
            return;
        }

        ReplaceFileTree(tree);
        TrackOtherRepositories();
        EnsureCommitRowsLoaded();
        DiffFileItem? reselect = null;
        foreach (var item in items)
        {
            var matches = item.Comparison is { } material
                ? ReferenceEquals(material, keepComparison)
                : selectedPath is not null
                    && string.Equals(item.FullPath, selectedPath, StringComparison.OrdinalIgnoreCase);
            if (matches)
                reselect = item;
        }

        EmptyMessage = Files.Count > 0 ? "" : emptyMessage;
        UpdateViewedSummary();
        OnPropertyChanged(nameof(FileListHeader));
        _ = RecheckViewedAsync();

        _reselectingSameFile = reselect is not null;
        try { SelectedFile = reselect ?? Files.FirstOrDefault(); }
        finally { _reselectingSameFile = false; }
        if (SelectedFile is null)
        {
            DiffRows.Clear();
            SetSideRowsItem(null);
            SetSideShown(DiffShownSides.Both);
            SideRows.Clear();
        }
        if (IsChapterView) await LoadAndAutoJumpAsync(null);
    }

    /// <summary>
    /// 解決待ちの2点比較をハッシュへ解決する。解決できれば以後はコミット範囲として読む。
    /// 解決できない・中止されたら <see cref="_rangeFailure"/> に理由を置く（一覧は空で理由を出し続ける）。
    /// </summary>
    /// <returns>この読み込みを続けてよいか（より新しい読み込みや別の表示に追い越されたら false）。</returns>
    private async Task<bool> ResolvePendingRangeAsync(DiffOpenTarget.PointsRange pending, int refreshGeneration)
    {
        // 同じ比較を解決中の読み込みが既にあればその答えを待つ（作業ツリーを2回固めない）。
        if (!ReferenceEquals(_pendingRangeTaskFor, pending) || _pendingRangeTask is null)
        {
            _pendingRangeTaskFor = pending;
            _pendingRangeTask = RangeGit.ResolveCompareRangeAsync(pending.From, pending.To, pending.FromMergeBase);
        }
        var range = await _pendingRangeTask;
        // 待っている間に別の差分を開いた／同じ比較を読み直しが先に解決したなら、この結果は使わない。
        if (!ReferenceEquals(_pendingRange, pending)) return refreshGeneration == Volatile.Read(ref _refreshGeneration);
        if (range.HasError)
        {
            SetCommitRange(null);
            _rangeFailure = range.Error;
        }
        else
        {
            SetCommitRange((range.FromRef, range.ToRef!));
            if (pending.To.Kind == GitCompareEndpointKind.Worktree || pending.From.Kind == GitCompareEndpointKind.Worktree)
            {
                _liveRange = pending;
                TrackOtherRepositories();   // 選んでいるリポジトリの外（ワークツリー）の書き込みも拾えるように見張る
            }
        }
        OnPropertyChanged(nameof(CanOpenCommitInGit));
        UpdateCanDiscard();
        return true;
    }

    /// <summary>
    /// 比較が中止された。<b>自動の読み直しで同じ重い照会がまた走らないよう</b>表示を片づける：
    /// コミット範囲なら範囲を外して中止の旨を出したままにし、比較基準なら作業ツリー基準へ戻す
    /// （基準は Git パネルと共有なので、パネル側も戻る）。
    /// </summary>
    /// <returns>表示をここで片づけたか（true なら呼び手は一覧を組まない）。</returns>
    private bool OnCompareCanceled(string message)
    {
        if (_commitRange is not null)
        {
            SetCommitRange(null);
            _rangeFailure = message;
            OnPropertyChanged(nameof(CanOpenCommitInGit));
            UpdateCanDiscard();
            ClearFiles(message);
            return true;
        }
        if (!CompareBase.IsWorkingTree)
        {
            SetStatus($"{message}作業ツリーの表示に戻しました。", isError: false);
            CompareBase.ResetToWorkingTree();   // Changed 経由で読み直す
            return true;
        }
        return false;
    }

    private void ClearFiles(string emptyMessage)
    {
        ReplaceFileTree(Array.Empty<DiffFileTreeNode>());
        UpdateViewedSummary();
        EmptyMessage = emptyMessage;
        OnPropertyChanged(nameof(FileListHeader));
        SelectedFile = null;
        DiffRows.Clear();
        SetSideRowsItem(null);
        SetSideShown(DiffShownSides.Both);
        SideRows.Clear();
    }

    // ===== 操作 =====

    [RelayCommand]
    private async Task OpenInEditorAsync(DiffFileItem? item)
    {
        item ??= SelectedFile;
        if (item is null) return;
        if (item.FullPath.Length == 0)
        {
            // アドホック比較で出どころのファイルが無い（クリップボード同士など）。
            SetStatus("この比較には開けるファイルがありません。", isError: true);
            return;
        }
        try { await _editor.OpenFileAsync(item.FullPath); }
        catch (Exception ex) { SetStatus($"エディタで開けませんでした: {ex.Message}", isError: true); }
    }

    /// <summary>差分本体の行に対応するファイル行をエディタで開くよう要求する（ShellWindow が処理）。
    /// 行が特定できないときは行番号 0（ファイルを開くだけ）。</summary>
    public event EventHandler<(string Path, int Line)>? EditorLineOpenRequested;

    /// <summary>
    /// 差分本体の <paramref name="rowIndex"/> 行目（表示中の形式での添字）が指すファイル行をエディタで開く。
    /// 出どころのファイルが無い比較では何もしない。
    /// </summary>
    public void RequestOpenRowInEditor(int rowIndex)
    {
        if (IsContinuous)
        {
            RequestOpenContinuousRowInEditor(rowIndex);
            return;
        }
        if (SelectedFile is not { FullPath.Length: > 0 } item)
        {
            SetStatus("この比較には開けるファイルがありません。", isError: true);
            return;
        }
        var line = IsSideBySide
            ? DiffRowLineMapper.LineForSideRow(SideRows, rowIndex, item.FileIsLeft)
            : DiffRowLineMapper.LineForUnifiedRow(DiffRows, rowIndex, item.FileIsLeft);
        EditorLineOpenRequested?.Invoke(this, (item.FullPath, line));
    }

    /// <summary>
    /// Git 作業ツリー（Current）の変更を破棄する：追跡済みは作業ツリーを復元、未追跡は削除。破壊的。
    /// コミット範囲・比較モードでは呼べない（<see cref="CanDiscardSelected"/> で抑止）。
    /// </summary>
    [RelayCommand]
    private async Task DiscardAsync(DiffFileItem? item)
    {
        item ??= SelectedFile;
        if (item?.Entry is not { } entry || _commitRange is not null) return;

        var detail = entry.IsUntracked ? "未追跡ファイルなので削除されます。" : "作業ツリーの変更が失われます。";
        var answer = Dialogs.Message(
            Application.Current?.MainWindow!,
            $"{item.DisplayPath} の変更を破棄しますか？\n{detail}",
            "変更の破棄", MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (answer != MessageBoxResult.Yes) return;

        // 破棄が成功すると GitService が RepositoryChanged を発火し、一覧は自動で読み直される。
        var result = await _commands.DiscardAsync(item);
        SetStatus(result.Message, !result.Success);
    }

    /// <summary>View（右クリック操作など）からペイン下部の実行結果メッセージを出す。</summary>
    public void SetStatusMessage(string message, bool isError) => SetStatus(message, isError);

    private void SetStatus(string message, bool isError)
    {
        StatusMessage = message;
        StatusIsError = isError;
    }
}
