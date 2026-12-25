using System.Collections.ObjectModel;
using System.Windows.Data;
using sk0ya.Loomo.Core.Git;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.Services;

namespace sk0ya.Loomo.App.ViewModels;

/// <summary>Git コミット履歴のページング、スコープ、絞り込み、選択詳細を管理する。</summary>
public sealed partial class GitHistoryViewModel : ObservableObject
{
    private const int PageSize = 200;

    /// <summary>検索語を打っている間に git を毎打鍵で走らせないための待ち（ミリ秒）。</summary>
    private const int RequeryDebounceMs = 300;

    public const string AllAuthorsLabel = "（すべての作者）";
    private readonly GitSessionQuery _query;
    private string? _branch;
    private string? _path;
    /// <summary>パス絞り込みの対象がファイルか（<c>--follow</c> はファイル1件でしか使えない）。</summary>
    private bool _pathIsFile;
    /// <summary>選んだ行の履歴（§24.38）の範囲（1 始まり・両端を含む）。null ならファイル全体。</summary>
    private (int Start, int End)? _lineRange;
    private int _loadedCommitCount;
    private CommitLogFilter _parsedFilter = CommitLogFilter.Parse(null);

    /// <summary>作者ドロップダウンの選択肢。読み込んだページで見かけた作者を<b>足していく</b>
    /// （絞り込み中は一覧がその作者だけになるので、そのつど作り直すと選択肢が1件に痩せてしまう）。</summary>
    private readonly SortedSet<string> _knownAuthors = new(StringComparer.CurrentCultureIgnoreCase);

    /// <summary>絞り込みの再問い合わせ世代。打鍵ごとの遅延実行のうち最新だけを通す。</summary>
    private int _requeryGeneration;

    /// <summary>一覧読み込みの世代。追い越された古い読み込みの結果を捨てるための番号。</summary>
    private int _loadGeneration;

    /// <summary>まとめて絞り込みを書き換えている間（＝自分で読み直す側）だけ立てる抑止旗。</summary>
    private bool _suppressRequery;

    /// <summary>進行中の追加読み込み。同時に呼ばれたら新しく走らせず、これに相乗りする。</summary>
    private Task<bool>? _loadingMore;

    [ObservableProperty] private GitLogRow? _selectedLogRow;

    /// <summary>選択コミットの生の詳細（<c>git show --numstat</c>）。ここが唯一の入口で、
    /// コメント（<see cref="CommitMessage"/>）と変更ファイル一覧（<see cref="CommitFiles"/>）は
    /// この1本から派生させる。</summary>
    [ObservableProperty] private string _commitDetail = "";

    /// <summary>コミットのコメント（件名＋本文）と、その下に1行でまとめた素性。ファイル一覧は含まない。</summary>
    [ObservableProperty] private string _commitMessage = "";

    /// <summary>変更ファイル一覧の見出しに出す「N ファイル +A -D」。</summary>
    [ObservableProperty] private string _commitFileSummary = "";
    [ObservableProperty] private bool _isPathScoped;
    [ObservableProperty] private string _pathScopeLabel = "";
    [ObservableProperty] private bool _isLogScoped;
    /// <summary>一覧を絞っているブランチ名（一覧見出しのチップに出す）。絞っていなければ空。</summary>
    [ObservableProperty] private string _scopedBranchLabel = "";
    [ObservableProperty] private string _logFilter = "";
    [ObservableProperty] private IReadOnlyList<string> _authorOptions = new[] { AllAuthorsLabel };
    [ObservableProperty] private string _authorSelection = AllAuthorsLabel;
    [ObservableProperty] private DateTime? _dateFrom;
    [ObservableProperty] private DateTime? _dateTo;
    [ObservableProperty] private bool _hasMoreLog;
    [ObservableProperty] private bool _isLoadingMoreLog;

    /// <summary>パス絞り込み中のリポジトリルート基準パス（"/" 区切り）。絞っていなければ null。</summary>
    public string? ScopedPath => _path;

    /// <summary>絞り込み中のパスがファイル（＝そのコミット時点の中身を引ける対象）か。</summary>
    public bool IsFileScoped => _pathIsFile && _path is { Length: > 0 };

    public ObservableCollection<GitLogRow> LogRows { get; } = new();

    /// <summary>選択コミットの変更ファイル一覧（フォルダ構造つき）。最上位ノードだけを持つ。</summary>
    public ObservableCollection<CommitFileNode> CommitFiles { get; } = new();

    public System.ComponentModel.ICollectionView LogView { get; }
    private string? EffectiveAuthor => string.IsNullOrEmpty(AuthorSelection)
        || AuthorSelection == AllAuthorsLabel ? null : AuthorSelection;
    public bool HasActiveFilters => !_parsedFilter.IsEmpty || EffectiveAuthor is not null
        || DateFrom.HasValue || DateTo.HasValue;

