using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using sk0ya.Loomo.Core.Files;

namespace sk0ya.Loomo.App.ViewModels;

/// <summary>
/// 検索の画面（部屋の上に重ねて出す・§21.6.4）の
/// ViewModel。クエリ・オプション（大小区別／正規表現／include・exclude glob）で
/// <see cref="IWorkspaceSearchService.GrepAsync"/>（内容検索）または <see cref="IWorkspaceSearchService.FindFilesAsync"/>
/// （ファイル名検索）またはターミナルのタブ全部の検索を走らせ、結果をファイル別にグルーピングして保持する。
/// <see cref="Scope"/> でモードを切り替える。
/// 入力はデバウンスし、直前の検索はキャンセルする。選択／確定はイベントで ShellWindow へ委ねる
/// （プレビュータブ表示・行ジャンプは View 側の責務）。
/// </summary>
public sealed partial class SearchPanelViewModel : ObservableObject
{
    private readonly IWorkspaceService _workspace;
    private readonly SearchPanelQuery _searchQuery;
    private readonly SearchResultTreeMapper _treeMapper;
    // ピン留めフォルダーの持ち主（FolderTree）。検索フォルダー欄の ▾ 候補に並べるためだけに読む。
    private readonly IFolderPinStore? _pins;
    private readonly LatestRun _searchRun = new();
    private readonly LatestRun _suggestRun = new();

    /// <summary>1ヒットを「エディタでプレビュー」したい（単クリック・キーボード選択）。</summary>
    public event EventHandler<SearchHit>? PreviewRequested;

    /// <summary>1ヒットを通常タブで開きたい（Enter・ダブルクリック）。</summary>
    public event EventHandler<SearchHit>? ActivateRequested;

    /// <summary>エディタの検索ハイライトを消したい（クエリを空にした・Esc・ファイル名/ターミナル検索へ切替）。</summary>
    public event EventHandler? ClearHighlightRequested;

    /// <summary>ターミナル一致を選んだ（プレビュー＝単クリック・確定＝Enter/ダブルクリックとも、その箇所へジャンプ）。</summary>
    public event EventHandler<TerminalSearchHit>? TerminalRevealRequested;

    /// <summary>EditorSupport（Markdown プレビュー等）で塗るハイライト条件が変わった。
    /// ShellWindow がプレビューの WebView へ流す。</summary>
    public event EventHandler? SupportHighlightChanged;

    /// <summary>この部屋のターミナルのタブ全部のテキストを検索する供給口（ShellWindow が実ターミナルを束ねる）。
    /// 引数＝(クエリ, 大小区別)、戻り＝一致一覧。未設定／ターミナル無しのときは null。</summary>
    public Func<string, bool, IReadOnlyList<TerminalSearchHit>>? TerminalSearchProvider { get; set; }

    /// <summary>まだ表示していないタブの画面を常駐ホストに探してもらう口（§24.67）。null なら頼まない。</summary>
    public Func<string, Task<IReadOnlyList<TerminalSearchHit>>>? TerminalHostSearchProvider { get; set; }

