using System;
using System.Collections.Generic;
using System.Globalization;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Editor.Core.Lsp;
using sk0ya.Loomo.Core.Abstractions;
using sk0ya.Loomo.Core.Files;
using sk0ya.Loomo.App.Services;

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
    private CancellationTokenSource? _cts;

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

    [ObservableProperty] private string _query = "";
    [ObservableProperty] private bool _caseSensitive;
    [ObservableProperty] private bool _useRegex;
    [ObservableProperty] private string _includeGlob = "";
    [ObservableProperty] private string _excludeGlob = "";
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string _statusMessage = "";

    /// <summary>検索範囲（テキスト grep / ファイル名 / ターミナル）。</summary>
    [ObservableProperty] private SearchScope _scope = SearchScope.Text;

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
    [ObservableProperty] private string _advancedFileName = "";
    [ObservableProperty] private string _advancedContent = "";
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
    [ObservableProperty] private SearchPlace? _place;

    public bool HasPlace => Place is not null;

    partial void OnPlaceChanged(SearchPlace? value)
    {
        if (value is not null)
            IsReplaceVisible = false;
        if (IsEditingLines) CancelEditLines();
        OnPropertyChanged(nameof(HasPlace));
        OnPropertyChanged(nameof(CanReplace));
        OnPropertyChanged(nameof(CanEditLines));
        OnPropertyChanged(nameof(CanPinResults));
        OnPropertyChanged(nameof(ShowSearchRoot));
        OnPropertyChanged(nameof(ShowRootRow));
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
    /// （結果ツリーのフォルダー見出しと同じ表記・<see cref="EffectiveSearchRoot"/> で解決する）。
    /// 空＝ワークスペース全体。既定は FolderTree の表示ルート（<see cref="SetDefaultRoot"/>）。
    /// テキスト／ファイル名検索でのみ使う（ターミナル検索は対象外）。</summary>
    [ObservableProperty] private string _searchRoot = "";

    /// <summary>現在の検索開始フォルダーを実パスで返す。履歴収集など、検索実行そのものとは
    /// 別のUI連携が必要な場合に使う。空はワークスペース全体を表す。</summary>
    public string? CurrentSearchRootPath => EffectiveSearchRoot();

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
    [ObservableProperty] private bool _isAdvancedVisible;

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
    public ObservableCollection<object> Results { get; } = new();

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
    [ObservableProperty] private SearchResultTab? _activeTab;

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

    private static string LabelFor(string fullPath)
    {
        var name = System.IO.Path.GetFileName(fullPath.TrimEnd('\\', '/'));
        return string.IsNullOrEmpty(name) ? fullPath : name;
    }

    /// <summary>そのパスを担当するワークスペースフォルダー。どれにも属さなければプライマリへ倒す
    /// （検索結果の表示基準が無くなるより、プライマリ基準で出す方が読める）。</summary>
    private string? FindOwningFolder(string fullPath)
        => _workspace.FolderForOrPrimary(fullPath);

    partial void OnQueryChanged(string value)
    {
        // 書き換えている途中で検索し直したら、並べていた行はもう今の結果ではない（§24.86）。
        if (IsEditingLines) CancelEditLines();
        OnPropertyChanged(nameof(HighlightQuery));
        RaiseSupportHighlightChanged();
        ScheduleSearch();
    }

    partial void OnCaseSensitiveChanged(bool value)
    {
        OnPropertyChanged(nameof(HighlightCaseSensitive));
        RaiseSupportHighlightChanged();
        ScheduleSearch();
    }

    partial void OnUseRegexChanged(bool value)
    {
        OnPropertyChanged(nameof(HighlightUseRegex));
        RaiseSupportHighlightChanged();
        ScheduleSearch();
    }

    partial void OnIncludeGlobChanged(string value)
    {
        OnPropertyChanged(nameof(HasIncludeExclude));
        OnPropertyChanged(nameof(ShowGlobRow));
        ScheduleSearch();
    }

    partial void OnExcludeGlobChanged(string value)
    {
        OnPropertyChanged(nameof(HasIncludeExclude));
        OnPropertyChanged(nameof(ShowGlobRow));
        ScheduleSearch();
    }

    partial void OnAdvancedFileNameChanged(string value)
    {
        OnPropertyChanged(nameof(FileNameHighlightQuery));
        ScheduleSearch();
    }
    partial void OnAdvancedContentChanged(string value)
    {
        OnPropertyChanged(nameof(HighlightQuery));
        OnPropertyChanged(nameof(HighlightUseRegex));
        OnPropertyChanged(nameof(HighlightCaseSensitive));
        RaiseSupportHighlightChanged();
        ScheduleSearch();
    }
    partial void OnAdvancedExtensionChanged(string value) => ScheduleSearch();
    partial void OnAdvancedKindChanged(SearchFileKind value) => ScheduleSearch();
    partial void OnAdvancedMinimumSizeChanged(string value) => ScheduleSearch();
    partial void OnAdvancedMaximumSizeChanged(string value) => ScheduleSearch();
    partial void OnAdvancedModifiedFromChanged(string value) => ScheduleSearch();
    partial void OnAdvancedModifiedToChanged(string value) => ScheduleSearch();

    partial void OnSearchRootChanged(string value)
    {
        OnPropertyChanged(nameof(CanResetSearchRoot));
        OnPropertyChanged(nameof(CurrentSearchRootPath));
        OnPropertyChanged(nameof(ShowRootRow));
        ScheduleSearch();
    }

    partial void OnIsAdvancedVisibleChanged(bool value)
    {
        OnPropertyChanged(nameof(ShowRootRow));
        OnPropertyChanged(nameof(ShowGlobRow));
        OnPropertyChanged(nameof(ShowAdvancedCriteria));
    }

    partial void OnScopeChanged(SearchScope value)
    {
        // 検索の種類を選び直した＝これから検索する。残したタブを見ていたら現在の検索へ戻る。
        ActiveTab = null;
        if (value != SearchScope.Text)
            Place = null;   // ほかのワークスペースを探せるのはテキスト検索だけ
        if (IsEditingLines) CancelEditLines();
        OnPropertyChanged(nameof(CanPinResults));
        OnPropertyChanged(nameof(CanEditLines));
        OnPropertyChanged(nameof(QueryPlaceholder));
        OnPropertyChanged(nameof(ShowSearchRoot));
        OnPropertyChanged(nameof(ShowRootRow));
        OnPropertyChanged(nameof(ShowGlobRow));
        OnPropertyChanged(nameof(ShowAdvancedCriteria));
        OnPropertyChanged(nameof(HighlightUseRegex));
        OnPropertyChanged(nameof(HighlightCaseSensitive));
        OnPropertyChanged(nameof(HighlightQuery));
        OnPropertyChanged(nameof(FileNameHighlightQuery));
        OnPropertyChanged(nameof(CanReplace));
        OnPropertyChanged(nameof(CanEditLines));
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

        var current = Array.IndexOf(ScopeCycle, Scope);
        if (current < 0)
            current = 0;

        var next = (current + Math.Sign(direction)) % ScopeCycle.Length;
        if (next < 0)
            next += ScopeCycle.Length;
        Scope = ScopeCycle[next];
    }

    [RelayCommand]
    private void ToggleReplace() => IsReplaceVisible = !IsReplaceVisible;

    [RelayCommand]
    private void CancelSearch()
    {
        _cts?.Cancel();
        IsBusy = false;
        StatusMessage = "検索を停止しました";
    }

    /// <summary>現在の結果ツリーに含まれる全ファイルグループ（フォルダー節点をたどって集める）。
    /// 全置換の対象集合・確認ダイアログの件数計算に使う（表示専用の <see cref="Results"/> と違い平坦なリスト）。</summary>
    public IReadOnlyList<SearchFileGroup> AllFileGroups()
    {
        var list = new List<SearchFileGroup>();
        void Walk(IEnumerable<object> nodes)
        {
            foreach (var node in nodes)
            {
                if (node is SearchFileGroup g) list.Add(g);
                else if (node is SearchFolderNode f) Walk(f.Children);
            }
        }
        Walk(Results);
        return list;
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
        if (string.IsNullOrEmpty(Query) || !CanReplace || SearchPdf.IsPdf(group.FullPath)) return 0;
        var count = _searchQuery.ReplaceInFile(group.FullPath, Query, ReplaceText, CaseSensitive, UseRegex);
        if (count > 0)
        {
            ScheduleSearch();
            FilesReplacedOnDisk?.Invoke(this, new[] { group.FullPath });
        }
        return count;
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
    public ObservableCollection<SearchLineEditItem> LineEdits { get; } = new();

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
        foreach (var item in LineEdits) item.PropertyChanged -= OnLineEditChanged;
        LineEdits.Clear();
        var count = 0;
        foreach (var group in ReplaceableFileGroups())
        {
            var first = true;
            foreach (var match in group.Matches
                         .Where(m => !m.IsTerminal && !m.IsPdfHit && !m.IsReplaced)
                         .GroupBy(m => m.Line).Select(g => g.First()).OrderBy(m => m.Line))
            {
                if (++count > MaxEditableLines)
                {
                    StatusMessage = $"一致した行が {MaxEditableLines} 行を超えるので、書き換えには並べません。絞り込んでから試してください。";
                    foreach (var item in LineEdits) item.PropertyChanged -= OnLineEditChanged;
                    LineEdits.Clear();
                    return;
                }
                var edit = new SearchLineEditItem(group.FullPath, group.RelativePath, match.Line, match.LineText, first);
                edit.PropertyChanged += OnLineEditChanged;
                LineEdits.Add(edit);
                first = false;
            }
        }
        IsEditingLines = LineEdits.Count > 0;
        OnPropertyChanged(nameof(ChangedLineCount));
    }

    private void OnLineEditChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SearchLineEditItem.IsChanged))
            OnPropertyChanged(nameof(ChangedLineCount));
    }

    [RelayCommand]
    private void CancelEditLines()
    {
        IsEditingLines = false;
        foreach (var item in LineEdits) item.PropertyChanged -= OnLineEditChanged;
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
        if (changed.Count == 0)
        {
            CancelEditLines();
            return (0, 0, 0);
        }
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
        CancelEditLines();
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
    public (int Files, int Matches) ReplaceAll()
    {
        if (string.IsNullOrEmpty(Query) || !CanReplace) return (0, 0);
        var files = 0;
        var matches = 0;
        var changedPaths = new List<string>();
        foreach (var g in ReplaceableFileGroups())
        {
            var n = _searchQuery.ReplaceInFile(g.FullPath, Query, ReplaceText, CaseSensitive, UseRegex);
            if (n > 0) { files++; matches += n; changedPaths.Add(g.FullPath); }
        }
        if (matches > 0)
        {
            ScheduleSearch();
            FilesReplacedOnDisk?.Invoke(this, changedPaths);
        }
        return (files, matches);
    }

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
        SearchRoot = ToRelative(fullPath);
    }

    /// <summary>検索の既定の開始フォルダー（FolderTree の表示ルート）を設定する。
    /// ルートが変わったら検索フォルダーもそこへ合わせる（明示的なルート変更なので追従させる）。</summary>
    public void SetDefaultRoot(string? fullPath)
    {
        _defaultRoot = ToRelative(fullPath);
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
            var value = ToRelative(fullPath);
            if (!seen.Add(Normalize(value)))
                return;
            var detail = fullPath is null ? "" : value;
            choices.Add(new SearchRootChoice(label, detail, value, isPin,
                string.Equals(Normalize(value), current, StringComparison.OrdinalIgnoreCase)));
        }

        Add("ワークスペース全体", null, isPin: false);
        if (_workspace.Folders.Count > 1)
            foreach (var folder in _workspace.Folders)
                Add(LabelFor(folder), folder, isPin: false);
        foreach (var pin in _pins?.AllPins ?? Array.Empty<string>())
            Add(LabelFor(pin), pin, isPin: true);
        return choices;
    }

    /// <summary>▾ の候補を選ぶ（<see cref="RootChoices"/> の1件）。</summary>
    public void SelectRootChoice(SearchRootChoice choice)
    {
        ActiveTab = null;
        SearchRoot = choice.Value;
    }

    /// <summary>フルパスを検索フォルダー欄用の表記へ変換する。単一ルートはワークスペースルートからの
    /// 相対パス（'/' 区切り）。マルチルートは先頭にそのフォルダーの表示名を付けた「フォルダー名/相対パス」
    /// （<see cref="EffectiveSearchRoot"/> が同じ表記を解決する）。基準そのもの＝空、
    /// ルート外・変換不可はフルパスのまま（サービス側でルート外は無視される）。</summary>
    private string ToRelative(string? fullPath)
    {
        if (string.IsNullOrEmpty(fullPath))
            return "";

        var owner = FindOwningFolder(fullPath);
        if (string.IsNullOrEmpty(owner))
            return fullPath;

        string rel;
        try
        {
            rel = System.IO.Path.GetRelativePath(owner, fullPath);
            if (rel.StartsWith("..", StringComparison.Ordinal) || System.IO.Path.IsPathRooted(rel))
                return fullPath;
            rel = rel == "." ? "" : rel.Replace('\\', '/');
        }
        catch
        {
            return fullPath;
        }

        if (_workspace.Folders.Count <= 1)
            return rel;

        var name = LabelFor(owner);
        return string.IsNullOrEmpty(rel) ? name : name + "/" + rel;
    }

    /// <summary>サービスへ渡す実際の検索開始フォルダー。空＝全ルート。単一ルートは <see cref="SearchRoot"/> を
    /// そのまま渡す（従来通りサービス側でワークスペースルート相対として解決）。マルチルートは先頭セグメントを
    /// ワークスペースフォルダーの表示名として解決し、絶対パスに組み立てて渡す（同名フォルダー・同名
    /// サブフォルダーの取り違えを防ぐ）。名前解決できなければそのまま渡す（サービス側の「各フォルダーへ
    /// 順に試す」フォールバックに任せる）。</summary>
    private string? EffectiveSearchRoot()
    {
        var raw = NullIfBlank(SearchRoot);
        if (raw is null || _workspace.Folders.Count <= 1)
            return raw;

        var normalized = raw.Replace('\\', '/');
        var slash = normalized.IndexOf('/');
        var rootName = slash >= 0 ? normalized[..slash] : normalized;
        var sub = slash >= 0 ? normalized[(slash + 1)..] : "";

        var folder = _workspace.Folders.FirstOrDefault(f =>
            string.Equals(LabelFor(f), rootName, StringComparison.OrdinalIgnoreCase));
        if (folder is null)
            return raw;
        if (string.IsNullOrEmpty(sub))
            return folder;
        try { return System.IO.Path.GetFullPath(sub, folder); }
        catch { return folder; }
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

    private CancellationTokenSource? _suggesting;

    /// <summary>箱の検索欄の候補。前の問い合わせはやめる。空の語ならやめるだけ。画面の語や結果には触らない。</summary>
    public async Task<IReadOnlyList<SearchSuggestion>> SuggestAsync(string text, SearchPlace? place)
    {
        _suggesting?.Cancel();
        var cts = _suggesting = new CancellationTokenSource();
        if (string.IsNullOrWhiteSpace(text))
            return [];
        try { return await _searchQuery.SuggestAsync(text, place, cts.Token); }
        catch (OperationCanceledException) { return []; }
    }

    /// <summary>入力が変わるたびに直前の検索をキャンセルし、少し待ってから再検索する。</summary>
    private void ScheduleSearch()
    {
        _cts?.Cancel();

        if (!HasSearchInput())
        {
            Results.Clear();
            StatusMessage = Scope == SearchScope.Advanced && !HasAdvancedCriteria()
                ? "条件を入力してください" : "";
            IsBusy = false;
            // クエリが空になったらエディタのハイライトも消す。
            ClearHighlightRequested?.Invoke(this, EventArgs.Empty);
            return;
        }

        var cts = new CancellationTokenSource();
        _cts = cts;
        _ = RunSearchAsync(cts.Token);
    }

    private async Task RunSearchAsync(CancellationToken ct)
    {
        try
        {
            await Task.Delay(160, ct); // 連続入力をまとめる
            IsBusy = true;

            switch (Scope)
            {
                case SearchScope.FileName:
                    await RunFindFilesAsync(ct);
                    break;
                case SearchScope.Advanced:
                    await RunAdvancedAsync(ct);
                    break;
                case SearchScope.Terminal:
                    await RunTerminalSearchAsync(ct);
                    break;
                case SearchScope.Class:
                    await RunSymbolSearchAsync(isClass: true, ct);
                    break;
                case SearchScope.Symbol:
                    await RunSymbolSearchAsync(isClass: false, ct);
                    break;
                default:
                    await RunGrepAsync(ct);
                    break;
            }
        }
        catch (OperationCanceledException) { /* 新しい入力に置き換わった */ }
        finally
        {
            if (!ct.IsCancellationRequested)
                IsBusy = false;
        }
    }

    /// <summary>ファイル内容を grep し、ファイル別にグルーピングして結果へ反映する。</summary>
    private async Task RunGrepAsync(CancellationToken ct)
    {
        var (include, exclude, root) = (NullIfBlank(IncludeGlob), NullIfBlank(ExcludeGlob), EffectiveSearchRoot());
        var result = Place is { } place
            ? await _searchQuery.GrepPlaceAsync(Query, CaseSensitive, UseRegex, include, exclude, place, ct)
            : await _searchQuery.GrepAsync(Query, CaseSensitive, UseRegex, include, exclude, root, ct);
        if (ct.IsCancellationRequested) return;
        ReplaceResults(result.Roots);
        StatusMessage = result.StatusMessage;
    }

    /// <summary>ファイル名を曖昧検索し、1ファイル1行（一致行なし）の結果として反映する。</summary>
    private async Task RunFindFilesAsync(CancellationToken ct)
    {
        var result = await _searchQuery.FindFilesAsync(Query, EffectiveSearchRoot(), ct);
        if (ct.IsCancellationRequested) return;
        ReplaceResults(result.Roots);
        StatusMessage = result.StatusMessage;
    }

    private async Task RunAdvancedAsync(CancellationToken ct)
    {
        if (!TryBuildAdvancedOptions(out var options, out var error))
        {
            ReplaceResults(Array.Empty<object>());
            StatusMessage = error;
            return;
        }
        var result = await _searchQuery.AdvancedAsync(options!, EffectiveSearchRoot(), ct);
        if (ct.IsCancellationRequested) return;
        ReplaceResults(result.Roots);
        StatusMessage = result.StatusMessage;
    }

    private bool HasSearchInput()
        => Scope == SearchScope.Advanced ? HasAdvancedCriteria() : !string.IsNullOrWhiteSpace(Query);

    private bool HasAdvancedCriteria()
        => !string.IsNullOrWhiteSpace(AdvancedFileName)
            || !string.IsNullOrWhiteSpace(AdvancedContent)
            || !string.IsNullOrWhiteSpace(AdvancedExtension)
            || AdvancedKind != SearchFileKind.Any
            || !string.IsNullOrWhiteSpace(AdvancedMinimumSize)
            || !string.IsNullOrWhiteSpace(AdvancedMaximumSize)
            || !string.IsNullOrWhiteSpace(AdvancedModifiedFrom)
            || !string.IsNullOrWhiteSpace(AdvancedModifiedTo);

    private bool TryBuildAdvancedOptions(out AdvancedSearchOptions? options, out string error)
    {
        options = null;
        error = "";
        if (!TryParseSize(AdvancedMinimumSize, out var minimum) || minimum < 0)
        {
            error = "最小サイズは 0 以上のバイト数（例: 10MB）で指定してください";
            return false;
        }
        if (!TryParseSize(AdvancedMaximumSize, out var maximum) || maximum < 0)
        {
            error = "最大サイズは 0 以上のバイト数（例: 10MB）で指定してください";
            return false;
        }
        if (minimum is { } min && maximum is { } max && min > max)
        {
            error = "サイズ範囲の最小値が最大値を超えています";
            return false;
        }
        if (!TryParseDate(AdvancedModifiedFrom, endOfDay: false, out var from)
            || !TryParseDate(AdvancedModifiedTo, endOfDay: true, out var to))
        {
            error = "更新日は yyyy-MM-dd などの形式で指定してください";
            return false;
        }
        if (from is { } start && to is { } end && start > end)
        {
            error = "更新日の開始が終了より後になっています";
            return false;
        }

        options = new AdvancedSearchOptions(
            NullIfBlank(AdvancedFileName), NullIfBlank(AdvancedContent), CaseSensitive, UseRegex,
            NullIfBlank(AdvancedExtension), AdvancedKind, minimum, maximum, from, to, 500);
        return true;
    }

    private static bool TryParseSize(string value, out long? size)
    {
        size = null;
        if (string.IsNullOrWhiteSpace(value)) return true;
        var text = value.Trim();
        var unit = "B";
        var number = text;
        foreach (var suffix in new[] { "KB", "MB", "GB", "B" })
        {
            if (!text.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) continue;
            unit = suffix;
            number = text[..^suffix.Length].Trim();
            break;
        }
        if (!double.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out var amount)
            || double.IsNaN(amount) || double.IsInfinity(amount)) return false;
        var multiplier = unit.ToUpperInvariant() switch { "KB" => 1024d, "MB" => 1024d * 1024, "GB" => 1024d * 1024 * 1024, _ => 1d };
        var result = amount * multiplier;
        if (result > long.MaxValue) return false;
        size = (long)Math.Ceiling(result);
        return true;
    }

    private static bool TryParseDate(string value, bool endOfDay, out DateTime? date)
    {
        date = null;
        if (string.IsNullOrWhiteSpace(value)) return true;
        if (!DateTime.TryParse(value.Trim(), CultureInfo.CurrentCulture,
                DateTimeStyles.AllowWhiteSpaces, out var parsed)) return false;
        if (endOfDay && parsed.TimeOfDay == TimeSpan.Zero)
            parsed = parsed.Date.AddDays(1).AddTicks(-1);
        date = parsed;
        return true;
    }

    /// <summary>この部屋のターミナルのタブ全部のテキストを検索し、タブごとのグループに一致を並べる（§24.67）。
    /// 供給口（<see cref="TerminalSearchProvider"/>）は ShellWindow が実ターミナルへ橋渡しする。</summary>
    private async Task RunTerminalSearchAsync(CancellationToken ct)
    {
        if (TerminalSearchProvider is not { } provider)
        {
            ReplaceResults(Array.Empty<object>());
            StatusMessage = "ターミナルがありません";
            return;
        }

        // 大小区別はターミナル検索では区別しない（コマンドパレットの $ 検索と揃える）。
        var hits = provider(Query, false).ToList();
        // まだ表示していないタブは常駐ホストの画面を探してもらう（表示済みのタブの後ろに並ぶ）。
        if (TerminalHostSearchProvider is { } host)
        {
            var more = await host(Query);
            if (ct.IsCancellationRequested) return;
            hits.AddRange(more);
        }
        if (hits.Count == 0)
        {
            ReplaceResults(Array.Empty<object>());
            StatusMessage = "一致なし";
            return;
        }

        const int max = 1000;
        var groups = TerminalSearchGroups(hits.Take(max));
        // ターミナルはフォルダー階層を持たないので、タブごとのグループをルート直下に並べる。
        ReplaceResults(_treeMapper.Map(groups));
        var tabs = groups.Count > 1 ? $"（{groups.Count} タブ）" : "";
        StatusMessage = (hits.Count > max ? $"{max}+ 件" : $"{hits.Count} 件") + tabs;
    }

    /// <summary>ターミナル検索の一致をタブごとのグループにする。並びは供給口が返した順（前面のタブが先）を保つ——
    /// 木の組み立ては名前で並べ替えるので、見出しの頭に順番を振って押さえる。見出しの「/」はフォルダーの区切りに
    /// 読まれるので全角にする。</summary>
    internal static IReadOnlyList<SearchFileGroup> TerminalSearchGroups(IEnumerable<TerminalSearchHit> hits)
    {
        var byTab = hits.GroupBy(h => h.TabId).ToList();
        return byTab.Select((g, i) =>
        {
            var title = (g.First().TabTitle is { Length: > 0 } t ? $"ターミナル「{t}」" : "ターミナル").Replace('/', '／');
            var label = byTab.Count > 1 ? $"{i + 1}. {title}" : title;
            return new SearchFileGroup("", label, g.Select(SearchMatchItem.ForTerminal));
        }).ToList();
    }

    /// <summary>接続中の言語サーバーへワークスペースシンボル検索を投げ、ファイル別にグルーピングして
    /// 結果へ反映する。供給口（<see cref="SymbolSearchProvider"/>）は ShellWindow が接続中のLSPマネージャーへ
    /// 橋渡しする（コード編集タブが1つも開いていない／未接続なら「言語サーバーが未接続」と表示する）。</summary>
    private async Task RunSymbolSearchAsync(bool isClass, CancellationToken ct)
    {
        var label = isClass ? "クラス" : "シンボル";
        if (SymbolSearchProvider is not { } provider)
        {
            ReplaceResults(Array.Empty<object>());
            StatusMessage = "言語サーバーが未接続です（対象コードのファイルを開いてください）";
            return;
        }

        var result = await provider(Query, isClass, ct);
        if (ct.IsCancellationRequested) return;

        if (!result.HasConnection)
        {
            ReplaceResults(Array.Empty<object>());
            StatusMessage = "言語サーバーが未接続です（対象コードのファイルを開いてください）";
            return;
        }
        if (result.Symbols.Count == 0)
        {
            ReplaceResults(Array.Empty<object>());
            StatusMessage = $"一致なし（{label}）";
            return;
        }

        const int max = 500;
        var groups = result.Symbols.Take(max)
            .Select(ToSymbolMatch)
            .Where(m => m is not null)
            .GroupBy(m => m!.Value.FullPath, StringComparer.OrdinalIgnoreCase)
            .Select(g => new SearchFileGroup(g.Key, ToRelative(g.Key),
                g.Select(m => SearchMatchItem.ForSymbol(m!.Value.FullPath, ToRelative(m!.Value.FullPath), m!.Value.Line, m!.Value.Column, m!.Value.Preview))))
            .ToList();
        ReplaceResults(_treeMapper.Map(groups));
        StatusMessage = result.Symbols.Count > max ? $"{max}+ 件" : $"{result.Symbols.Count} 件";
    }

    /// <summary>1シンボルをファイルパス・ジャンプ位置・表示テキストへ変換する。ローカルパスへ解決できない
    /// （<see cref="LspLocalPath.TryFromUri"/> が null を返す）シンボルは除外する。</summary>
    private static (string FullPath, int Line, int Column, string Preview)? ToSymbolMatch(LspSymbolInformation symbol)
    {
        var path = LspLocalPath.TryFromUri(symbol.Location?.Uri);
        if (path is null) return null;
        var line = (symbol.Location?.Range?.Start?.Line ?? 0) + 1;
        var column = (symbol.Location?.Range?.Start?.Character ?? 0) + 1;
        var preview = string.IsNullOrEmpty(symbol.ContainerName) ? symbol.Name : $"{symbol.Name}  ·  {symbol.ContainerName}";
        return (path, line, column, preview);
    }

    /// <summary>組み上がった結果ツリーを UI の <see cref="Results"/> へ一括反映する（UI スレッド）。
    /// 重いツリー構築は <see cref="SearchPanelQuery"/>（バックグラウンドの <see cref="SearchResultTreeMapper.Map"/>）で
    /// 済ませてあるので、ここはトップレベル節点を並べ替え済みで足すだけ。配下の描画コストは
    /// View 側（SearchPanelView の結果ツリー）の UI 仮想化が抑える。</summary>
    private void ReplaceResults(IReadOnlyList<object> roots)
    {
        Results.Clear();
        foreach (var child in roots)
            Results.Add(child);
    }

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
        OnPropertyChanged(nameof(IsViewingTab));
        OnPropertyChanged(nameof(DisplayedResults));
        OnPropertyChanged(nameof(CanPinResults));
        OnPropertyChanged(nameof(CanEditLines));
        OnPropertyChanged(nameof(CanReplace));
        OnPropertyChanged(nameof(HighlightQuery));
        OnPropertyChanged(nameof(FileNameHighlightQuery));
        OnPropertyChanged(nameof(HighlightUseRegex));
        OnPropertyChanged(nameof(HighlightCaseSensitive));
        OnPropertyChanged(nameof(HighlightTerm));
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