    /// <summary>
    /// 絞り込み帯を利用者が開いているか（一覧見出しの 🔍 か <c>/</c>）。帯はふだん畳んでおき、一覧に高さを回す。
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLogFilterBarVisible))]
    private bool _isLogFilterBarOpen;

    /// <summary>
    /// 絞り込み帯を出すか。<b>効いている絞り込みがある間は開閉に関係なく出し続ける</b>——畳んだ拍子に
    /// 効いている条件ごと見えなくなると、一覧が欠けている理由が画面から消える（§24.15 でヘッダーの
    /// 切り落としが起こしたのと同じ失敗）。
    /// </summary>
    public bool IsLogFilterBarVisible => IsLogFilterBarOpen || HasActiveFilters;

    public GitHistoryViewModel(GitSessionQuery query)
    {
        _query = query;
        LogView = CollectionViewSource.GetDefaultView(LogRows);
        LogView.Filter = FilterLogRow;
    }

    partial void OnLogFilterChanged(string value)
    {
        _parsedFilter = CommitLogFilter.Parse(value);
        RefreshView();
        // 打鍵のたびに git を起こさない。押し下げた条件で読み直すのは手が止まってから。
        ScheduleRequery(RequeryDebounceMs);
    }
    partial void OnAuthorSelectionChanged(string value)
    {
        RefreshView();
        ScheduleRequery(0);
    }
    partial void OnDateFromChanged(DateTime? value)
    {
        RefreshView();
        ScheduleRequery(0);
    }
    partial void OnDateToChanged(DateTime? value)
    {
        RefreshView();
        ScheduleRequery(0);
    }

    /// <summary>
    /// 絞り込みが変わったので git へ問い合わせ直す。<b>クライアント側の篩だけでは足りない</b>——
    /// 読み込み済みのページの外にある古いコミットは、何を打っても出てこないため
    /// （<see cref="CommitLogFilter.ApplyTo"/> が git の <c>--author</c>/<c>--grep</c>/<c>--since</c> へ翻訳する）。
    /// 直前の予約は世代で無効化するので、連打しても最後の1回だけが走る。
    /// </summary>
    private async void ScheduleRequery(int delayMilliseconds)
    {
        // 世代は<b>抑止中でも</b>進める。ここで進めないと、打鍵で予約済みの読み直しが
        // 「絞り込みを落として自分で読む」経路（コミットへ手繰る等）を追い越して後から走り、
        // せっかく着地した選択を消してしまう——抑止旗の目的そのものが破れる。
        var generation = ++_requeryGeneration;
        if (_suppressRequery) return;
        try
        {
            // 遅延なしでも一度は手放す。プロパティのセッターから同期的に git を起こすと、
            // まとめて書き換えている途中の半端な条件で読み直しが走る。
            if (delayMilliseconds > 0)
                await Task.Delay(delayMilliseconds);
            else
                await Task.Yield();
            if (generation != _requeryGeneration) return;
            // 明示的な ReloadAsync が先に始まっていた場合は、その再読込が
            // 予約処理を無効化している。ここでは世代を進めず、同じ一覧へ
            // 追記する通常の再読込だけを実行する。
            await ReloadCoreAsync();
        }
        catch (Exception)
        {
            // 絞り込みの読み直しが失敗しても一覧は前の内容のまま残す（例外で落とさない）。
        }
    }

    /// <summary>生の詳細が変わったら、コメントとフォルダ構造つきの変更ファイル一覧へ組み直す。</summary>
    partial void OnCommitDetailChanged(string value)
    {
        // 空にされた（一覧の消去・選択なし）なら、次に同じコミットを選んだときも読み直す。
        if (value.Length == 0) _detailKey = null;

        var summary = CommitSummary.Parse(value);
        CommitMessage = summary.Header;

        CommitFiles.Clear();
        foreach (var node in CommitFileNode.Build(summary.Files))
            CommitFiles.Add(node);

        if (summary.Files.Count == 0)
        {
            CommitFileSummary = "";
            return;
        }
        var added = summary.Files.Sum(f => f.Added ?? 0);
        var deleted = summary.Files.Sum(f => f.Deleted ?? 0);
        CommitFileSummary = $"{summary.Files.Count} ファイル  +{added} -{deleted}";
    }

    partial void OnSelectedLogRowChanged(GitLogRow? value)
    {
        RefreshDetail();
        if (IsRouteActive && value?.Hash is not null) RebuildRoute(raiseGraphChanged: true);
    }

    // ---- 詳細の対象（1コミット／選択した複数コミット） ----

    /// <summary>一覧で選んでいるコミット（複数選択）。ListView の SelectedItems は束縛できないので
    /// ビューが <see cref="SetSelectedCommits"/> で渡す。</summary>
    private IReadOnlyList<GitLogRow> _selectedCommits = Array.Empty<GitLogRow>();

    /// <summary>詳細読み込みの世代。選択を素早く動かしたとき、追い越された古い結果で上書きしないための番号。</summary>
    private int _detailGeneration;

    /// <summary>いま詳細に出している対象（同じ対象の読み直しを省くための鍵）。</summary>
    private string? _detailKey;

    /// <summary>
    /// 2件以上選んでいるときの範囲（最古の親 → 最新）。詳細の変更ファイル一覧も、そこからの
    /// ファイル単位の差分も<b>この1本</b>から引く——一覧と差分で範囲が食い違わないように。
    /// 1件以下なら null（＝ <see cref="SelectedLogRow"/> 1コミットの詳細）。
    /// </summary>
    public GitCommitSelectionRange? SelectedRange { get; private set; }

    /// <summary>一覧の選択が変わった（ビューから）。2件以上なら選んだコミットぶんの詳細に切り替える。</summary>
    public void SetSelectedCommits(IReadOnlyList<GitLogRow> rows)
    {
        _selectedCommits = rows.Where(r => r.Hash is not null).ToList();
        RefreshDetail();
    }

    private void RefreshDetail()
    {
        // 単一選択の行（SelectedLogRow）が複数選択の外に出ていたら、複数選択の方が古い。
        IReadOnlyList<GitLogRow> commits = _selectedCommits.Count > 1
            && (SelectedLogRow is null || _selectedCommits.Contains(SelectedLogRow))
            ? OrderNewestFirst(_selectedCommits)
            : Array.Empty<GitLogRow>();
        SelectedRange = commits.Count > 1 ? GitCommitSelectionRange.From(commits) : null;

        var key = SelectedRange is { } range
            ? $"{range.FromHash}..{range.ToHash}|{string.Join(',', commits.Select(c => c.Hash))}"
            : SelectedLogRow?.Hash;
        if (key is null || key == _detailKey) return;
        _detailKey = key;
        var generation = ++_detailGeneration;
        _ = SelectedRange is { } r ? LoadRangeDetailAsync(r, commits, generation)
            : LoadDetailAsync(SelectedLogRow!.Hash!, generation);
    }

    /// <summary>一覧の並び（新しい順）に揃える。SelectedItems は選んだ順なので当てにならない。
    /// 一覧に無い行（読み直しで入れ替わった直後など）は渡された順のまま後ろへ。</summary>
    private List<GitLogRow> OrderNewestFirst(IReadOnlyList<GitLogRow> rows)
        => rows.Select((row, i) => (row, i, index: LogRows.IndexOf(row)))
            .OrderBy(x => x.index < 0 ? int.MaxValue : x.index).ThenBy(x => x.i)
            .Select(x => x.row).ToList();

    [RelayCommand]
    private void ClearLogFilters()
    {
        ClearFilters(requery: true);
        // 「全部外す」は帯を出しておく理由も無くなる。開いたまま残すと空の帯が高さを取り続ける。
        IsLogFilterBarOpen = false;
    }

    /// <summary>
    /// 絞り込みを全部落とす。<paramref name="requery"/> が false なら読み直しを予約しない
    /// ——呼び出し側が自分でページを読み直している最中（コミットを手繰る途中）に、
    /// 裏で並行して読み直しが走ると一覧が入れ替わって選択が迷子になるため。
    /// </summary>
    private void ClearFilters(bool requery) => Batch(requery, () =>
    {
        LogFilter = "";
        AuthorSelection = AllAuthorsLabel;
        DateFrom = null;
        DateTo = null;
    });

    [RelayCommand]
    private void ClearDateFilter() => Batch(requery: true, () =>
    {
        DateFrom = null;
        DateTo = null;
    });

    /// <summary>
    /// 複数の絞り込みをまとめて書き換える。1つずつ読み直すと<b>半端な条件の git を何本も起こす</b>
    /// （✕ で4つ落とすと3本走る）ので、書き換えの間は抑止して最後に1回だけ予約する。
    /// <paramref name="requery"/> が false なら予約もしない——呼び出し側が自分で読み直す場合。
    /// </summary>
    private void Batch(bool requery, Action assign)
    {
        _suppressRequery = true;
        try { assign(); }
        finally { _suppressRequery = false; }
        if (requery) ScheduleRequery(0);
    }

    [RelayCommand]
    private Task ClearPathScope()
    {
        ResetPathScope();
        return ReloadAsync();
    }

    /// <summary>
    /// 一覧を読み直す。<b>読み込みは重なりうる</b>——絞り込みの再問い合わせ・リポジトリ変更の通知・
    /// スコープ切替がそれぞれ独立に呼ぶので、素直に書くと2本が同じ一覧へ追記して<b>行が二重に出る</b>。
    /// 世代で番をして、追い越された古い読み込みは結果ごと捨てる。
    /// 一覧を空にするのも git から返ってきた後（先に消すと読み込みのたびに一瞬空になる）。
    /// </summary>
    public Task ReloadAsync()
    {
        // LogFilter のデバウンス再読込と、呼び出し側が明示する再読込が
        // 競合すると、古いリクエストが新しい一覧を無効化して空表示を残す。
        // 明示側を優先するため、予約側の世代をここで進める。
        _requeryGeneration++;
        return ReloadCoreAsync();
    }

    private async Task ReloadCoreAsync()
    {
        var generation = ++_loadGeneration;
        var selectedHash = SelectedLogRow?.Hash;
        var page = await _query.GetLogPageAsync(BuildQuery(0));
        if (generation != _loadGeneration) return;

        LogRows.Clear();
        _loadedCommitCount = 0;
        SelectedLogRow = ApplyPage(page, selectedHash);
        if (SelectedLogRow is null) CommitDetail = "";
        UpdateAuthorOptions();
        await RefreshBranchOwnAsync(generation);
    }

    // ===== コミットのビルド（CI）の印（§24.93） =====

    /// <summary>ハッシュ → 印（✓ ✗ ◌）。§24.76 の印と同じく、行は値で比べる record なので行には持たせずセルが引く。</summary>
    [ObservableProperty] private IReadOnlyDictionary<string, string> _buildMarks = new Dictionary<string, string>();

    /// <summary>ハッシュ → 印に添える説明（実行ごとに 1 行）。</summary>
    [ObservableProperty] private IReadOnlyDictionary<string, string> _buildToolTips = new Dictionary<string, string>();

    private IReadOnlyDictionary<string, CommitBuildSummary> _builds = new Dictionary<string, CommitBuildSummary>();

    /// <summary>印を押した：その実行のページを開いてほしい。</summary>
    public event Action<string>? BuildOpenRequested;

    /// <summary>ビルドの様子を差し替える。同じなら差し替えない（行の再描画を起こさない）。</summary>
    public void SetBuilds(IReadOnlyDictionary<string, CommitBuildSummary> builds)
    {
        var marks = builds.ToDictionary(kv => kv.Key, kv => CommitBuildMarks.Mark(kv.Value.State), StringComparer.OrdinalIgnoreCase);
        var tips = builds.ToDictionary(kv => kv.Key, kv => CommitBuildMarks.Describe(kv.Value), StringComparer.OrdinalIgnoreCase);
        _builds = builds;
        if (marks.Count == BuildMarks.Count && marks.All(kv => BuildMarks.TryGetValue(kv.Key, out var m) && m == kv.Value)
            && tips.All(kv => BuildToolTips.TryGetValue(kv.Key, out var t) && t == kv.Value))
            return;
        BuildMarks = marks;
        BuildToolTips = tips;
    }

    /// <summary>行の印を押した（ハッシュ）。開く先が無ければ何もしない。</summary>
    public void OpenBuild(string? hash)
    {
        if (hash is not null && _builds.TryGetValue(hash, out var summary) && summary.Url is { } url)
            BuildOpenRequested?.Invoke(url);
    }

    // ===== このブランチで入れたコミット（§24.76） =====

    /// <summary>いまのブランチが既定ブランチから分かれて入れたコミット（ハッシュ → 行の印）。行は値で比べる record なので
    /// 行には持たせず、ここに持ってセルが引く（<c>DictionaryLookup</c>）。</summary>
    [ObservableProperty] private IReadOnlyDictionary<string, string> _branchOwnMarks = new Dictionary<string, string>();

    /// <summary>印の基準（「origin/main から分かれて入れたコミット」の origin/main）。印が無ければ null。</summary>
    [ObservableProperty] private string? _branchOwnBase;

    /// <summary>このブランチで入れたコミットの数（右クリックの見出しに出す）。</summary>
    public int BranchOwnCount => BranchOwnMarks.Count;

    /// <summary>このブランチで入れたコミットを一覧で選んでほしい（ListView の複数選択は束縛できないのでビューが選ぶ）。</summary>
    public event Action<IReadOnlyList<GitLogRow>>? SelectRowsRequested;

    private async Task RefreshBranchOwnAsync(int generation)
    {
        IReadOnlyList<string> hashes;
        string? baseRef;
        try
        {
            (baseRef, hashes) = await _query.GetBranchOwnCommitsAsync();
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.IO.IOException)
        {
            (baseRef, hashes) = (null, Array.Empty<string>());
        }
        if (generation != _loadGeneration) return;
        var marks = GitBranchOwnCommits.Marks(hashes);
        if (marks.Count == BranchOwnMarks.Count && marks.Keys.All(BranchOwnMarks.ContainsKey) && baseRef == BranchOwnBase)
            return;   // 同じなら差し替えない（行の再描画を起こさない）
        BranchOwnMarks = marks;
        BranchOwnBase = marks.Count == 0 ? null : baseRef;
        OnPropertyChanged(nameof(BranchOwnCount));
    }

    /// <summary>このブランチで入れたコミットを選ぶ（選べば複数コミットの詳細＝まとめた変更が出る）。まだ読み込んでいない古いものは
    /// ページを読み足して届くまで手繰る（上限つき）。</summary>
    [RelayCommand]
    private async Task SelectBranchOwnCommitsAsync()
    {
        if (BranchOwnMarks.Count == 0) return;
        for (var pages = 0; pages < 20 && HasMoreLog
             && LogRows.Count(r => r.Hash is { } h && BranchOwnMarks.ContainsKey(h)) < BranchOwnMarks.Count; pages++)
        {
            if (!await LoadMoreAsync()) break;
        }
        var rows = LogRows.Where(r => r.Hash is { } h && BranchOwnMarks.ContainsKey(h)).ToList();
        if (rows.Count > 0)
            SelectRowsRequested?.Invoke(rows);
    }

    /// <summary>次のページを足す。<b>一覧が伸びたかどうかを返す</b>——呼び直しても進まない状態
    /// （もう無い／読み直しに追い越された）を呼び出し側が見分けられないと、
    /// 「見つかるまで読み進める」側が終わらない輪に入る（<see cref="SelectLoadedOrOlderAsync"/>）。
    ///
    /// <para>既に走っている読み込みがあれば<b>それに相乗りする</b>。以前はここで即 return して
    /// いたが、そうすると一覧のスクロール（撃ちっぱなしの <c>LoadMoreAsync</c>）の最中に
    /// 「そのコミットまで手繰る」が始まったとき、戻り先が同期完了になって <c>await</c> が
    /// UI スレッドを譲らず、走っている読み込みの続きが永久に走れない＝画面ごと固まっていた。</para></summary>
    public Task<bool> LoadMoreAsync()
    {
        if (_loadingMore is { } running) return running;
        if (!HasMoreLog) return Task.FromResult(false);
        var task = LoadMoreCoreAsync();
        // 同期で終わっていたら finally が先に走って片付け済み。完了済みの Task を覚え込ませると
        // 以降ずっとそれを返して、二度と読み進まなくなる。
        if (!task.IsCompleted) _loadingMore = task;
        return task;
    }

    private async Task<bool> LoadMoreCoreAsync()
    {
        IsLoadingMoreLog = true;
        try
        {
            var generation = _loadGeneration;
            var before = LogRows.Count;
            var page = await _query.GetLogPageAsync(BuildQuery(_loadedCommitCount));
            // 読み込み中に読み直しが始まっていたら、この続きはもう別の一覧のもの
            if (generation != _loadGeneration) return false;
            ApplyPage(page, SelectedLogRow?.Hash);
            UpdateAuthorOptions();
            return LogRows.Count > before;
        }
        finally
        {
            _loadingMore = null;
            IsLoadingMoreLog = false;
        }
    }

    public Task ShowBranchAsync(GitBranchInfo branch)
    {
        _branch = branch.Name;
        ScopedBranchLabel = branch.Name;
        IsLogScoped = true;
        _knownAuthors.Clear();
        return ReloadAsync();
    }

    public Task ShowAllBranchesAsync()
    {
        _branch = null;
        ScopedBranchLabel = "";
        IsLogScoped = false;
        _knownAuthors.Clear();
        return ReloadAsync();
    }

    /// <summary>
    /// パス（ファイル／フォルダー）の履歴に絞る。ファイルなら <c>--follow</c> でリネームを追う
    /// ——追わないと「名前を変えた日」で履歴がぷつりと切れて、それ以前が無かったことになる。
    /// <paramref name="selectHash"/> 指定時は絞り込みを落としてから読む（その1件へ確実に着地させるため）。
    /// </summary>
    public async Task ShowPathAsync(string root, string fullPath, string? selectHash = null,
        (int Start, int End)? lineRange = null)
    {
        _path = Path.GetRelativePath(root, fullPath).Replace('\\', '/');
        _pathIsFile = File.Exists(fullPath);
        _lineRange = _pathIsFile ? lineRange : null;
        PathScopeLabel = _lineRange is { } range
            ? range.Start == range.End ? $"{_path}:{range.Start}" : $"{_path}:{range.Start}-{range.End}"
            : _path;
        IsPathScoped = true;
        _knownAuthors.Clear();
        if (!string.IsNullOrWhiteSpace(selectHash)) ClearFilters(requery: false);
        await ReloadAsync();
        if (!string.IsNullOrWhiteSpace(selectHash)) await SelectLoadedOrOlderAsync(selectHash);
    }

    public async Task SelectCommitAsync(string hash)
    {
        await ReloadWholeLogAsync();
        await SelectLoadedOrOlderAsync(hash);
    }

    /// <summary>渡したコミットを一覧で選ぶ（Claude の変更の札の「Git」・§15.4）。2 つ以上なら複数選択で、詳細はまとめた変更になる。
    /// まだ読み込んでいない古いものはページを読み足して手繰る（上限つき）。選べた数を返す（履歴に無いものは数えない）。</summary>
    public async Task<int> SelectCommitsAsync(IReadOnlyList<string> hashes)
    {
        if (hashes.Count == 0) return 0;
        await ReloadWholeLogAsync();
        var rows = FindCommitRows(hashes);
        for (var pages = 0; pages < 20 && rows.Count < hashes.Count && HasMoreLog; pages++)
        {
            if (!await LoadMoreAsync()) break;
            rows = FindCommitRows(hashes);
        }
        if (rows.Count == 0) return 0;
        if (rows.Any(row => !LogView.Contains(row))) ClearFilters(requery: false);
        if (rows.Count == 1)
            SelectedLogRow = rows[0];
        else
            SelectRowsRequested?.Invoke(rows);
        return rows.Count;
    }

    /// <summary>ブランチ・パスの限定と絞り込みを外して、全体の一覧を読み直す（特定のコミットへ着地させる前に）。</summary>
    private Task ReloadWholeLogAsync()
    {
        _branch = null;
        ScopedBranchLabel = "";
        IsLogScoped = false;
        ResetPathScope();
        // 絞り込みが残っていると git 側が篩ってしまい、目的のコミットまで手繰れない。
        ClearFilters(requery: false);
        return ReloadAsync();
    }

    /// <summary>一覧に読み込んである行のうち、渡したコミットのもの（一覧の順＝新しい順）。</summary>
    private List<GitLogRow> FindCommitRows(IReadOnlyList<string> hashes)
    {
        var sought = new HashSet<string>(hashes.Select(h => h.Trim()), StringComparer.OrdinalIgnoreCase);
        return LogRows.Where(row => row is { IsCommit: true, Hash: { } hash } && sought.Contains(hash)).ToList();
    }

    public void Clear()
    {
        LogRows.Clear();
        RebuildGraph();
        _knownAuthors.Clear();
        UpdateAuthorOptions();
        CommitDetail = "";
        ResetPathScope();
    }

    public void ResetPathScope()
    {
        _path = null;
        _pathIsFile = false;
        _lineRange = null;
        IsPathScoped = false;
        PathScopeLabel = "";
    }

    /// <summary>
    /// 今の絞り込みを git の引数へ翻訳する。作者ドロップダウン・日付ピッカー・検索式の
    /// 押し下げ可能な部分（<see cref="CommitLogFilter.ApplyTo"/>）が合流する唯一の場所。
    /// </summary>
    private GitLogQuery BuildQuery(int skip)
    {
        var query = new GitLogQuery
        {
            BranchRef = _branch,
            Limit = PageSize,
            Skip = skip,
            PathFilter = _path,
            FollowRenames = _pathIsFile,
            LineRange = _lineRange,
            Authors = EffectiveAuthor is { } author ? new[] { author } : Array.Empty<string>(),
            Since = ToDateOnly(DateFrom),
            Until = ToDateOnly(DateTo),
        };
        return _parsedFilter.ApplyTo(query);
    }

    private static DateOnly? ToDateOnly(DateTime? value) =>
        value is { } date ? DateOnly.FromDateTime(date) : null;

    /// <summary>読み込んだページを一覧へ足す（UI スレッド上の同期処理）。戻り値は再選択すべき行。</summary>
    private GitLogRow? ApplyPage(IReadOnlyList<GitLogRow> page, string? reselectHash)
    {
        var count = 0;
        GitLogRow? reselect = null;
        foreach (var row in page)
        {
            LogRows.Add(row);
            if (row.IsCommit) { count++; _loadedCommitCount++; }
            if (reselectHash is not null && row.Hash == reselectHash) reselect = row;
        }
        HasMoreLog = count >= PageSize;
        RebuildGraph();
        return reselect;
    }

    /// <summary>行ごとのグラフ（<see cref="LogRows"/> と同じ並び・同じ件数）。</summary>
    public IReadOnlyList<GitGraphRow> Graph { get; private set; } = Array.Empty<GitGraphRow>();

    /// <summary>グラフ列の幅を決める最大レーン数。行ごとの実幅で描くと、枝の増減で件名の左端が
    /// ガタガタ動いて読めない。</summary>
    [ObservableProperty] private int _graphLaneCount;

    /// <summary>
    /// グラフを出してよいか。<b>絞り込み中は出さない</b>——レーンは「一覧の並びで隣り合う行が
    /// 親子である」ことを前提に繋いでいるので、間引かれた一覧の上では線が嘘になる
    /// （git 自身も絞り込みでは履歴を単純化して見せる）。
    /// </summary>
    public bool ShowGraph => !HasActiveFilters;

    private void RebuildGraph()
    {
        Graph = GitCommitGraph.Build(LogRows);
        GraphLaneCount = Graph.Count == 0 ? 0 : Graph.Max(row => row.LaneCount);
        // ページを足すと上りの行き先（先端）や下りの系譜が伸びるので、経路も組み直す。
        RebuildRoute(raiseGraphChanged: false);
        GraphChanged?.Invoke(this, EventArgs.Empty);
    }

    // ---- 経路（グラフのコミットを押したときの強調） ----

    /// <summary>経路表示中か。<b>表示中は選択に追従する</b>——矢印キーで1行ずつ動かしながら
    /// 「このコミットはどのマージで入ったか」を順に見ていける。</summary>
    [ObservableProperty] private bool _isRouteActive;

    /// <summary>いま強調している経路。表示していない・絞り込み中（グラフ自体を出さない）は null。</summary>
    public GitCommitRoute? Route { get; private set; }

    /// <summary>経路の道のりを文字にしたもの（押したコミット → 取り込んだマージ → 先端、の順）。
    /// 一覧の上に帯を常設すると一覧を押し下げて邪魔なので、グラフのツールチップで出す。経路が無ければ null。</summary>
    public string? RouteSummary { get; private set; }

    /// <summary>
    /// グラフが押された。経路を出していなければ出し、押したのが今の経路の起点そのものなら畳む
    /// （同じ丸をもう一度押す＝やめる、が一番手近な閉じ方）。
    /// </summary>
    public void ToggleRouteFrom(GitLogRow row)
    {
        if (row.Hash is null) return;
        if (IsRouteActive && Route?.Focus == row.Hash)
        {
            ClearRoute();
            return;
        }
        IsRouteActive = true;
        // 選択の変更（＝OnSelectedLogRowChanged）でも組み直されるが、同じ行を押したときは
        // 変更が起きないので自分で組む。
        RebuildRoute(raiseGraphChanged: true, focus: row.Hash);
    }

    [RelayCommand]
    private void ClearRoute()
    {
        IsRouteActive = false;
        RebuildRoute(raiseGraphChanged: true);
    }

    private void RebuildRoute(bool raiseGraphChanged, string? focus = null)
    {
        focus ??= Route?.Focus is { } current && SelectedLogRow?.Hash is null ? current : SelectedLogRow?.Hash;
        Route = IsRouteActive && ShowGraph && focus is not null ? GitCommitRoute.Build(LogRows, focus) : null;

        RouteSummary = Route is { } route ? DescribeRoute(route) : null;
        OnPropertyChanged(nameof(Route));
        OnPropertyChanged(nameof(RouteSummary));
        if (raiseGraphChanged) GraphChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>下（押したコミット）から上（先端）へ＝取り込まれた順に1行ずつ。</summary>
    private string DescribeRoute(GitCommitRoute route)
    {
        var lines = new List<string> { "経路" };
        lines.Add(Line("●", route.Focus, withRef: false));
        foreach (var step in route.Merges.Reverse())
            lines.Add(Line("⑂", step.Hash, withRef: false));
        if (route.Tip is { } tip && tip != route.Focus)
            lines.Add(Line("◆", tip, withRef: true));
        return string.Join(Environment.NewLine, lines);

        string Line(string mark, string hash, bool withRef)
        {
            var row = FindCommitRow(hash);
            var shortHash = row?.ShortHash ?? hash[..Math.Min(7, hash.Length)];
            // 先端は参照名で呼ぶ（main のような名前の方が通じる）。
            var refName = withRef
                ? row?.RefLabels.FirstOrDefault(label => label.Kind != GitRefKind.Head)?.Name
                : null;
            return refName is { Length: > 0 } name
                ? $"{mark} {name}  ({shortHash})"
                : $"{mark} {shortHash}  {row?.Subject}".TrimEnd();
        }
    }

    // ---- グラフ列の幅 ----

    /// <summary>グラフ列の幅の上限（px）。null は「全レーンが収まる幅」。マージが増えて枝が横へ
    /// 広がりすぎたときに件名の場所を取り返すためのつまみ。</summary>
    [ObservableProperty] private double? _graphWidth;

    partial void OnGraphWidthChanged(double? value) => GraphChanged?.Invoke(this, EventArgs.Empty);

    /// <summary>グラフを組み直した（ビューは行の描画を更新する）。</summary>
    public event EventHandler? GraphChanged;

    /// <summary>一覧の <paramref name="index"/> 行目のグラフ。範囲外・絞り込み中は null。</summary>
    public GitGraphRow? GraphAt(int index) =>
        ShowGraph && index >= 0 && index < Graph.Count ? Graph[index] : null;

    private async Task SelectLoadedOrOlderAsync(string hash)
    {
        var target = FindCommitRow(hash);
        // 進まなくなったら抜ける。HasMoreLog だけで回すと、読み込みが進まない状態
        // （読み直しに追い越された等）でそのまま回り続ける。
        while (target is null && HasMoreLog && await LoadMoreAsync())
            target = FindCommitRow(hash);
        if (target is null) return;
        // 既に手元にある行なので、読み直さずに篩だけ外して見えるようにする
        // （ここで読み直すと、この後の選択が入れ替わった一覧の上で迷子になる）。
        if (!LogView.Contains(target)) ClearFilters(requery: false);
        SelectedLogRow = target;
    }

    private GitLogRow? FindCommitRow(string hash)
    {
        var sought = hash.Trim().TrimStart('^');
        return LogRows.FirstOrDefault(row => row is { IsCommit: true, Hash: { } candidate }
            && (string.Equals(candidate, sought, StringComparison.OrdinalIgnoreCase)
                || candidate.StartsWith(sought, StringComparison.OrdinalIgnoreCase)));
    }

    private bool FilterLogRow(object item)
    {
        if (!HasActiveFilters) return true;
        if (item is not GitLogRow { IsCommit: true } row || !_parsedFilter.Matches(row)) return false;
        if (EffectiveAuthor is { } author && !string.Equals(row.Author, author, StringComparison.Ordinal)) return false;
        if (!DateFrom.HasValue && !DateTo.HasValue) return true;
        var day = CommitLogFilter.DayOf(row);
        if (day is null) return false;
        return (DateFrom is not { } from || string.CompareOrdinal(day, from.ToString("yyyy-MM-dd")) >= 0)
            && (DateTo is not { } to || string.CompareOrdinal(day, to.ToString("yyyy-MM-dd")) <= 0);
    }

    private void RefreshView()
    {
        OnPropertyChanged(nameof(HasActiveFilters));
        OnPropertyChanged(nameof(IsLogFilterBarVisible));
        OnPropertyChanged(nameof(ShowGraph));
        LogView.Refresh();
        // 絞り込み中はグラフを出さない＝経路も出さない（外れたら同じ起点で戻る）。
        RebuildRoute(raiseGraphChanged: false);
        // 絞り込みの有無でグラフの出し入れが変わるので、行を描き直させる。
        GraphChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// 作者の選択肢を更新する。見かけた作者を<b>足すだけ</b>で、消さない——作者で絞り込むと
    /// 一覧はその作者のコミットだけになるので、そのつど作り直すと選択肢が1件に痩せて
    /// 「他の作者へ切り替える」ができなくなる。スコープ（ブランチ／パス／リポジトリ）が
    /// 変わったときだけ <see cref="_knownAuthors"/> ごと捨てる。
    /// 顔ぶれが変わらないときは<b>同じインスタンスを返す</b>（ComboBox の選択・開閉を壊さない）。
    /// </summary>
    private void UpdateAuthorOptions()
    {
        var added = false;
        foreach (var row in LogRows)
            if (row.IsCommit && !string.IsNullOrEmpty(row.Author))
                added |= _knownAuthors.Add(row.Author!);

        if (added || AuthorOptions.Count != _knownAuthors.Count + 1)
        {
            var options = new List<string>(_knownAuthors.Count + 1) { AllAuthorsLabel };
            options.AddRange(_knownAuthors);
            AuthorOptions = options;
        }
        if (!AuthorOptions.Contains(AuthorSelection, StringComparer.Ordinal))
            AuthorSelection = AllAuthorsLabel;
    }

    private async Task LoadDetailAsync(string hash, int generation)
    {
        var detail = await _query.GetCommitSummaryAsync(hash);
        if (generation == _detailGeneration) CommitDetail = detail;
    }

    /// <summary>
    /// 選んだ複数コミットの詳細。変更ファイルは範囲の正味の差分（<c>git diff --numstat</c>）で、
    /// コメント欄には選んだコミットを1行ずつ並べる（細い列に本文まで全部は入らない）。
    /// 見出し行を numstat の前に置けば、1コミットのときと同じ <see cref="CommitDetail"/> → 解析の
    /// 1本道に乗る（numstat より前の行は見出しとして扱われる）。
    /// </summary>
    private async Task LoadRangeDetailAsync(
        GitCommitSelectionRange range, IReadOnlyList<GitLogRow> commits, int generation)
    {
        var numstatTask = _query.GetRangeNumstatAsync(range.FromHash, range.ToHash);
        var count = await _query.CountRangeCommitsAsync(range.FromHash, range.ToHash);
        var numstat = await numstatTask;
        if (generation != _detailGeneration) return;
        CommitDetail = GitCommitSelectionRange.DescribeHeader(range, commits, count) + "\n" + numstat;
    }
}

/// <summary>
/// 複数選択したコミットを1本の範囲として見るときの両端。起点は<b>最古のコミットの親</b>
/// （＝最古のコミット自身の変更も含める。最古そのものを起点にすると、選んだ3件のうち2件ぶんしか出ない）。
/// 親の無いルートコミットなら空のツリーから。
/// </summary>
public sealed record GitCommitSelectionRange(string FromHash, string ToHash, string Label)
{
    /// <param name="newestFirst">一覧の並び（新しい順）に揃えた、2件以上のコミット。</param>
    public static GitCommitSelectionRange From(IReadOnlyList<GitLogRow> newestFirst)
    {
        var newest = newestFirst[0];
        var oldest = newestFirst[^1];
        var from = oldest.Parents.FirstOrDefault() ?? GitHistoryService.EmptyTreeHash;
        return new GitCommitSelectionRange(from, newest.Hash!,
            $"{newestFirst.Count} コミット {oldest.ShortHash}…{newest.ShortHash}");
    }

    /// <summary>
    /// 詳細のコメント欄に出す見出し。範囲に入るコミット数（<paramref name="rangeCount"/>）が
    /// 選んだ数より多ければ、<b>間の未選択コミットの変更も一覧に混ざる</b>ことを書いておく
    /// （飛び飛びに選んだとき・別の枝のコミットを混ぜたとき）——黙っていると、選んでいない変更を
    /// 選んだコミットのものと読んでしまう。
    /// </summary>
    public static string DescribeHeader(
        GitCommitSelectionRange range, IReadOnlyList<GitLogRow> newestFirst, int? rangeCount)
    {
        var builder = new System.Text.StringBuilder();
        builder.Append(newestFirst.Count).Append(" コミットを選択");
        if (rangeCount is { } count && count > newestFirst.Count)
            builder.Append('\n').Append("※ 変更ファイルは ")
                .Append(newestFirst[^1].ShortHash).Append(" 〜 ").Append(newestFirst[0].ShortHash)
                .Append(" の範囲全体（未選択の ").Append(count - newestFirst.Count).Append(" コミットを含む）");
        builder.Append('\n');
        foreach (var row in newestFirst)
            builder.Append('\n').Append(row.ShortHash).Append("  ").Append(row.Subject)
                .Append("  (").Append(row.Author).Append(')');
        return builder.ToString();
    }
}