    /// <summary>クラス／シンボル検索（LSP ワークスペースシンボル）の供給口
    /// （ShellWindow が接続中の言語サーバーへ橋渡しする）。引数＝(クエリ, isClass, キャンセル)。
    /// 未設定のときは「言語サーバーが未接続」として扱う。</summary>
    public Func<string, bool, CancellationToken, Task<SymbolSearchResult>>? SymbolSearchProvider { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HighlightQuery))]
    private string _query = "";
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HighlightCaseSensitive))]
    private bool _caseSensitive;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HighlightUseRegex))]
    private bool _useRegex;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasIncludeExclude), nameof(ShowGlobRow))]
    private string _includeGlob = "";
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasIncludeExclude), nameof(ShowGlobRow))]
    private string _excludeGlob = "";
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string _statusMessage = "";

    /// <summary>検索範囲（テキスト grep / ファイル名 / ターミナル）。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanPinResults), nameof(CanEditLines), nameof(CanReplace), nameof(QueryPlaceholder))]
    [NotifyPropertyChangedFor(nameof(ShowSearchRoot), nameof(ShowRootRow), nameof(ShowGlobRow), nameof(ShowAdvancedCriteria))]
    [NotifyPropertyChangedFor(nameof(HighlightQuery), nameof(FileNameHighlightQuery), nameof(HighlightUseRegex), nameof(HighlightCaseSensitive))]
    private SearchScope _scope = SearchScope.Text;

    /// <summary>ショートカットで巡回する検索対象の順序。UI 上のボタンの並びとも揃える。</summary>
    private static readonly SearchScope[] ScopeCycle =
    {
        SearchScope.Text,
        SearchScope.FileName,
        SearchScope.Terminal,
        SearchScope.Class,
        SearchScope.Symbol,
    };

    // 詳細検索（ファイル名・内容・属性を AND で組み合わせる）の条件。
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FileNameHighlightQuery))]
    private string _advancedFileName = "";
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HighlightQuery), nameof(HighlightUseRegex), nameof(HighlightCaseSensitive))]
    private string _advancedContent = "";
    [ObservableProperty] private string _advancedExtension = "";
    [ObservableProperty] private SearchFileKind _advancedKind = SearchFileKind.Any;
    [ObservableProperty] private string _advancedMinimumSize = "";
    [ObservableProperty] private string _advancedMaximumSize = "";
    [ObservableProperty] private string _advancedModifiedFrom = "";
    [ObservableProperty] private string _advancedModifiedTo = "";

    public IReadOnlyList<SearchKindOption> SearchKindOptions { get; } =
        new[]
        {
            new SearchKindOption(SearchFileKind.Any, "すべて"),
            new SearchKindOption(SearchFileKind.Text, "テキスト"),
            new SearchKindOption(SearchFileKind.Code, "コード"),
            new SearchKindOption(SearchFileKind.Image, "画像"),
            new SearchKindOption(SearchFileKind.Video, "動画"),
            new SearchKindOption(SearchFileKind.Audio, "音声"),
            new SearchKindOption(SearchFileKind.Pdf, "PDF"),
            new SearchKindOption(SearchFileKind.Archive, "アーカイブ"),
        };

    public bool ShowAdvancedCriteria => Scope == SearchScope.Advanced;

    /// <summary>置換欄の入力（テキスト検索のみ）。1件（ファイル単位）／全置換のどちらも、その時点でのこの値を使う。</summary>
    [ObservableProperty] private string _replaceText = "";

    /// <summary>置換欄（入力＋「すべて置換」・ファイルごとの「置換」ボタン）を表示しているか。</summary>
    [ObservableProperty] private bool _isReplaceVisible;

    /// <summary>置換機能を出せるか（テキスト grep のときだけ。ファイル名／ターミナル検索には無い）。</summary>
    public bool CanReplace => ActiveTab is null && Scope == SearchScope.Text && Place is null;

    /// <summary>いまのワークスペースの外も探しているときの、探す場所（箱の帯の検索欄で選ぶ）。null ならこのワークスペース。
    /// テキスト検索だけ。結果は見て開くだけで、置換・書き換え・「タブに残す」はしない（この部屋のファイルではないため）。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPlace), nameof(CanReplace), nameof(CanEditLines), nameof(CanPinResults), nameof(ShowSearchRoot), nameof(ShowRootRow))]
    private SearchPlace? _place;

    public bool HasPlace => Place is not null;

    partial void OnPlaceChanged(SearchPlace? value)
    {
        if (value is not null)
            IsReplaceVisible = false;
        if (IsEditingLines) CancelEditLines();
    }

    /// <summary>このワークスペースだけを探すほうへ戻す（語はそのまま）。</summary>
    [RelayCommand]
    private void LeavePlace()
    {
        Place = null;
        ScheduleSearch();
        LeftPlace?.Invoke();
    }

    /// <summary>人がこのワークスペースだけへ戻した（箱の検索欄の「探す場所」も合わせる）。</summary>
    public event Action? LeftPlace;

    /// <summary>探す場所を箱の検索欄に合わせる。語はそのままで、変わったときだけ探し直す。</summary>
    public void MoveTo(SearchPlace? place)
    {
        if (ActiveTab is not null || Scope != SearchScope.Text || SameTargets(place, Place))
            return;
        Place = place;
        ScheduleSearch();
    }

    private static bool SameTargets(SearchPlace? a, SearchPlace? b)
        => (a?.Targets.Select(t => t.RootPath) ?? []).SequenceEqual(b?.Targets.Select(t => t.RootPath) ?? [], StringComparer.OrdinalIgnoreCase);

    /// <summary>ほかのワークスペースの一致を開いてほしい（そのワークスペースのタブへ移って開く）。</summary>
    public event Action<SearchTarget, SearchHit>? OpenInWorkspaceRequested;

    /// <summary>ほかのワークスペースの一致か（この部屋では開かない）。</summary>
    public bool IsOutside(SearchMatchItem match) => OutsideOwner(match.FullPath) is not null;

    /// <summary>この部屋の外のファイルなら、それを持つワークスペース。</summary>
    private SearchTarget? OutsideOwner(string fullPath)
        => Place is { } place && ActiveTab is null && !_workspace.Contains(fullPath)
            ? place.Targets.FirstOrDefault(t => t.Folders.Any(f => WorkspacePaths.IsWithin(f, fullPath)))
            : null;

    /// <summary>検索の開始フォルダー。単一ルートはワークスペースルートからの相対パス（'/' 区切り）。
    /// マルチルートは先頭にワークスペースフォルダーの表示名を付けた「フォルダー名/相対パス」
    /// （結果ツリーのフォルダー見出しと同じ表記・<see cref="CurrentSearchRootPath"/> で解決する）。
    /// 空＝ワークスペース全体。既定は FolderTree の表示ルート（<see cref="SetDefaultRoot"/>）。
    /// テキスト／ファイル名検索でのみ使う（ターミナル検索は対象外）。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanResetSearchRoot), nameof(CurrentSearchRootPath), nameof(ShowRootRow))]
    private string _searchRoot = "";

    /// <summary>現在の検索開始フォルダーを実パスで返す。履歴収集など、検索実行そのものとは
    /// 別のUI連携が必要な場合に使う。空はワークスペース全体を表す。</summary>
    public string? CurrentSearchRootPath => WorkspaceFolderSuggestions.Resolve(_workspace.Folders, SearchRoot);

    // 既定の開始フォルダー（FolderTree の表示ルート・SearchRoot と同じ表記）。リセットの戻り先・追従の基準。
    private string _defaultRoot = "";

    /// <summary>既定（FolderTree ルート）と違うフォルダーに絞っているか（リセットボタンの表示可否）。</summary>
    public bool CanResetSearchRoot
        => !string.Equals(Normalize(SearchRoot), Normalize(_defaultRoot), StringComparison.OrdinalIgnoreCase);

    /// <summary>フォルダー欄を表示するか（ターミナル・クラス・シンボル検索では対象外——
    /// LSP のワークスペースシンボル検索は接続中の言語サーバー基準で、フォルダー絞り込みの概念が無い）。</summary>
    public bool ShowSearchRoot => Place is null && Scope is not (SearchScope.Terminal or SearchScope.Class or SearchScope.Symbol);

    /// <summary>検索フォルダー・include/exclude glob（「詳細」欄）を常時表示するか。既定は畳んで
    /// クエリ欄と結果の間を詰める（設定行がかなりの縦幅を取っていたため）。既に何か絞り込んでいる
    /// （<see cref="CanResetSearchRoot"/> または include/exclude が入力済み）ときは、トグルの状態に関わらず
    /// 該当行を出す——絞り込み中であることを黙って隠さないため。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowRootRow), nameof(ShowGlobRow))]
    private bool _isAdvancedVisible;

    /// <summary>include/exclude glob のどちらかに入力があるか（詳細欄の自動表示判定に使う）。</summary>
    public bool HasIncludeExclude => !string.IsNullOrEmpty(IncludeGlob) || !string.IsNullOrEmpty(ExcludeGlob);

    /// <summary>検索フォルダー行を表示するか。</summary>
    public bool ShowRootRow => ShowSearchRoot && (Scope == SearchScope.Advanced || IsAdvancedVisible || CanResetSearchRoot);

    /// <summary>include/exclude glob 行を表示するか。</summary>
    public bool ShowGlobRow => Scope == SearchScope.Text && (IsAdvancedVisible || HasIncludeExclude);

    /// <summary>フォルダパス補完（インテリセンス）が辿るワークスペースフォルダー一覧
    /// （マルチルート時は各フォルダー配下を「フォルダー名/…」として提示する）。</summary>
    public IReadOnlyList<string> WorkspaceFolders => _workspace.Folders;

    /// <summary>検索結果の一致行で強調する検索ワード。詳細検索では内容条件を使う。
    /// 空ならハイライトなし。</summary>
    public string HighlightQuery => ActiveTab?.Query ?? (Scope == SearchScope.Advanced ? AdvancedContent : Query);

    /// <summary>検索結果のファイル名で強調する検索ワード。詳細検索では名前条件を使う。</summary>
    public string FileNameHighlightQuery => ActiveTab?.NameQuery ?? (Scope == SearchScope.Advanced ? AdvancedFileName : Query);

    /// <summary>結果ハイライトを正規表現として扱うか。テキスト grep と詳細検索の内容条件だけで有効。</summary>
    public bool HighlightUseRegex => ActiveTab?.HighlightUseRegex ?? ((Scope is SearchScope.Text or SearchScope.Advanced) && UseRegex);

    /// <summary>結果ハイライトで大文字小文字を区別するか。テキスト grep と詳細検索の内容条件で有効。</summary>
    public bool HighlightCaseSensitive => ActiveTab?.HighlightCaseSensitive ?? ((Scope is SearchScope.Text or SearchScope.Advanced) && CaseSensitive);

    /// <summary>クエリ欄のプレースホルダ（モードで文言を変える）。</summary>
    public string QueryPlaceholder => Scope switch
    {
        SearchScope.FileName => "ファイル名で検索",
        SearchScope.Terminal => "ターミナル内を検索",
        SearchScope.Class => "クラス名で検索（ワークスペース横断）",
        SearchScope.Symbol => "シンボル名で検索（ワークスペース横断）",
        SearchScope.Advanced => "下の条件を組み合わせて検索",
        _ => "検索ワード（ファイル内を grep）",
    };

    /// <summary>結果ツリー。トップレベルは <see cref="SearchFolderNode"/>（フォルダー）か、
    /// ルート直下のファイル（<see cref="SearchFileGroup"/>）。</summary>
    public RowCollection<object> Results { get; } = new();

    // ===== タブに残した検索結果（VS Code の Search Editor 相当・設計書 §23.3.1） =====

    /// <summary>タブに残した検索結果。並びは残した順。検索の画面内のタブ帯（<see cref="TabStrip"/>）に並ぶ。
    /// サイドバーの TABS には載せない（検索の画面の中の道具なので）。</summary>
    public ObservableCollection<SearchResultTab> PinnedTabs { get; } = new();

    /// <summary>検索の画面上部のタブ帯（先頭が「現在の検索」、続いて残したタブ）。<see cref="PinnedTabs"/> と
    /// <see cref="ActiveTab"/> から組み直す表示用の写し。</summary>
    public ObservableCollection<SearchTabStripEntry> TabStrip { get; } = new();

    /// <summary>タブ帯を出すか。残したタブが無いうちは「現在の検索」1枚だけになるので出さない（場所を予約しない）。</summary>
    public bool HasTabStrip => PinnedTabs.Count > 0;

    /// <summary>いま見ているタブ。null なら現在の検索（入力欄に打った検索）の結果を見ている。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsViewingTab), nameof(DisplayedResults), nameof(CanPinResults), nameof(CanEditLines), nameof(CanReplace))]
    [NotifyPropertyChangedFor(nameof(HighlightQuery), nameof(FileNameHighlightQuery), nameof(HighlightUseRegex), nameof(HighlightCaseSensitive), nameof(HighlightTerm))]
    private SearchResultTab? _activeTab;

    /// <summary>タブを見ているか（入力欄の代わりにタブの帯を出す）。</summary>
    public bool IsViewingTab => ActiveTab is not null;

    /// <summary>結果ツリーに出すもの。タブを見ていればそのタブの（残した時点の）結果、でなければ現在の検索結果。</summary>
    public IReadOnlyList<object> DisplayedResults
        => ActiveTab is { } tab ? tab.GetRoots(_workspace, _treeMapper) : Results;

    /// <summary>現在の検索結果をタブに残せるか。ターミナル内の一致はその場限りの実体（再起動後の
    /// ターミナルでは同じ行を指せない）なので残さない。</summary>
    public bool CanPinResults => ActiveTab is null && Results.Count > 0 && Scope != SearchScope.Terminal && Place is null;

    /// <summary>タブの増減・見ているタブの切替（ShellWindow がワークスペース状態の保存に使う。
    /// <see cref="RestoreTabs"/> での入れ替えでは発火しない）。</summary>
    public event EventHandler? TabsChanged;

    public SearchPanelViewModel(IWorkspaceService workspace, SearchPanelQuery searchQuery,
        SearchResultTreeMapper treeMapper, IFolderPinStore? pins = null)
    {
        _workspace = workspace;
        _searchQuery = searchQuery;
        _treeMapper = treeMapper;
        _pins = pins;
        _workspace.FoldersChanged += (_, _) => OnFoldersChanged();
        Results.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(CanPinResults));
            OnPropertyChanged(nameof(CanEditLines));
        };
        PinnedTabs.CollectionChanged += (_, _) =>
        {
            RebuildTabStrip();
            OnPropertyChanged(nameof(HasTabStrip));
        };
        RebuildTabStrip();
    }

    // マルチルートになった瞬間（フォルダー追加）は既定の開始フォルダーをワークスペース全体へ戻す。
    // FolderTree の CurrentRootChanged は単一フォルダー時のピン留め切替でしか発火しない
    // （複数フォルダー時は「今表示中のルート」という概念が無い＝全フォルダー見出しを同時に表示するため）
    // ので、ここで直接 FoldersChanged を見て追従する。単一フォルダーへ戻ったときは
    // CurrentRootChanged 側の SetDisplayRoot が改めて既定フォルダーを設定し直す。
    private void OnFoldersChanged()
    {
        OnPropertyChanged(nameof(WorkspaceFolders));
        // 残したタブの表示パス（マルチルートならフォルダー名付き）はフォルダー構成で変わる。
        foreach (var tab in PinnedTabs)
            tab.InvalidateRoots();
        if (ActiveTab is not null)
            OnPropertyChanged(nameof(DisplayedResults));
        if (_workspace.Folders.Count > 1)
            SetDefaultRoot(null);
    }

    partial void OnQueryChanged(string value)
    {
        // 書き換えている途中で検索し直したら、並べていた行はもう今の結果ではない（§24.86）。
        if (IsEditingLines) CancelEditLines();
        SearchAndHighlight();
    }

    private void SearchAndHighlight()
    {
        RaiseSupportHighlightChanged();
        ScheduleSearch();
    }

    partial void OnCaseSensitiveChanged(bool value) => SearchAndHighlight();
    partial void OnUseRegexChanged(bool value) => SearchAndHighlight();
    partial void OnAdvancedContentChanged(string value) => SearchAndHighlight();
    partial void OnIncludeGlobChanged(string value) => ScheduleSearch();
    partial void OnExcludeGlobChanged(string value) => ScheduleSearch();
    partial void OnSearchRootChanged(string value) => ScheduleSearch();
    partial void OnAdvancedFileNameChanged(string value) => ScheduleSearch();
    partial void OnAdvancedExtensionChanged(string value) => ScheduleSearch();
    partial void OnAdvancedKindChanged(SearchFileKind value) => ScheduleSearch();
    partial void OnAdvancedMinimumSizeChanged(string value) => ScheduleSearch();
    partial void OnAdvancedMaximumSizeChanged(string value) => ScheduleSearch();
    partial void OnAdvancedModifiedFromChanged(string value) => ScheduleSearch();
    partial void OnAdvancedModifiedToChanged(string value) => ScheduleSearch();

    partial void OnScopeChanged(SearchScope value)
    {
        // 検索の種類を選び直した＝これから検索する。残したタブを見ていたら現在の検索へ戻る。
        ActiveTab = null;
        if (value != SearchScope.Text)
            Place = null;   // ほかのワークスペースを探せるのはテキスト検索だけ
        if (IsEditingLines) CancelEditLines();
        RaiseSupportHighlightChanged();
        // grep 以外（ファイル名・ターミナル）はエディタのハイライト対象がないので、切替時に残りを消す。
        if (value != SearchScope.Text)
        {
            ClearHighlightRequested?.Invoke(this, EventArgs.Empty);
            IsReplaceVisible = false;
        }
        ScheduleSearch();
    }

    /// <summary>検索対象を指定方向へ切り替える。末尾から先頭（または先頭から末尾）へ巡回する。
    /// 検索語・詳細条件は対象ごとに保持したままなので、切り替えても入力を失わない。</summary>
    public void CycleScope(int direction = 1)
    {
        if (direction == 0)
            return;

        var current = Math.Max(0, Array.IndexOf(ScopeCycle, Scope));
        Scope = ScopeCycle[(current + Math.Sign(direction) + ScopeCycle.Length) % ScopeCycle.Length];
    }

    [RelayCommand]
    private void ToggleReplace() => IsReplaceVisible = !IsReplaceVisible;

    [RelayCommand]
    private void CancelSearch()
    {
        _searchRun.Cancel();
        IsBusy = false;
        StatusMessage = "検索を停止しました";
    }

    /// <summary>現在の結果ツリーに含まれる全ファイルグループ（フォルダー節点をたどって集める）。
    /// 全置換の対象集合・確認ダイアログの件数計算に使う（表示専用の <see cref="Results"/> と違い平坦なリスト）。</summary>
    public IReadOnlyList<SearchFileGroup> AllFileGroups()
    {
        static IEnumerable<SearchFileGroup> Files(IEnumerable<object> nodes)
            => nodes.SelectMany(node => node is SearchFolderNode folder ? Files(folder.Children) : [(SearchFileGroup)node]);
        return Files(Results).ToList();
    }

    /// <summary>置換の対象になるファイルグループ（PDF は除く——中身はバイナリで、書き換えると壊れる）。</summary>
    public IReadOnlyList<SearchFileGroup> ReplaceableFileGroups()
        => AllFileGroups().Where(group => !SearchPdf.IsPdf(group.FullPath)).ToList();

    /// <summary>置換でディスク上の内容を書き換えたファイル（複数可）。開いているエディタタブがあれば
    /// 読み直させ、検索ハイライトを新しい内容に合わせて更新させるため（置換した箇所の下線が消えたことを
    /// はっきり見せる＝見た目が古いまま「まだ一致している」ように誤解させない）。ShellWindow が購読する。</summary>
    public event EventHandler<IReadOnlyList<string>>? FilesReplacedOnDisk;

    /// <summary>1ファイル内の一致をすべて置換する。置換後は最新状態を反映するため再検索する。
    /// 実際に置換できた件数を返す（クエリが空なら何もせず0）。</summary>
    public int ReplaceInFile(SearchFileGroup group)
    {
        return SearchPdf.IsPdf(group.FullPath) ? 0 : ReplaceIn([group]).Matches;
    }

    private (int Files, int Matches) ReplaceIn(IReadOnlyList<SearchFileGroup> groups)
    {
        if (string.IsNullOrEmpty(Query) || !CanReplace) return (0, 0);
        var replaced = groups
            .Select(g => (g.FullPath, Count: _searchQuery.ReplaceInFile(g.FullPath, Query, ReplaceText, CaseSensitive, UseRegex)))
            .Where(file => file.Count > 0).ToList();
        if (replaced.Count > 0)
        {
            ScheduleSearch();
            FilesReplacedOnDisk?.Invoke(this, replaced.Select(file => file.FullPath).ToList());
        }
        return (replaced.Count, replaced.Sum(file => file.Count));
    }

    /// <summary>1件（右クリックメニュー・「置換」ボタン）だけを置換する。一覧からは消さず、その項目を
    /// 「置換済み」にする（<see cref="SearchMatchItem.IsReplaced"/>、表示は取り消し線）。次々処理していく
    /// 操作の途中で一覧が消えたり並び直ったりしないよう、あえて再検索しない。
    /// 成功したら true（クエリが空・ターミナル一致・対象が見つからない＝内容がずれた場合は false）。</summary>
    public bool ReplaceOne(SearchMatchItem match)
    {
        // 残したタブの一致は残した時点の写し。いまのファイルとずれうるので置換の対象にしない。
        if (string.IsNullOrEmpty(Query) || match.IsTerminal || match.IsPdfHit || !CanReplace) return false;
        var ok = _searchQuery.ReplaceOneInFile(match.FullPath, Query, ReplaceText, CaseSensitive, UseRegex,
            match.Line, match.Column);
        if (ok)
        {
            match.IsReplaced = true;
            FilesReplacedOnDisk?.Invoke(this, new[] { match.FullPath });
        }
        return ok;
    }

    // ===== 検索結果をその場で書き換えて戻す（§24.86） =====

    /// <summary>書き換えるモードで並べる行の上限。これを超える結果は書き換えには並べない（1 行ずつ見て直す量ではない）。</summary>
    public const int MaxEditableLines = 2000;

    /// <summary>書き換えるモードの行（ファイル順・行順）。</summary>
    public RowCollection<SearchLineEditItem> LineEdits { get; } = new();

    /// <summary>書き換えるモードか。結果ツリーの代わりに、一致した行を書ける欄の一覧を出す。</summary>
    [ObservableProperty] private bool _isEditingLines;

    /// <summary>未保存の編集があるタブのファイルか（ShellWindow がつなぐ）。そのファイルへは書き戻さない——ディスクへ書くと、
    /// タブの未保存の編集と食い違う（置換はタブを読み直すが、未保存のタブは読み直さない）。</summary>
    public Func<string, bool>? HasUnsavedEdits { get; set; }

    /// <summary>いま書き換えた行の数（書き戻すボタンの文言）。</summary>
    public int ChangedLineCount => LineEdits.Count(e => e.IsChanged);

    /// <summary>書き換えるモードに入れるか。置換と同じく、テキスト検索の現在の結果だけ（残したタブ・ターミナル・文書の本文は除く）。</summary>
    public bool CanEditLines => CanReplace && Results.Count > 0;

    [RelayCommand]
    private void BeginEditLines()
    {
        if (!CanEditLines) return;
        var edits = ReplaceableFileGroups().SelectMany(group => group.Matches
            .Where(m => !m.IsTerminal && !m.IsPdfHit && !m.IsReplaced)
            .DistinctBy(m => m.Line).OrderBy(m => m.Line)
            .Select((m, i) => new SearchLineEditItem(group.FullPath, group.RelativePath, m.Line, m.LineText, isFirstOfFile: i == 0)))
            .Take(MaxEditableLines + 1).ToList();
        if (edits.Count > MaxEditableLines)
        {
            StatusMessage = $"一致した行が {MaxEditableLines} 行を超えるので、書き換えには並べません。絞り込んでから試してください。";
            edits.Clear();
        }
        foreach (var edit in edits)
            edit.PropertyChanged += OnLineEditChanged;
        LineEdits.ReplaceAll(edits);
        IsEditingLines = LineEdits.Count > 0;
        OnPropertyChanged(nameof(ChangedLineCount));
    }

    private void OnLineEditChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SearchLineEditItem.IsChanged))
            OnPropertyChanged(nameof(ChangedLineCount));
    }

    [RelayCommand]
    private void CancelEditLines()
    {
        IsEditingLines = false;
        LineEdits.Clear();
    }

    /// <summary>
    /// 書き換えた行を元ファイルへ書き戻す（§24.86・Emacs 31.1 の grep-edit-mode）。一律の置換では書けない「行ごとに違う直し」を、
    /// ファイルを 1 つずつ開かずに済ませる。元の行が検索したときから変わっていればその行は飛ばし、未保存のタブのファイルには書かない。
    /// 書いたファイルは置換と同じく開いているタブを読み直させ（<see cref="FilesReplacedOnDisk"/>）、検索し直す。
    /// 戻り値は（書いた行, 書いたファイル, 飛ばした行）。
    /// </summary>
    public (int Lines, int Files, int Skipped) ApplyLineEdits()
    {
        var changed = LineEdits.Where(e => e.IsChanged).ToList();
        CancelEditLines();
        if (changed.Count == 0)
            return (0, 0, 0);
        var lines = 0;
        var skipped = 0;
        var unsaved = 0;
        var written = new List<string>();
        foreach (var file in changed.GroupBy(e => e.FullPath, StringComparer.OrdinalIgnoreCase))
        {
            if (HasUnsavedEdits?.Invoke(file.Key) == true)
            {
                unsaved += file.Count();
                continue;
            }
            var result = SearchLineEdits.ApplyToFile(file.Key,
                file.Select(e => new SearchLineEdit(e.Line, e.Original, e.Edited)).ToList());
            skipped += result.Stale;
            if (result.Applied > 0)
            {
                lines += result.Applied;
                written.Add(file.Key);
            }
        }
        var parts = new List<string> { $"{lines} 行を書き戻しました（{written.Count} ファイル）" };
        if (skipped > 0) parts.Add($"検索した後に変わっていた {skipped} 行は飛ばしました");
        if (unsaved > 0) parts.Add($"未保存の編集があるタブのファイルの {unsaved} 行は書いていません（保存してから）");
        StatusMessage = string.Join("。", parts) + "。";
        if (written.Count > 0)
            FilesReplacedOnDisk?.Invoke(this, written);
        ScheduleSearch();
        return (lines, written.Count, skipped + unsaved);
    }

    /// <summary>現在の結果に含まれる全ファイルへ置換を適用する。
    /// (置換したファイル数, 置換した件数の合計) を返す（クエリが空なら (0, 0)）。</summary>
    public (int Files, int Matches) ReplaceAll() => ReplaceIn(ReplaceableFileGroups());

    /// <summary>検索ワードをクリアする（結果もエディタのハイライトも消える）。Esc・ワークスペース切替時に使う。</summary>
    public void ClearQuery()
    {
        Place = null;
        Query = "";
    }

    /// <summary>検索の開始フォルダーを指定する（フォルダーツリーの「このフォルダーで検索」用）。
    /// フルパスが属するワークスペースフォルダーからの相対パスとして持つ（マルチルートは
    /// 「フォルダー名/相対パス」表記）。</summary>
    public void SetSearchRoot(string fullPath)
    {
        ActiveTab = null;
        Place = null;
        SearchRoot = _workspace.ToDisplayPath(fullPath);
    }

    /// <summary>検索の既定の開始フォルダー（FolderTree の表示ルート）を設定する。
    /// ルートが変わったら検索フォルダーもそこへ合わせる（明示的なルート変更なので追従させる）。</summary>
    public void SetDefaultRoot(string? fullPath)
    {
        _defaultRoot = _workspace.ToDisplayPath(fullPath ?? "");
        SearchRoot = _defaultRoot;             // OnSearchRootChanged 経由で再検索＆ボタン更新
        OnPropertyChanged(nameof(CanResetSearchRoot)); // 値が同じでも基準が変わったので通知する
    }

    /// <summary>検索フォルダーを既定（FolderTree のルート）へ戻す。</summary>
    [RelayCommand]
    private void ResetSearchRoot() => SearchRoot = _defaultRoot;

    /// <summary>検索フォルダー欄の ▾ で選べる候補。先頭に「ワークスペース全体」、マルチルートなら
    /// 各ワークスペースフォルダー、続いてピン留めフォルダー（FolderTree と同じもの・<see cref="IFolderPinStore"/>）。
    /// 打たずに絞れるようにするための近道で、選んだ結果は手入力と同じ <see cref="SearchRoot"/> の表記になる。
    /// 開くたびに引き直す（ピンの増減を購読して持ち続けるほどの量ではない）。</summary>
    public IReadOnlyList<SearchRootChoice> RootChoices()
    {
        var current = Normalize(SearchRoot);
        var choices = new List<SearchRootChoice>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void Add(string label, string? fullPath, bool isPin)
        {
            var value = _workspace.ToDisplayPath(fullPath ?? "");
            if (!seen.Add(Normalize(value)))
                return;
            var detail = fullPath is null ? "" : value;
            choices.Add(new SearchRootChoice(label, detail, value, isPin,
                string.Equals(Normalize(value), current, StringComparison.OrdinalIgnoreCase)));
        }

        Add("ワークスペース全体", null, isPin: false);
        if (_workspace.Folders.Count > 1)
            foreach (var folder in _workspace.Folders)
                Add(WorkspacePaths.FolderName(folder), folder, isPin: false);
        foreach (var pin in _pins?.AllPins ?? Array.Empty<string>())
            Add(WorkspacePaths.FolderName(pin), pin, isPin: true);
        return choices;
    }

    /// <summary>▾ の候補を選ぶ（<see cref="RootChoices"/> の1件）。</summary>
    public void SelectRootChoice(SearchRootChoice choice)
    {
        ActiveTab = null;
        SearchRoot = choice.Value;
    }

    private static string Normalize(string? path)
        => (path ?? "").Replace('\\', '/').TrimEnd('/');

    /// <summary>その語でファイルの中身を探す（箱の帯の検索欄から）。前と同じ語でも探し直す。</summary>
    /// <param name="place">ほかのワークスペースも探すときの場所。null ならこのワークスペース。</param>
    public void SearchText(string text, SearchPlace? place = null)
    {
        ShowLive();
        Scope = SearchScope.Text;
        Place = place;
        if (Query == text)
            ScheduleSearch();
        else
            Query = text;
    }

    /// <summary>箱の検索欄の候補。前の問い合わせはやめる。空の語ならやめるだけ。画面の語や結果には触らない。</summary>
    public async Task<IReadOnlyList<SearchSuggestion>> SuggestAsync(string text, SearchPlace? place)
    {
        var run = _suggestRun.Next();
        if (string.IsNullOrWhiteSpace(text))
            return [];
        try { return await _searchQuery.SuggestAsync(text, place, run); }
        catch (OperationCanceledException) { return []; }
    }

    /// <summary>入力が変わるたびに直前の検索をキャンセルし、少し待ってから再検索する。</summary>
    private void ScheduleSearch()
    {
        var run = _searchRun.Next();
        if (Scope == SearchScope.Advanced ? !Criteria.HasAny : string.IsNullOrWhiteSpace(Query))
        {
            Results.Clear();
            StatusMessage = Scope == SearchScope.Advanced ? "条件を入力してください" : "";
            IsBusy = false;
            // クエリが空になったらエディタのハイライトも消す。
            ClearHighlightRequested?.Invoke(this, EventArgs.Empty);
            return;
        }

        _ = RunSearchAsync(run);
    }

    private async Task RunSearchAsync(CancellationToken ct)
    {
        try
        {
            await Task.Delay(160, ct); // 連続入力をまとめる
            IsBusy = true;

            var result = await FindAsync(ct);
            if (ct.IsCancellationRequested) return;
            // 重いツリー構築は SearchPanelQuery（背景）で済んでいる。描画コストは View 側の UI 仮想化が抑える。
            Results.ReplaceAll(result.Roots);
            StatusMessage = result.StatusMessage;
        }
        catch (OperationCanceledException) { /* 新しい入力に置き換わった */ }
        finally
        {
            if (!ct.IsCancellationRequested)
                IsBusy = false;
        }
    }

    private Task<SearchPanelResult> FindAsync(CancellationToken ct)
    {
        var root = CurrentSearchRootPath;
        var (include, exclude) = (NullIfBlank(IncludeGlob), NullIfBlank(ExcludeGlob));
        return Scope switch
        {
            SearchScope.FileName => _searchQuery.FindFilesAsync(Query, root, ct),
            SearchScope.Advanced => _searchQuery.AdvancedAsync(Criteria, CaseSensitive, UseRegex, root, ct),
            SearchScope.Terminal => _searchQuery.TerminalAsync(Query, TerminalSearchProvider, TerminalHostSearchProvider),
            SearchScope.Class or SearchScope.Symbol
                => _searchQuery.SymbolsAsync(Query, Scope == SearchScope.Class, SymbolSearchProvider, _workspace, ct),
            _ when Place is { } place
                => _searchQuery.GrepPlaceAsync(Query, CaseSensitive, UseRegex, include, exclude, place, ct),
            _ => _searchQuery.GrepAsync(Query, CaseSensitive, UseRegex, include, exclude, root, ct),
        };
    }

    private AdvancedSearchCriteria Criteria => new(AdvancedFileName, AdvancedContent, AdvancedExtension, AdvancedKind,
        AdvancedMinimumSize, AdvancedMaximumSize, AdvancedModifiedFrom, AdvancedModifiedTo);

    /// <summary>
    /// エディタで全マッチをハイライトする検索ワード。Editor の <c>HighlightSearch</c> は
    /// literal substring マッチなので、リテラル grep のときだけ渡す（正規表現／ファイル名／ターミナルでは空）。
    /// </summary>
    public string HighlightTerm => ActiveTab?.EditorHighlightTerm ?? Scope switch
    {
        SearchScope.Text when !UseRegex => Query,
        SearchScope.Advanced when !UseRegex => AdvancedContent,
        _ => "",
    };

    /// <summary>
    /// EditorSupport（Markdown プレビュー等）で塗る検索ワード。プレビューは検索結果一覧に出てこないので、
    /// テキスト検索の間は結果を選んだかどうかに関わらず現在のクエリを渡し、表示中のページの一致を塗る。
    /// ページ側は正規表現も塗れるため、リテラル限定の <see cref="HighlightTerm"/>（Editor 用）と違って
    /// <see cref="UseRegex"/> でも空にしない。ファイル名／ターミナル／クラス／シンボル検索は対象外（空）。
    /// 正規表現・大小区別の扱いは結果一覧と同じ <see cref="HighlightUseRegex"/> /
    /// <see cref="HighlightCaseSensitive"/> を使う。
    /// </summary>
    public string SupportHighlightTerm => ActiveTab?.SupportHighlightTerm ?? Scope switch
    {
        SearchScope.Text => Query,
        SearchScope.Advanced => AdvancedContent,
        _ => "",
    };

    // EditorSupport 側のハイライト条件（ワード・正規表現・大小区別）が変わったことを通知する。
    private void RaiseSupportHighlightChanged()
    {
        OnPropertyChanged(nameof(SupportHighlightTerm));
        SupportHighlightChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Preview(SearchMatchItem match)
    {
        if (match.IsTerminal)
        {
            TerminalRevealRequested?.Invoke(this, match.TerminalHit);
            return;
        }
        // ほかのワークスペースの一致は、選んだだけでは移らない（一致した行は一覧に出ている）。
        if (OutsideOwner(match.FullPath) is not null)
            return;
        PreviewRequested?.Invoke(this, new SearchHit(match.FullPath, match.Line, match.Column, HighlightTerm));
    }

    public void Activate(SearchMatchItem match)
    {
        if (match.IsTerminal)
        {
            TerminalRevealRequested?.Invoke(this, match.TerminalHit);
            return;
        }
        var hit = new SearchHit(match.FullPath, match.Line, match.Column, HighlightTerm);
        if (OutsideOwner(match.FullPath) is { } owner)
            OpenInWorkspaceRequested?.Invoke(owner, hit);
        else
            ActivateRequested?.Invoke(this, hit);
    }

    /// <summary>ファイル名ヒット（グループ見出し自体）を開く。先頭（1,1）へジャンプする。</summary>
    public void Preview(SearchFileGroup group)
        => PreviewRequested?.Invoke(this, new SearchHit(group.FullPath, 1, 1));

    public void Activate(SearchFileGroup group)
        => ActivateRequested?.Invoke(this, new SearchHit(group.FullPath, 1, 1));

    // ===== タブに残した検索結果 =====

    private bool _restoringTabs;

    partial void OnActiveTabChanged(SearchResultTab? value)
    {
        // 残した結果は写しなので置換はさせない（置換欄も畳む）。
        if (value is not null)
            IsReplaceVisible = false;
        RaiseSupportHighlightChanged();
        foreach (var entry in TabStrip)
            entry.IsActive = entry.TabId == value?.Id;
        if (!_restoringTabs)
            TabsChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>現在の検索結果をタブとして残す（ペインヘッダーの「＋」・結果の「タブに残す」）。
    /// 残したあとも現在の検索のまま——続けて検索し直し、タブへ切り替えて見比べる使い方のため。
    /// 残したタブを返す（残せるものが無ければ null）。</summary>
    public SearchResultTab? PinResults()
    {
        if (!CanPinResults)
            return null;
        var tab = SearchResultTab.Capture(Scope, HighlightQuery, FileNameHighlightQuery,
            CaseSensitive, UseRegex, AllFileGroups());
        if (tab is null)
            return null;
        PinnedTabs.Add(tab);
        StatusMessage = $"タブに残しました：{tab.Title}";
        TabsChanged?.Invoke(this, EventArgs.Empty);
        return tab;
    }

    [RelayCommand]
    private void PinCurrentResults() => PinResults();

    /// <summary>タブ帯の1枚を選ぶ（「現在の検索」なら入力欄の検索へ戻る）。</summary>
    [RelayCommand]
    public void SelectTabStripEntry(SearchTabStripEntry? entry)
    {
        if (entry is null) return;
        if (entry.TabId is { } id) ShowTab(id);
        else ShowLive();
    }

    /// <summary>タブ帯の × で閉じる（「現在の検索」は閉じられない）。</summary>
    [RelayCommand]
    private void CloseTabStripEntry(SearchTabStripEntry? entry)
    {
        if (entry?.TabId is { } id)
            CloseTab(id);
    }

    // 帯は数枚〜十数枚なので、増減のたびに作り直してよい（見出しは不変・選択は IsActive で追う）。
    private void RebuildTabStrip()
    {
        TabStrip.Clear();
        TabStrip.Add(new SearchTabStripEntry(null, "現在の検索", "入力欄の検索（いまの結果）", ActiveTab is null));
        foreach (var tab in PinnedTabs)
            TabStrip.Add(new SearchTabStripEntry(tab.Id, tab.Title, tab.Summary, ReferenceEquals(tab, ActiveTab)));
    }

    /// <summary>残したタブを見る。見つからなければ何もしない。</summary>
    public void ShowTab(Guid id)
    {
        if (PinnedTabs.FirstOrDefault(t => t.Id == id) is { } tab)
            ActiveTab = tab;
    }

    /// <summary>現在の検索（入力欄の検索）の結果へ戻る。</summary>
    [RelayCommand]
    public void ShowLive() => ActiveTab = null;

    /// <summary>残したタブを閉じる。見ていたタブなら現在の検索へ戻る。</summary>
    public void CloseTab(Guid id)
    {
        if (PinnedTabs.FirstOrDefault(t => t.Id == id) is not { } tab)
            return;
        var wasActive = ReferenceEquals(ActiveTab, tab);
        PinnedTabs.Remove(tab);
        if (wasActive)
            ActiveTab = null;   // OnActiveTabChanged が TabsChanged を出す
        else
            TabsChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>見ているタブを閉じる（タブの帯の「閉じる」）。</summary>
    [RelayCommand]
    private void CloseActiveTab()
    {
        if (ActiveTab is { } tab)
            CloseTab(tab.Id);
    }

    /// <summary>ワークスペースの保存用に残したタブを書き出す。</summary>
    public List<SearchTabSnapshot> CaptureTabs()
        => PinnedTabs.Select(t => t.ToSnapshot(ReferenceEquals(t, ActiveTab))).ToList();

    /// <summary>ワークスペース切替・起動時に残したタブを入れ替える（保存は発火しない）。
    /// 見ていたタブもそのまま戻す（開いたまま離れたら開いたまま戻る・§24.4）。</summary>
    public void RestoreTabs(IEnumerable<SearchTabSnapshot>? snapshots)
    {
        _restoringTabs = true;
        try
        {
            ActiveTab = null;
            PinnedTabs.Clear();
            SearchResultTab? active = null;
            foreach (var snapshot in snapshots ?? Array.Empty<SearchTabSnapshot>())
            {
                if (SearchResultTab.FromSnapshot(snapshot) is not { } tab)
                    continue;
                PinnedTabs.Add(tab);
                if (snapshot.IsActive)
                    active = tab;
            }
            ActiveTab = active;
        }
        finally
        {
            _restoringTabs = false;
        }
    }

    private static string? NullIfBlank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
