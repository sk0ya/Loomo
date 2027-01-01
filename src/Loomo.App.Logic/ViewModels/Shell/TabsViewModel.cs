using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Windows.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using sk0ya.Loomo.Services.Terminal;

namespace sk0ya.Loomo.App.ViewModels;

public enum TabEntryKind
{
    Terminal,
    Editor,
    Browser,
    /// <summary>Viewer ペインのタブ（§44.2）。並びと実体は Viewer ペインが持ち、ここへは写すだけ。</summary>
    Viewer
}

public sealed partial class TabEntryViewModel : ObservableObject
{
    public TabEntryViewModel(TabEntryKind kind, string title, bool isActive = true, ImageSource? icon = null)
        : this(Guid.NewGuid(), kind, title, isActive, icon)
    {
    }

    public TabEntryViewModel(Guid id, TabEntryKind kind, string title, bool isActive = true, ImageSource? icon = null)
    {
        Id = id;
        Kind = kind;
        _title = title;
        _isActive = isActive;
        _icon = icon;
    }

    public Guid Id { get; }
    public TabEntryKind Kind { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RowTitle))]
    private string _title;
    [ObservableProperty] private bool _isActive;
    [ObservableProperty] private ImageSource? _icon;

    /// <summary>ファイル種別アイコン（<see cref="FileIcons"/>）の索引。テーマの明暗が変わると同じ絵を
    /// 別配色で引き直す必要があるため、描画済みの <see cref="Icon"/> とは別に覚えておく。
    /// favicon を出すブラウザタブのように種別アイコンを使わないものは -1。</summary>
    public int IconIndex { get; private set; } = -1;

    /// <summary>種別アイコンを索引で差し替える（索引と描画済みの絵を必ず同時に更新する）。</summary>
    public void SetFileIcon(int index)
    {
        IconIndex = index;
        Icon = FileIcons.ImageFor(index);
    }

    /// <summary>種別アイコンではない絵（ブラウザの favicon）を直接与える。以後この行はテーマ切替で
    /// 引き直さない。</summary>
    public void SetCustomIcon(ImageSource? icon)
    {
        IconIndex = -1;
        Icon = icon;
    }

    /// <summary>テーマの明暗が変わってアイコンの配色が入れ替わったとき、引き直させる。</summary>
    public void RefreshIcon()
    {
        if (IconIndex >= 0)
            Icon = FileIcons.ImageFor(IconIndex);
    }

    /// <summary>プレビュータブ（FolderTree の単クリックで開き、編集するまで確定しない）。タイトルを斜体で表示する。</summary>
    [ObservableProperty] private bool _isPreview;

    /// <summary>未保存の変更がある（Editor タブのみ）。見出しの「 *」と同じ状態で、ペインのヘッダーは
    /// パスから名前を組み立てるので見出しとは別にここで持つ。</summary>
    [ObservableProperty] private bool _isModified;

    /// <summary>実ファイルがディスクから消えている（Editor タブのみ）。見出しを取り消し線にし、
    /// 「エクスプローラーで表示」は最も近い存在する親フォルダーを開く。</summary>
    [ObservableProperty] private bool _isMissing;

    /// <summary>実ファイルの絶対パス（Editor タブのみ。Untitled／仮想ドキュメントは null）。
    /// 「パスをコピー」「エクスプローラーで表示」の表示可否・対象に使う。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanOpenInOtherRoom), nameof(HasRealFile))]
    private string? _filePath;

    /// <summary>実ファイルを開いているエディタタブか（右クリック「ほかのワークツリーで」の表示可否・§24.80）。</summary>
    public bool HasRealFile => Kind == TabEntryKind.Editor && FilePath is { Length: > 0 } path && Path.IsPathRooted(path);

    /// <summary>このタブのファイルのエラー・警告の数（§24.33）。ファイルを持たないタブと問題の無いファイルは null。</summary>
    [ObservableProperty] private ProblemMark? _problemMark;

    /// <summary>人が付けた名前（Terminal タブのみ。未設定は null）。見出しは「名前 · シェルのタイトル」になり、
    /// シェルが付けるタイトル（実行中のコマンド等）は名前を付けても見え続ける。</summary>
    [ObservableProperty] private string? _customName;

    /// <summary>人が付けた色の鍵（Terminal タブのみ・§24.63）。色そのものは <see cref="TerminalTabColors"/> が持つ。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ColorBrush), nameof(HasColor))]
    private string? _colorKey;

    public Brush? ColorBrush => TerminalTabColors.BrushFor(ColorKey);
    public bool HasColor => ColorBrush is not null;

    /// <summary>人が付けたメモ（Terminal タブのみ・§24.73）。「このタブは本番の DB にトンネルを張っている」のような、名前には長すぎる覚え書き。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNote), nameof(NoteFirstLine))]
    private string? _note;

    public bool HasNote => !string.IsNullOrEmpty(Note);

    /// <summary>行に出すメモの 1 行目（全文はツールチップ）。</summary>
    public string? NoteFirstLine => Note?.Split('\n')[0].TrimEnd('\r');

    /// <summary>ターミナルの行の 2 行目（§24.53）：「場所 (ブランチ) · 最後のコマンド ✓ · 3分前」／走っている間は
    /// 「▶ コマンド · 経過」。ターミナル以外と、まだ何も分かっていないタブは null（1 行の行のまま）。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTerminalSummary), nameof(RowSummary))]
    private string? _terminalSummary;

    /// <summary>場所 (ブランチ) だけ（Claude Code が居る行の 2 行目に使う・§38.10）。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RowSummary))]
    private string? _terminalPlace;

    /// <summary>そのタブで動いている Claude Code の状態（居なければ null・§38.10）。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AgentLabel), nameof(HasAgent), nameof(IsAgentBlocked), nameof(IsAgentMaybeReply),
        nameof(IsAgentTurnEnded), nameof(RowSummary), nameof(RowTitle), nameof(HasTerminalSummary))]
    internal partial ClaudeAgentState? AgentState { get; set; }

    /// <summary>2 行目の先頭に出す Claude の状態（「● 承認待ち」など。一覧・動いているものと同じ語）。</summary>
    public string? AgentLabel => AgentState is { } state ? ClaudeAgentTab.Label(state) : null;
    public bool HasAgent => AgentState is not null;
    /// <summary>承認か質問の答えを待って止まっている。</summary>
    public bool IsAgentBlocked => AgentState is { } state && ClaudeAgentTab.IsBlocked(state);
    public bool IsAgentMaybeReply => AgentState == ClaudeAgentState.MaybeReply;
    public bool IsAgentTurnEnded => AgentState == ClaudeAgentState.TurnEnded;

    /// <summary>Claude がいまの状態になってからの時間（§38.10.1）。作業中は秒まで、ほかは分まで。分からない・1 分未満の待ちは null。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RowSummary))]
    private string? _agentElapsed;

    /// <summary>Claude の状態とその始まりを入れる（居なければ null）。</summary>
    internal void SetAgent(ClaudeAgentTab? agent, DateTime nowUtc)
    {
        AgentState = agent?.State;
        AgentElapsed = agent?.SinceUtc is not { } since ? null
            : agent.State == ClaudeAgentState.Working ? TerminalTabSummary.Elapsed(nowUtc - since)
            : TerminalTabSummary.Minutes(nowUtc - since);
    }

    /// <summary>2 行目の残り。Claude が居る行は、いまの状態になってからの時間と場所（「▶ claude」は状態の言い直しなので出さない）。</summary>
    public string? RowSummary => !HasAgent ? TerminalSummary
        : (AgentElapsed is { } elapsed ? " " + elapsed : "") + (string.IsNullOrEmpty(TerminalPlace) ? "" : " · " + TerminalPlace);

    /// <summary>行の見出し。状態を 2 行目に言葉で出すので、Claude のタイトルの印（◐ ✳）は外す。</summary>
    public string RowTitle => HasAgent ? ClaudeCodeTitle.Subject(Title) ?? Title : Title;

    /// <summary>2 行目のツールチップ（省略しない場所・ブランチ・コマンド・終了コード）。</summary>
    [ObservableProperty] private string? _terminalSummaryToolTip;

    /// <summary>前面でコマンドが走っている（2 行目をアクセント色にする）。</summary>
    [ObservableProperty] private bool _isTerminalRunning;

    /// <summary>最後に終わったコマンドが失敗した（2 行目の印を赤にする）。</summary>
    [ObservableProperty] private bool _isTerminalLastFailed;

    public bool HasTerminalSummary => HasAgent || !string.IsNullOrEmpty(TerminalSummary);

    /// <summary>名前を付けられる種別か（右クリックの「名前を付ける…」の表示可否）。</summary>
    public bool CanRename => Kind == TabEntryKind.Terminal;

    /// <summary>別ウィンドウへ出す項目の名前。ターミナルだけは複製ではなく移動（§21.4.1）。</summary>
    public string DetachHeader => Kind == TabEntryKind.Terminal ? "別ウィンドウへ移す" : "別ウィンドウで開く";

    /// <summary>棚へ下げられる種別か（§24.29）。ターミナルは帯から外すとシェルが死ぬので下げない。</summary>
    public bool CanShelve => Kind is TabEntryKind.Editor or TabEntryKind.Browser;

    /// <summary>エディタの行か（右クリックの「新しいファイル…」の表示可否）。</summary>
    public bool IsEditor => Kind == TabEntryKind.Editor;

    /// <summary>ピン留め（§24.29）。上限の枚数に数えず、自動では棚へ下げない。棚を持つ種別だけ。</summary>
    [ObservableProperty] private bool _isPinned;

    /// <summary>まとめて扱うために選んでいる（Ctrl／Shift＋クリック・§24.130）。前に出ているタブ（IsActive）とは別。</summary>
    [ObservableProperty] private bool _isSelected;

    /// <summary>ほかのタブと並べて映している（§24.131）。右クリックを開くときに確かめる。</summary>
    [ObservableProperty] private bool _isTiled;

    /// <summary>タイル表示の組の印（§24.131）。組に入っていなければ null。</summary>
    [ObservableProperty] private TabTileMark? _tileMark;

    /// <summary>同じ組のどれかの行にカーソルがある（どれとどれが組かを見せる）。</summary>
    [ObservableProperty] private bool _isTileLit;

    /// <summary>TABS の種別表示設定を GroupStyle の中身へ反映する。</summary>
    [ObservableProperty] private bool _isGroupShown = true;

    /// <summary>ブラウザタブのいまの URL（「URL をコピー」の対象・§24.46）。ブラウザ以外は null。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanOpenInOtherRoom))]
    private string? _browserUrl;

    /// <summary>右クリック「他の Loomo で開く」の表示可否：渡せるファイルか URL を持っている。</summary>
    public bool CanOpenInOtherRoom => Kind != TabEntryKind.Viewer && OtherRoomOpen.RequestFor(FilePath, BrowserUrl) is not null;

    /// <summary>ブラウザタブの現在URLから求めたホスト名。ブラウザ以外は null。</summary>
    public string? BrowserDomain { get; private set; }

    /// <summary>Viewer のタブの説明（パスと見せ方）。Viewer 以外は null。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RowToolTip))]
    private string? _viewerToolTip;

    /// <summary>見ていないので休ませたブラウザのタブ（ページを閉じてメモリを空けた）。名前を薄く出す。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RowToolTip))]
    private bool _isSleeping;

    /// <summary>行に出す説明：Viewer の説明か、休んでいるタブの説明。どちらでもなければ出さない。</summary>
    public string? RowToolTip => ViewerToolTip ?? (IsSleeping ? BrowserTabSleepPolicy.SleepingToolTip : null);

    public string GroupLabel => Kind switch
    {
        TabEntryKind.Editor => "エディタ",
        TabEntryKind.Browser => "ブラウザ",
        TabEntryKind.Viewer => "Viewer",
        _ => "ターミナル",
    };

    public int GroupOrder => Kind switch
    {
        TabEntryKind.Editor => 0,
        TabEntryKind.Browser => 1,
        TabEntryKind.Viewer => 3,
        _ => 2,
    };

    /// <summary>ブラウザのURLを表示グループへ反映する。</summary>
    public void SetBrowserUrl(string? url)
    {
        if (Kind != TabEntryKind.Browser)
            return;

        BrowserUrl = string.IsNullOrWhiteSpace(url) ? null : url;
        var domain = TryGetBrowserDomain(url);
        if (string.Equals(BrowserDomain, domain, StringComparison.Ordinal))
            return;

        BrowserDomain = domain;
        OnPropertyChanged(nameof(BrowserDomain));
    }

    private static string? TryGetBrowserDomain(string? url)
    {
        return Uri.TryCreate(url, UriKind.Absolute, out var uri) && !string.IsNullOrWhiteSpace(uri.Host)
            ? uri.Host.TrimEnd('.').ToLowerInvariant() : null;
    }
}

/// <summary>タブの上限の選択肢1つ（TABS の設定ビューの「5枚／10枚／15枚…」・§24.29）。</summary>
public sealed partial class ShelveLimitOptionViewModel : ObservableObject
{
    public ShelveLimitOptionViewModel(int count) => Count = count;

    public int Count { get; }
    public string Label => $"{Count}枚";

    [ObservableProperty] private bool _isSelected;
}

/// <summary>Browser配下に表示する、複数タブのドメインサブグループ。</summary>
public sealed partial class TabDomainGroupViewModel : ObservableObject
{
    public TabDomainGroupViewModel(string domain, IEnumerable<TabEntryViewModel> tabs, bool isExpanded = true)
    {
        Domain = string.IsNullOrEmpty(domain) ? "その他" : domain;
        foreach (var tab in tabs)
            Tabs.Add(tab);
        _isExpanded = isExpanded;
    }

    public string Domain { get; }
    public ObservableCollection<TabEntryViewModel> Tabs { get; } = new();

    [ObservableProperty] private bool _isExpanded;
}

/// <summary>見出しの設定ビューと一覧のグループ見出しに出す「種別」1行（エディタ／ブラウザ／ターミナル）。
/// 一覧の行と同じ「アイコン＋名前＋件数」を持ち、押すとその種別の出し入れが切り替わる。出す／隠すの
/// 正本はここ——<see cref="TabsViewModel.ShowEditorTabs"/> 等はこの行への窓口で、二重の真実を作らない。</summary>
public sealed partial class TabKindRowViewModel : ObservableObject
{
    public TabKindRowViewModel(
        TabEntryKind kind,
        string label,
        string automationId,
        ObservableCollection<TabEntryViewModel> tabs)
    {
        Kind = kind;
        Label = label;
        AutomationId = automationId;
        Tabs = tabs;
    }

    public TabEntryKind Kind { get; }

    /// <summary>行に出す名前（「エディタ」）。</summary>
    public string Label { get; }

    /// <summary>実機検証が掴む識別子。</summary>
    public string AutomationId { get; }

    /// <summary>一覧の行と同じ 16x16 の線画（テーマの明暗が変わると引き直す）。</summary>
    [ObservableProperty] private ImageSource? _icon;

    /// <summary>その種別がいま持っているタブ数。隠していても数は出す（「無くなった」に見せない）。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTabs), nameof(HasContent))]
    private int _count;

    /// <summary>一覧でこの種別のグループが持つタブ。設定が OFF のときもグループ見出しは残し、
    /// このコレクションの中身だけを折りたたむ。</summary>
    public ObservableCollection<TabEntryViewModel> Tabs { get; }

    /// <summary>この種別のうち、サブグループ見出しを付けず直接表示するタブ。</summary>
    public RowCollection<TabEntryViewModel> DirectTabs { get; } = new();

    /// <summary>Browserだけが持つドメインサブグループ。Editor／Terminalは常に空。</summary>
    public ObservableCollection<TabDomainGroupViewModel> DomainGroups { get; } = new();

    /// <summary>タブが存在する種別だけ、一覧のグループ見出しを出す。</summary>
    public bool HasTabs => Count > 0;

    /// <summary>グループを出すか（タブが無くても棚に何かあれば出す——そこから戻せるように）。</summary>
    public bool HasContent => HasTabs || HasShelfItems;

    /// <summary>この種別を一覧に並べるか。</summary>
    [ObservableProperty] private bool _isShown = true;

    /// <summary>この種別の棚（§24.29）。グループの末尾に畳んで出す。ターミナルは棚を持たない（null）。</summary>
    public ObservableCollection<ShelvedTabEntryViewModel>? ShelfItems { get; private set; }

    public bool HasShelfItems => ShelfItems is { Count: > 0 };

    public int ShelfCount => ShelfItems?.Count ?? 0;

    /// <summary>棚を開いているか。既定は畳む（棚は普段は見ないもの）。</summary>
    [ObservableProperty] private bool _isShelfExpanded;

    internal void AttachShelf(ObservableCollection<ShelvedTabEntryViewModel> items)
    {
        ShelfItems = items;
        items.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(HasShelfItems));
            OnPropertyChanged(nameof(ShelfCount));
            OnPropertyChanged(nameof(HasContent));
        };
        OnPropertyChanged(nameof(ShelfItems));
    }
}

/// <summary>Terminal / Editor / Browser のタブ相当情報をサイドバーへ表示する。</summary>
public sealed partial class TabsViewModel : ObservableObject
{
    /// <summary>ターミナルのタブに出す絵は PowerShell（.ps1）のアイコンを流用する。</summary>
    private static readonly int TerminalIconIndex = FileIcons.IndexFor("terminal.ps1", isDirectory: false);
    /// <summary>Viewer の種別の絵は HTML のアイコンを流用する（行は開いたファイルの種類の絵）。</summary>
    private static readonly int ViewerIconIndex = FileIcons.IndexFor("viewer.html", isDirectory: false);

    private readonly TabIconService _icons;
    private readonly LoomoSettings? _settings;
    private readonly SettingsStore? _settingsStore;
    private readonly IWorkspaceService? _workspace;
    private readonly TabKindRowViewModel _editorKind;
    private readonly TabKindRowViewModel _browserKind;
    private readonly TabKindRowViewModel _terminalKind;
    private readonly TabKindRowViewModel _viewerKind;
    private bool _groupBrowserTabsByDomain;

    public ObservableCollection<TabEntryViewModel> TerminalTabs { get; } = new();
    public ObservableCollection<TabEntryViewModel> ViewerTabs { get; } = new();
    public ObservableCollection<TabEntryViewModel> EditorTabs { get; } = new();
    public ObservableCollection<TabEntryViewModel> BrowserTabs { get; } = new();
    public ObservableCollection<TabEntryViewModel> AllTabs { get; } = new();

    /// <summary>3種のタブを1つの一覧としてグループ化する表示用ビュー。</summary>
    public ICollectionView TabsView { get; }

    public event EventHandler<TabEntryViewModel>? TabActivated;
    public event EventHandler<TabEntryViewModel>? TabCloseRequested;
    /// <summary>「他のタブを閉じる」：同じ Kind（Terminal/Editor/Browser）内の他タブを閉じる。</summary>
    public event EventHandler<TabEntryViewModel>? TabCloseOthersRequested;
    /// <summary>「すべて閉じる」：同じ Kind 内の全タブを閉じる。</summary>
    public event EventHandler<TabEntryViewModel>? TabCloseAllRequested;
    /// <summary>「これより後のタブを閉じる」：同じ Kind の並び（番号の並び）で、このタブより後ろを閉じる（§24.89）。</summary>
    public event EventHandler<TabEntryViewModel>? TabCloseAfterRequested;
    /// <summary>「これより前のタブを閉じる」：同じ Kind の並びで、このタブより前を閉じる（§24.89）。</summary>
    public event EventHandler<TabEntryViewModel>? TabCloseBeforeRequested;
    /// <summary>「別ウィンドウで開く」：このタブをフローティングウィンドウへ切り離す（ターミナルは移動、ほかは複製）。</summary>
    public event EventHandler<TabEntryViewModel>? TabDetachRequested;
    /// <summary>「名前を付ける…」：タブに人が付けた名前を設定・解除する（Terminal のみ）。</summary>
    public event EventHandler<TabEntryViewModel>? TabRenameRequested;

    /// <summary>「メモ…」：Terminal タブのメモを書く・消す（§24.73）。</summary>
    public event EventHandler<TabEntryViewModel>? TabNoteRequested;

    /// <summary>「新しいタブで Claude Code を起動」：Terminal タブと同じフォルダーの新しいタブで起動する。</summary>
    public event EventHandler<TabEntryViewModel>? ClaudeInNewTabRequested;
    /// <summary>行を選ばずに Claude Code を起こす（＋・空いている所・ターミナルの見出しの右クリック）。場所は前に出ているターミナルと同じ。</summary>
    public event EventHandler? ClaudeNewRequested;

    /// <summary>「切り替えずに覗く」：Terminal タブの画面の末尾を見て 1 行送る（§24.108）。窓の中身は ShellWindow が作って <see cref="Peek"/> に入れる。</summary>
    public event EventHandler<TabEntryViewModel>? TerminalPeekRequested;

    /// <summary>いま開いている覗き窓。閉じていれば null。</summary>
    [ObservableProperty] private TerminalPeekViewModel? _peek;

    partial void OnPeekChanged(TerminalPeekViewModel? oldValue, TerminalPeekViewModel? newValue) => oldValue?.Dispose();

    /// <summary>行の右クリック「切り替えずに覗く」（Terminal のみ）。窓を出す位置はビューが覚えておく。</summary>
    public void RequestTerminalPeek(TabEntryViewModel? tab)
        => Ask(TerminalPeekRequested, tab, tab?.CanRename == true);

    public void ClosePeek() => Peek = null;

    /// <summary>Terminal タブの色が変わった（§24.63）。</summary>
    public event EventHandler<TabEntryViewModel>? TabColorChanged;
    /// <summary>「新しいタブ」：指定の種別で空のタブを1つ開く（見出しの＋・行の右クリック）。</summary>
    public event EventHandler<TabEntryKind>? TabNewRequested;
    /// <summary>「新しいファイル…」：名前（拡張子）を決めてディスクにファイルを作り、エディタで開く。引数は右クリックした行
    /// （見出しの＋からは null）——作る場所はその行のファイルの隣（<see cref="NewEditorFileTarget"/>）。</summary>
    public event EventHandler<TabEntryViewModel?>? EditorFileNewRequested;
    /// <summary>行の右クリック「棚へ下げる」（§24.29）。</summary>
    public event EventHandler<TabEntryViewModel>? TabShelveRequested;

    /// <summary>見出しの件数表示。<b>いま一覧に出ている</b>タブだけを数える——種別を隠しているのに
    /// 隠した分まで数えると、並んでいる行数と食い違って見出しが嘘をつく。</summary>
    public int TotalCount
        => Kinds.Where(kind => kind.IsShown).Sum(kind => kind.Tabs.Count);

    /// <summary>見出しクリックで開く設定ビュー（表示する種別を選ぶ）が開いているか。
    /// 面そのものの出し入れは ActivityBar が担うので、見出しクリックはこちらに使える。</summary>
    [ObservableProperty] private bool _isSettingsOpen;

    /// <summary>設定ビューに出す種別の行（並びは一覧と同じ エディタ → ブラウザ → ターミナル）。</summary>
    public IReadOnlyList<TabKindRowViewModel> Kinds { get; }

    /// <summary>タブの棚（§24.29）。</summary>
    public TabShelfViewModel Shelf { get; }

    /// <summary>タブが上限を超えたら、いちばん長く見ていないものを棚へ自動で下げるか。</summary>
    public bool AutoShelve
    {
        get => _settings?.TabsPanel.AutoShelve ?? true;
        set
        {
            if (_settings is null || _settings.TabsPanel.AutoShelve == value)
                return;
            SettingsStore.Change(_settingsStore, _settings, s => s.TabsPanel.AutoShelve = value);
            OnPropertyChanged();
        }
    }

    /// <summary>タブの上限の選択肢。</summary>
    public IReadOnlyList<ShelveLimitOptionViewModel> ShelveLimitOptions { get; }

    /// <summary>種類ごとのタブの上限（ピン留めは数えない）。</summary>
    public int AutoShelveLimit => TabShelfPolicy.Limit(_settings?.TabsPanel.AutoShelveLimit ?? TabShelfPolicy.DefaultLimit);

    [RelayCommand]
    private void SelectShelveLimit(ShelveLimitOptionViewModel? option)
    {
        if (option is null || _settings is null)
            return;
        SettingsStore.Change(_settingsStore, _settings, s => s.TabsPanel.AutoShelveLimit = option.Count);
        foreach (var o in ShelveLimitOptions)
            o.IsSelected = ReferenceEquals(o, option);
        OnPropertyChanged(nameof(AutoShelveLimit));
        ShelveLimitChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>上限を変えた（下げたら、その場で超えた分を棚へ）。</summary>
    public event EventHandler? ShelveLimitChanged;

    /// <summary>エディタのタブを一覧に出すか。隠しても閉じるわけではなく、この一覧に出さないだけ。</summary>
    public bool ShowEditorTabs { get => _editorKind.IsShown; set => _editorKind.IsShown = value; }

    /// <summary>ブラウザのタブを一覧に出すか。</summary>
    public bool ShowBrowserTabs { get => _browserKind.IsShown; set => _browserKind.IsShown = value; }

    /// <summary>TABS内のブラウザタブをURLのホスト名ごとにまとめるか。</summary>
    public bool GroupBrowserTabsByDomain
    {
        get => _groupBrowserTabsByDomain;
        set
        {
            if (_groupBrowserTabsByDomain == value)
                return;

            _groupBrowserTabsByDomain = value;
            RefreshTabGroupProviders();
            TabsView.Refresh();
            Persist();
        }
    }

    /// <summary>ターミナルのタブを一覧に出すか。</summary>
    public bool ShowTerminalTabs { get => _terminalKind.IsShown; set => _terminalKind.IsShown = value; }

    /// <summary>Viewer のタブを一覧に出すか。</summary>
    public bool ShowViewerTabs { get => _viewerKind.IsShown; set => _viewerKind.IsShown = value; }

    /// <summary>いずれかの種別を隠している＝一覧に絞りが効いている。見出しの ⚙ に印を残すのに使う
    /// ——開かなくても「全部は出ていない」と分かる必要がある。</summary>
    public bool IsFiltered => Kinds.Any(kind => !kind.IsShown);

    // ===== ペインのヘッダーに出す「いま見ているもの」 =====
    // 帯には、空いている幅に収まるだけのタブを出す（PaneHeaderTabs・§21.4）。

    /// <summary>各ペインのアクティブなタブ（無ければ null）。</summary>
    [ObservableProperty] private TabEntryViewModel? _activeTerminalTab;
    [ObservableProperty] private TabEntryViewModel? _activeEditorTab;
    [ObservableProperty] private TabEntryViewModel? _activeBrowserTab;

    /// <summary>各ペインのヘッダーに出すタブ。</summary>
    public PaneHeaderTabs TerminalHeader { get; }
    public PaneHeaderTabs EditorHeader { get; }
    public PaneHeaderTabs BrowserHeader { get; }

    public TabsViewModel()
        : this(new TabIconService())
    {
    }

    public TabsViewModel(
        TabIconService icons,
        LoomoSettings? settings = null,
        SettingsStore? settingsStore = null,
        IWorkspaceService? workspace = null)
    {
        _icons = icons;
        _settings = settings;
        _settingsStore = settingsStore;
        _workspace = workspace;
        TerminalHeader = new(ActivateTabCommand, CloseTabCommand, RequestMove);
        EditorHeader = new(ActivateTabCommand, CloseTabCommand, RequestMove);
        BrowserHeader = new(ActivateTabCommand, CloseTabCommand, RequestMove);
        _editorKind = new(TabEntryKind.Editor, "エディタ", "TabsShowEditorToggle", EditorTabs);
        _browserKind = new(TabEntryKind.Browser, "ブラウザ", "TabsShowBrowserToggle", BrowserTabs);
        _terminalKind = new(TabEntryKind.Terminal, "ターミナル", "TabsShowTerminalToggle", TerminalTabs);
        _viewerKind = new(TabEntryKind.Viewer, "Viewer", "TabsShowViewerToggle", ViewerTabs);
        Kinds = [_editorKind, _browserKind, _terminalKind, _viewerKind];
        Shelf = new TabShelfViewModel(() => _icons.GetBrowserDefaultIcon());
        _editorKind.AttachShelf(Shelf.EditorItems);
        _browserKind.AttachShelf(Shelf.BrowserItems);
        var limit = AutoShelveLimit;
        ShelveLimitOptions = TabShelfPolicy.LimitChoices
            .Select(c => new ShelveLimitOptionViewModel(c) { IsSelected = c == limit })
            .ToList();
        _groupBrowserTabsByDomain = settings?.TabsPanel.GroupBrowserByDomain ?? false;
        TabsView = CollectionViewSource.GetDefaultView(AllTabs);
        TabsView.GroupDescriptions.Add(new PropertyGroupDescription(nameof(TabEntryViewModel.GroupLabel)));
        TabsView.SortDescriptions.Add(new SortDescription(
            nameof(TabEntryViewModel.GroupOrder), ListSortDirection.Ascending));
        // 保存済みの選択は購読前に入れる（起動しただけで書き戻さない）。
        _editorKind.IsShown = settings?.TabsPanel.ShowEditor ?? true;
        _browserKind.IsShown = settings?.TabsPanel.ShowBrowser ?? true;
        _terminalKind.IsShown = settings?.TabsPanel.ShowTerminal ?? true;
        _viewerKind.IsShown = settings?.TabsPanel.ShowViewer ?? true;
        foreach (var kind in Kinds)
        {
            kind.PropertyChanged += OnKindRowChanged;
            kind.Tabs.CollectionChanged += OnTabCollectionChanged;
        }
        RefreshKindIcons();
        // アプリと同じ寿命なので解除は要らない（フォルダーツリーと同じ扱い）。
        FileIcons.PaletteChanged += (_, _) => RefreshIcons();
    }

    private void OnTabCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        AllTabs.Clear();
        NotifySelection();   // 選んでいたタブが閉じられたとき
        foreach (var tab in Kinds.SelectMany(kind => kind.Tabs)) AllTabs.Add(tab);
        ApplyTileMarks();
        RefreshTabGroupProviders();
        TabsView.Refresh();
        NotifyCounts();
        RefreshActiveTabs();
    }

    private void RefreshActiveTabs()
    {
        ActiveTerminalTab = TerminalTabs.FirstOrDefault(t => t.IsActive);
        ActiveEditorTab = EditorTabs.FirstOrDefault(t => t.IsActive);
        ActiveBrowserTab = BrowserTabs.FirstOrDefault(t => t.IsActive);
        TerminalHeader.Refresh(TerminalTabs);
        EditorHeader.Refresh(EditorTabs);
        BrowserHeader.Refresh(BrowserTabs);
    }

    /// <summary>種別ごとの表示Providerを更新する。ドメインProviderはBrowserにだけ作る。</summary>
    private void RefreshTabGroupProviders()
    {
        foreach (var kind in Kinds)
            RefreshTabGroupProvider(kind);
    }

    private void RefreshTabGroupProvider(TabKindRowViewModel provider)
    {
        var collapsed = provider.DomainGroups.Where(group => !group.IsExpanded).Select(group => group.Domain).ToHashSet();
        provider.DomainGroups.Clear();
        if (provider.Kind == TabEntryKind.Browser && GroupBrowserTabsByDomain)
            foreach (var domain in provider.Tabs.GroupBy(tab => tab.BrowserDomain ?? "").Where(group => group.Count() > 1))
            {
                var group = new TabDomainGroupViewModel(domain.Key, domain);
                group.IsExpanded = !collapsed.Contains(group.Domain);
                provider.DomainGroups.Add(group);
            }
        provider.DirectTabs.ReplaceAll(provider.Tabs.Except(provider.DomainGroups.SelectMany(group => group.Tabs)));
    }

    private void OnKindRowChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(TabKindRowViewModel.IsShown) || sender is not TabKindRowViewModel row)
            return;

        foreach (var tab in row.Tabs)
            tab.IsGroupShown = row.IsShown;

        OnPropertyChanged($"Show{row.Kind}Tabs");
        NotifyCounts();
        Persist();
    }

    private TabKindRowViewModel KindOf(TabEntryKind kind) => Kinds.First(row => row.Kind == kind);

    private TabEntryViewModel? Find(TabEntryKind kind, Guid id) => KindOf(kind).Tabs.FirstOrDefault(tab => tab.Id == id);

    /// <summary>行を一覧に加える（既定は末尾）。</summary>
    private void Add(TabEntryViewModel tab, int index = -1)
    {
        var kind = KindOf(tab.Kind);
        tab.IsGroupShown = kind.IsShown;
        tab.PropertyChanged += OnTabPropertyChanged;
        kind.Tabs.Insert(index < 0 ? kind.Tabs.Count : index, tab);
    }

    /// <summary>その種別で前に出ているタブを <paramref name="id"/> にする。</summary>
    public void SetActive(TabEntryKind kind, Guid id)
    {
        foreach (var tab in KindOf(kind).Tabs)
            tab.IsActive = tab.Id == id;
    }

    public void Remove(TabEntryKind kind, Guid id)
    {
        if (Find(kind, id) is not { } tab)
            return;
        tab.PropertyChanged -= OnTabPropertyChanged;
        KindOf(kind).Tabs.Remove(tab);
    }

    private void Ask(EventHandler<TabEntryViewModel>? request, TabEntryViewModel? tab, bool allowed = true)
    {
        if (tab is not null && allowed)
            request?.Invoke(this, tab);
    }

    private void OnTabPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(TabEntryViewModel.IsActive))
        {
            RefreshActiveTabs();
            return;
        }
        if (e.PropertyName is nameof(TabEntryViewModel.Title) or nameof(TabEntryViewModel.FilePath)
                or nameof(TabEntryViewModel.BrowserDomain)
            && sender is TabEntryViewModel changed)
        {
            switch (changed.Kind)
            {
                case TabEntryKind.Terminal: TerminalHeader.Refresh(TerminalTabs); break;
                case TabEntryKind.Editor: EditorHeader.Refresh(EditorTabs); break;
                case TabEntryKind.Browser: BrowserHeader.Refresh(BrowserTabs); break;
            }
            return;
        }

        if (e.PropertyName != nameof(TabEntryViewModel.IsGroupShown)
            || sender is not TabEntryViewModel tab)
            return;

        KindOf(tab.Kind).IsShown = tab.IsGroupShown;
    }

    private void NotifyCounts()
    {
        foreach (var kind in Kinds)
            kind.Count = kind.Tabs.Count;
        OnPropertyChanged(nameof(TotalCount));
        OnPropertyChanged(nameof(IsFiltered));
    }

    private void Persist()
    {
        if (_settings is not null)
            SettingsStore.Change(_settingsStore, _settings, s =>
            {
                s.TabsPanel.ShowEditor = ShowEditorTabs;
                s.TabsPanel.ShowBrowser = ShowBrowserTabs;
                s.TabsPanel.GroupBrowserByDomain = GroupBrowserTabsByDomain;
                s.TabsPanel.ShowTerminal = ShowTerminalTabs;
                s.TabsPanel.ShowViewer = ShowViewerTabs;
            });
    }

    /// <summary>テーマの明暗が入れ替わったので、種別アイコンを新しい配色で引き直す
    /// （favicon を出しているブラウザタブは対象外）。</summary>
    private void RefreshIcons()
    {
        foreach (var tab in AllTabs) tab.RefreshIcon();
        Shelf.RefreshIcons();
        RefreshKindIcons();
    }

    /// <summary>設定ビューの種別行に出す絵。一覧の行とまったく同じ引き方をするので、同じ種別は
    /// どこに出ても同じ絵になる（エディタは既定のファイル、ターミナルは .ps1、ブラウザは既定の favicon）。</summary>
    private void RefreshKindIcons()
    {
        _editorKind.Icon = FileIcons.ImageFor(FileIconData.DefaultFileIndex);
        _terminalKind.Icon = FileIcons.ImageFor(TerminalIconIndex);
        _viewerKind.Icon = FileIcons.ImageFor(ViewerIconIndex);
        _browserKind.Icon = _icons.GetBrowserDefaultIcon();
    }

    public void AddTerminalTab(Guid id, string? title, bool isActive, string? customName = null, string? colorKey = null,
                               string? note = null)
    {
        var name = NormalizeCustomName(customName);
        var tab = new TabEntryViewModel(id, TabEntryKind.Terminal, TerminalTitle(name, title), isActive)
        {
            CustomName = name,
            ColorKey = TerminalTabColors.Normalize(colorKey),
            Note = NormalizeNote(note),
        };
        tab.SetAgent(_agents.GetValueOrDefault(id), DateTime.UtcNow);
        tab.SetFileIcon(TerminalIconIndex);
        Add(tab);
        TerminalTraceLog.Current?.Tab(id, "tab-add", name, tab.Title);
    }

    public void UpdateTerminalTab(Guid id, string? title)
    {
        if (Find(TabEntryKind.Terminal, id) is not { } tab) return;

        var before = tab.Title.Length;
        tab.Title = TerminalTitle(tab.CustomName, title);
        // 長さが同じ付け替えは残さない——Claude Code の作業中の印（◐／◑）が 1 秒おきに回るため。
        if (tab.Title.Length != before)
            TerminalTraceLog.Current?.Tab(id, "tab-title", tab.CustomName, tab.Title);
        tab.SetFileIcon(TerminalIconIndex);
    }

    /// <summary>Terminal タブに名前を付ける（空なら外す）。<paramref name="shellTitle"/> はシェルが付けている
    /// いまのタイトル——見出しは名前とそれを並べて組み直す。戻り値は正規化した名前（前後の空白を落とし、
    /// 空は null）で、呼び出し側はこれをそのまま持つ——正規化をここ1か所にしておくため。</summary>
    public string? RenameTerminalTab(Guid id, string? customName, string? shellTitle)
    {
        var name = NormalizeCustomName(customName);
        if (Find(TabEntryKind.Terminal, id) is not { } tab) return name;

        tab.CustomName = name;
        tab.Title = TerminalTitle(name, shellTitle);
        TerminalTraceLog.Current?.Tab(id, "tab-rename", name, tab.Title);
        return name;
    }

    /// <summary>Terminal タブに色を付ける（null で外す・§24.63）。持ち主（ShellWindow）は <see cref="TabColorChanged"/> で
    /// 生きたタブの側へ写して保存する。</summary>
    public void SetTerminalTabColor(TabEntryViewModel tab, string? colorKey)
    {
        if (!tab.CanRename)
            return;
        var key = TerminalTabColors.Normalize(colorKey);
        if (tab.ColorKey == key)
            return;
        tab.ColorKey = key;
        TabColorChanged?.Invoke(this, tab);
    }

    /// <summary>Terminal タブにメモを付ける（空なら外す・§24.73）。戻り値は正規化したメモで、呼び出し側（生きたタブ）はこれを持つ。</summary>
    public string? SetTerminalTabNote(Guid id, string? note)
    {
        var normalized = NormalizeNote(note);
        if (Find(TabEntryKind.Terminal, id) is { } tab)
            tab.Note = normalized;
        return normalized;
    }

    /// <summary>メモの正規化：前後の空白と空行を落とし、空は null。長すぎるもの（2000 字超）は切る——状態ファイルに入るので。</summary>
    public static string? NormalizeNote(string? note)
    {
        var trimmed = note?.Replace("\r\n", "\n").Trim();
        if (string.IsNullOrEmpty(trimmed))
            return null;
        return trimmed.Length <= MaxNoteChars ? trimmed : trimmed[..MaxNoteChars];
    }

    /// <summary>メモの上限（文字）。</summary>
    public const int MaxNoteChars = 2000;

    /// <summary>ターミナルの行の 2 行目を差し替える（§24.53）。文言は <see cref="TerminalTabSummary"/> が組む。</summary>
    public void SetTerminalStatus(Guid id, TerminalTabStatus status, IReadOnlyList<string>? folders, DateTime nowUtc)
    {
        if (Find(TabEntryKind.Terminal, id) is not { } tab) return;

        var line = TerminalTabSummary.Line(status, folders, nowUtc);
        tab.TerminalSummary = line.Length == 0 ? null : line;
        tab.TerminalPlace = TerminalTabSummary.Place(status, folders);
        tab.TerminalSummaryToolTip = line.Length == 0 ? null : TerminalTabSummary.Detail(status, nowUtc);
        tab.IsTerminalRunning = status.IsRunning;
        tab.IsTerminalLastFailed = !status.IsRunning && status.LastRun?.ExitCode is { } code && code != 0;
    }

    /// <summary>Claude Code の状態（§38.10）。ワークスペースを切り替えると行は作り直されるので、覚えておいて新しい行にも入れる。</summary>
    private Dictionary<Guid, ClaudeAgentTab> _agents = new();

    /// <summary>Claude Code の状態が入れ替わった（経過の時計を合わせる合図）。</summary>
    internal event Action? AgentsChanged;

    /// <summary>作業中の Claude が居る（経過を秒で進める）。</summary>
    internal bool HasWorkingAgent => _agents.Values.Any(agent => agent.State == ClaudeAgentState.Working);

    /// <summary>ターミナルの行に Claude Code の状態を入れる（居ない行は外す）。</summary>
    internal void SetAgentStates(IReadOnlyList<ClaudeAgentTab> agents)
    {
        _agents = agents.ToDictionary(agent => agent.TabId);
        TickAgents(DateTime.UtcNow);
        AgentsChanged?.Invoke();
    }

    /// <summary>Claude の行の経過を進める。</summary>
    internal void TickAgents(DateTime nowUtc)
    {
        foreach (var tab in TerminalTabs)
            tab.SetAgent(_agents.GetValueOrDefault(tab.Id), nowUtc);
    }

    public void AddEditorTab(Guid id, string? path, bool isModified, bool isActive)
    {
        var tab = new TabEntryViewModel(id, TabEntryKind.Editor, "", isActive);
        SetEditorFile(tab, path, isModified);
        // プレビューのタブは末尾に置いたままにする。
        Add(tab, EditorTabs.FirstOrDefault(t => t.IsPreview) is { } preview ? EditorTabs.IndexOf(preview) : -1);
    }

    public void UpdateEditorTab(Guid id, string? path, bool isModified, bool isMissing = false)
    {
        if (Find(TabEntryKind.Editor, id) is not { } tab) return;
        tab.IsMissing = isMissing;
        SetEditorFile(tab, path, isModified);
    }

    private void SetEditorFile(TabEntryViewModel tab, string? path, bool isModified)
    {
        tab.IsModified = isModified;
        tab.Title = (string.IsNullOrWhiteSpace(path) ? "Untitled" : Path.GetFileName(path)) + (isModified ? " *" : "");
        tab.SetFileIcon(FileIconIndexFor(path));
        tab.FilePath = RealFilePath(path);
        tab.ProblemMark = _problemCounts.For(tab.FilePath);
    }

    private ProblemFileCounts _problemCounts = ProblemFileCounts.Empty;

    /// <summary>エディタのタブに問題の数の印を付け直す（§24.33）。中身が同じなら何もしない。</summary>
    public void ApplyProblemCounts(ProblemFileCounts counts)
    {
        if (counts.SameAs(_problemCounts)) return;
        _problemCounts = counts;
        foreach (var tab in EditorTabs)
            tab.ProblemMark = counts.For(tab.FilePath);
    }

    /// <summary>エディタタブの種別アイコン。フォルダーツリー・検索結果とまったく同じ引き方をするので、
    /// 同じファイルはどこに出ても同じ絵になる。</summary>
    private static int FileIconIndexFor(string? path)
        => string.IsNullOrWhiteSpace(path)
            ? FileIconData.DefaultFileIndex
            : FileIcons.IndexFor(path, isDirectory: false);

    /// <summary>AddEditorTab/UpdateEditorTab の path 引数は Untitled=null・仮想ドキュメント=タイトル文字列・
    /// 実ファイル=絶対パスを兼用しているため、絶対パスの場合だけ実ファイルとして扱う。</summary>
    private static string? RealFilePath(string? path)
        => path is { Length: > 0 } p && Path.IsPathRooted(p) ? p : null;

    /// <summary>エディタタブのプレビュー表示（斜体）を切り替える。</summary>
    public void SetEditorTabPreview(Guid id, bool isPreview)
    {
        if (Find(TabEntryKind.Editor, id) is not { } tab)
            return;
        tab.IsPreview = isPreview;
        if (isPreview && EditorTabs[^1] != tab)
            EditorTabs.Move(EditorTabs.IndexOf(tab), EditorTabs.Count - 1);
    }

    /// <summary>Viewer ペインのタブの並びを写す（行は作り直さず、題・状態・並びだけ合わせる）。</summary>
    public void SetViewerTabs(IReadOnlyList<ViewerTabRow> rows)
    {
        foreach (var gone in ViewerTabs.ExceptBy(rows.Select(row => row.Id), tab => tab.Id).ToList())
            Remove(TabEntryKind.Viewer, gone.Id);
        for (var i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            if (Find(TabEntryKind.Viewer, row.Id) is not { } tab)
                Add(tab = new TabEntryViewModel(row.Id, TabEntryKind.Viewer, row.Title, row.IsActive), i);
            else if (ViewerTabs[i] != tab)
                ViewerTabs.Move(ViewerTabs.IndexOf(tab), i);
            tab.Title = row.Title;
            tab.IsActive = row.IsActive;
            tab.FilePath = row.FilePath;
            tab.ViewerToolTip = row.ToolTip;
            var icon = row.FilePath is { Length: > 0 } path
                ? FileIcons.IndexFor(path, Directory.Exists(path))
                : ViewerIconIndex;
            if (tab.IconIndex != icon)
                tab.SetFileIcon(icon);
        }
    }

    public void AddBrowserTab(Guid id, string? title, bool isActive, string? url = null)
    {
        var tab = new TabEntryViewModel(
            id,
            TabEntryKind.Browser,
            BrowserTitle(title),
            isActive,
            _icons.GetBrowserDefaultIcon());
        tab.SetBrowserUrl(url);
        Add(tab);
    }

    public void UpdateBrowserTab(
        Guid id,
        string? title,
        string? url = null,
        bool commitNavigationUrl = false)
    {
        if (Find(TabEntryKind.Browser, id) is not { } tab) return;

        tab.Title = BrowserTitle(title);
        if (commitNavigationUrl)
            tab.SetBrowserUrl(url);
        RefreshTabGroupProviders();
        TabsView.Refresh();
    }

    /// <summary>ナビゲーション開始前に、開こうとしているURLを仮所属へ反映する。
    /// ナビゲーション中はこの値を再計算せず、完了時に正式なURLで更新する。</summary>
    public void PrepareBrowserNavigation(Guid id, string? url)
    {
        if (Find(TabEntryKind.Browser, id) is not { } tab)
            return;

        tab.SetBrowserUrl(url);
        RefreshTabGroupProviders();
        TabsView.Refresh();
    }

    public void UpdateTabIcon(Guid id, ImageSource? icon)
        => AllTabs.FirstOrDefault(tab => tab.Id == id)?.SetCustomIcon(icon);

    private static string BrowserTitle(string? title)
        => title?.Trim() ?? string.Empty;

    internal static string TerminalTitle(string? customName, string? title)
    {
        var shellTitle = TerminalShellTitle(title);
        return customName is null ? shellTitle : $"{customName} · {shellTitle}";
    }

    /// <summary>人が付けた名前を含まない、シェル側の見出し。軌跡のラベルはこちらを使う——名前を付け外しする
    /// たびに同じタブが別のラベルで記録されないように。</summary>
    internal static string TerminalShellTitle(string? title)
        => string.IsNullOrWhiteSpace(title) ? "Terminal" : title.Trim();

    private static string? NormalizeCustomName(string? name)
        => string.IsNullOrWhiteSpace(name) ? null : name.Trim();

    [RelayCommand]
    private void ActivateTab(TabEntryViewModel? tab)
    {
        if (tab is null)
            return;
        ClearSelection(tab);
        TabActivated?.Invoke(this, tab);
    }

    [RelayCommand]
    private void CloseTab(TabEntryViewModel? tab)
        => Ask(TabCloseRequested, tab);

    // ===== 複数選択（§24.130） =====

    /// <summary>Shift＋クリックの起点。最後に押した行。</summary>
    private Guid? _selectionAnchor;

    /// <summary>選んだタブを一覧の並びで。</summary>
    public IReadOnlyList<TabEntryViewModel> SelectedTabs => RowsInOrder(shownOnly: false).Where(tab => tab.IsSelected).ToList();

    public int SelectedCount => SelectedTabs.Count;

    /// <summary>まとめて扱える（2 つ以上選んでいる）。</summary>
    public bool HasSelection => SelectedCount > 1;

    /// <summary>右クリック「閉じる」の「選んだ N 個」。</summary>
    public string CloseSelectedHeader => $"選んだ {SelectedCount} 個";

    /// <summary>「選んだ N 個」を閉じる。1 つずつ順に閉じる（確認や後始末が重ならないように）ので、まとめて渡す。</summary>
    public event EventHandler<IReadOnlyList<TabEntryViewModel>>? TabCloseSelectedRequested;

    /// <summary>一覧に出ている順の行（種別 → ブラウザはドメインごと）。</summary>
    private IEnumerable<TabEntryViewModel> RowsInOrder(bool shownOnly)
        => Kinds.Where(kind => !shownOnly || kind.IsShown)
            .SelectMany(kind => kind.DomainGroups.Where(group => !shownOnly || group.IsExpanded)
                .SelectMany(group => group.Tabs).Concat(kind.DirectTabs));

    /// <summary>Ctrl＋クリック：選ぶ・外す。何も選んでいなければ、同じ種別で前に出ているタブも一緒に選ぶ
    /// （見ているタブに足していく操作なので、2 つ目を押した時点で 2 つになる）。</summary>
    public void ToggleSelection(TabEntryViewModel tab)
    {
        if (SelectedCount == 0
            && RowsInOrder(shownOnly: true).FirstOrDefault(row => row.Kind == tab.Kind && row.IsActive) is { } active && active != tab)
            active.IsSelected = true;
        tab.IsSelected = !tab.IsSelected;
        _selectionAnchor = tab.Id;
        NotifySelection();
    }

    /// <summary>Shift＋クリック：起点（無ければ同じ種別で前に出ているタブ）からここまでを選び直す。</summary>
    public void SelectRange(TabEntryViewModel tab)
    {
        var rows = RowsInOrder(shownOnly: true).ToList();
        var to = rows.IndexOf(tab);
        if (to < 0)
            return;
        var from = rows.FindIndex(row => row.Id == _selectionAnchor);
        if (from < 0)
            from = rows.FindIndex(row => row.Kind == tab.Kind && row.IsActive);
        if (from < 0)
            from = to;
        _selectionAnchor = rows[from].Id;
        foreach (var row in RowsInOrder(shownOnly: false))
            row.IsSelected = false;
        for (var i = Math.Min(from, to); i <= Math.Max(from, to); i++)
            rows[i].IsSelected = true;
        NotifySelection();
    }

    /// <summary>選択を外す（Esc・ふつうのクリック・選んでいない行の右クリック）。外すものがあれば true。</summary>
    public bool ClearSelection(TabEntryViewModel? anchor = null)
    {
        _selectionAnchor = anchor?.Id;
        var selected = SelectedTabs;
        foreach (var tab in selected)
            tab.IsSelected = false;
        if (selected.Count > 0)
            NotifySelection();
        return selected.Count > 0;
    }

    private void NotifySelection()
    {
        OnPropertyChanged(nameof(SelectedCount));
        OnPropertyChanged(nameof(HasSelection));
        OnPropertyChanged(nameof(CloseSelectedHeader));
        OnPropertyChanged(nameof(TileSelectedHeader));
        TileSelectedTabsCommand.NotifyCanExecuteChanged();
    }

    // ===== タイル表示（§24.131） =====

    /// <summary>選んだタブを並べる見本を出す。</summary>
    public event EventHandler<IReadOnlyList<TabEntryViewModel>>? TabTileRequested;

    /// <summary>並べて映すのをやめ、このタブだけにする。</summary>
    public event EventHandler<TabEntryViewModel>? TabUntileRequested;

    /// <summary>そのタブをほかのタブと並べて映しているか（部屋に聞く）。</summary>
    public Func<TabEntryViewModel, bool>? TiledProbe { get; set; }

    private IReadOnlyDictionary<Guid, TabTileMark> _tileMarks = new Dictionary<Guid, TabTileMark>();

    /// <summary>組の印を行へ配る。行が作り直されても付け直せるよう、覚えておく。</summary>
    public void SetTileMarks(IReadOnlyDictionary<Guid, TabTileMark> marks)
    {
        _tileMarks = marks;
        ApplyTileMarks();
    }

    private void ApplyTileMarks()
    {
        foreach (var tab in AllTabs)
        {
            tab.TileMark = _tileMarks.GetValueOrDefault(tab.Id);
            if (tab.TileMark is null)
                tab.IsTileLit = false;
        }
    }

    /// <summary>カーソルの下の行と同じ組の印を明るくする（null＝行から離れた）。</summary>
    public void LightTileOf(TabEntryViewModel? hovered)
    {
        var tile = hovered?.TileMark?.Tile;
        foreach (var tab in AllTabs)
            tab.IsTileLit = tile is not null && tab.TileMark?.Tile == tile;
    }

    /// <summary>右クリックの項目名。並べられないときは、理由を名前に添える（薄いだけだと直し方が分からない）。</summary>
    public string TileSelectedHeader
        => SelectedTabs.Any(tab => tab.Kind == TabEntryKind.Viewer) ? "タイル表示（Viewer は並べられません）"
            : SelectedCount > TabTilePlan.MaxTabs ? $"タイル表示（{TabTilePlan.MaxTabs} 個まで）"
            : "タイル表示…";

    private bool CanTileSelectedTabs()
        => SelectedTabs is { Count: >= TabTilePlan.MinTabs and <= TabTilePlan.MaxTabs } tabs
           && tabs.All(tab => tab.Kind != TabEntryKind.Viewer);

    [RelayCommand(CanExecute = nameof(CanTileSelectedTabs))]
    private void TileSelectedTabs() => TabTileRequested?.Invoke(this, SelectedTabs);

    [RelayCommand]
    private void UntileTab(TabEntryViewModel? tab)
        => Ask(TabUntileRequested, tab);

    [RelayCommand]
    private void CloseSelectedTabs()
    {
        var selected = SelectedTabs;
        ClearSelection();
        if (selected.Count > 0)
            TabCloseSelectedRequested?.Invoke(this, selected);
    }

    [RelayCommand]
    private void CloseOtherTabs(TabEntryViewModel? tab)
        => Ask(TabCloseOthersRequested, tab);

    [RelayCommand]
    private void CloseAllTabs(TabEntryViewModel? tab)
        => Ask(TabCloseAllRequested, tab);

    [RelayCommand]
    private void CloseTabsAfter(TabEntryViewModel? tab)
        => Ask(TabCloseAfterRequested, tab);

    [RelayCommand]
    private void CloseTabsBefore(TabEntryViewModel? tab)
        => Ask(TabCloseBeforeRequested, tab);

    [RelayCommand]
    private void DetachTab(TabEntryViewModel? tab)
        => Ask(TabDetachRequested, tab);

    [RelayCommand]
    private void RenameTab(TabEntryViewModel? tab)
        => Ask(TabRenameRequested, tab, tab?.CanRename == true);

    [RelayCommand]
    private void EditTabNote(TabEntryViewModel? tab)
        => Ask(TabNoteRequested, tab, tab?.CanRename == true);

    [RelayCommand]
    private void StartClaudeInNewTab(TabEntryViewModel? tab)
        => Ask(ClaudeInNewTabRequested, tab, tab?.CanRename == true);

    /// <summary>行の右クリック「ピン留め／ピン留めを外す」（§24.29）。</summary>
    public event EventHandler<TabEntryViewModel>? TabPinToggled;

    [RelayCommand]
    private void TogglePinTab(TabEntryViewModel? tab)
        => Ask(TabPinToggled, tab, tab?.CanShelve == true);

    /// <summary>ファイルの、ほかのワークツリーでの同じ相対パス（§24.80）。ShellWindow が Git ペインのワークツリー一覧をつなぐ。</summary>
    public Func<string, Task<IReadOnlyList<WorktreeCounterpart>>>? WorktreeCounterpartsFor { get; set; }

    /// <summary>右クリック「ほかのワークツリーで ▸」の項目を選んだ（§24.80）。</summary>
    public event EventHandler<WorktreeCounterpartRequest>? WorktreeCounterpartRequested;

    internal void RequestWorktreeCounterpart(TabEntryViewModel tab, WorktreeCounterpart target, WorktreeCounterpartAction action)
        => WorktreeCounterpartRequested?.Invoke(this, new(tab, target, action));

    /// <summary>ペインのヘッダーで掴んで並べ替えた（動かすタブ, 行き先に居るタブ）。持ち主（ShellWindow）が実体の並びと一緒に動かす。</summary>
    public event Action<TabEntryViewModel, TabEntryViewModel>? TabMoveRequested;

    private void RequestMove(TabEntryViewModel tab, TabEntryViewModel target) => TabMoveRequested?.Invoke(tab, target);

    /// <summary>行 <paramref name="id"/> を、同じ種別の行 <paramref name="targetId"/> の位置へ動かす（§24.77）。
    /// 一覧はコレクションの変更で組み直されるので、ここでは並びを変えるだけ。</summary>
    public void MoveTab(Guid id, Guid targetId)
    {
        foreach (var kind in Kinds)
            if (Find(kind.Kind, id) is { } tab && Find(kind.Kind, targetId) is { } target)
            {
                kind.Tabs.Move(kind.Tabs.IndexOf(tab), kind.Tabs.IndexOf(target));
                return;
            }
    }

    /// <summary>ブラウザのタブを休ませた／起こした（<see cref="BrowserTabSleepPolicy"/>）。</summary>
    public void SetBrowserTabSleeping(Guid id, bool sleeping)
    {
        if (Find(TabEntryKind.Browser, id) is { } tab)
            tab.IsSleeping = sleeping;
    }

    /// <summary>行のピン留め表示を合わせる（復元・切替で行を作り直したとき）。</summary>
    public void SetTabPinned(Guid id, bool pinned)
    {
        if (EditorTabs.Concat(BrowserTabs).FirstOrDefault(t => t.Id == id) is { } tab)
            tab.IsPinned = pinned;
    }

    [RelayCommand]
    private void ShelveTab(TabEntryViewModel? tab)
        => Ask(TabShelveRequested, tab, tab?.CanShelve == true);

    [RelayCommand]
    private void NewTab(TabEntryKind kind)
        => TabNewRequested?.Invoke(this, kind);

    [RelayCommand]
    private void NewClaude()
        => ClaudeNewRequested?.Invoke(this, EventArgs.Empty);

    [RelayCommand]
    private void NewEditorFile(TabEntryViewModel? near)
        => EditorFileNewRequested?.Invoke(this, near);

    [RelayCommand]
    private void CopyPath(TabEntryViewModel? tab)
        => ClipboardText.Set(tab?.FilePath);

    /// <summary>所属するワークスペースフォルダーからの相対パスを写す。マルチルートでは所属フォルダーが基準、どこにも属さなければフルパスのまま（ツリーの「相対パス」と同じ）。</summary>
    [RelayCommand]
    private void CopyRelativePath(TabEntryViewModel? tab)
    {
        if (tab?.FilePath is not { Length: > 0 } path)
            return;
        var folder = _workspace?.FolderFor(path);
        ClipboardText.Set(folder is null ? path : Path.GetRelativePath(folder, path));
    }

    [RelayCommand]
    private void CopyFileName(TabEntryViewModel? tab)
        => ClipboardText.Set(Path.GetFileName(tab?.FilePath));

    [RelayCommand]
    private void CopyFolderPath(TabEntryViewModel? tab)
        => ClipboardText.Set(tab?.FilePath is { Length: > 0 } path ? Path.GetDirectoryName(path) : null);

    [RelayCommand]
    private void CopyBrowserTitle(TabEntryViewModel? tab)
        => ClipboardText.Set(tab?.Title.Trim());

    [RelayCommand]
    private void CopyBrowserDomain(TabEntryViewModel? tab)
        => ClipboardText.Set(tab?.BrowserDomain);

    /// <summary>ブラウザのタブの URL を写す（§24.46）。タブを前に出さずに済む。</summary>
    [RelayCommand]
    private void CopyBrowserUrl(TabEntryViewModel? tab)
        => ClipboardText.Set(BrowserTabLink.Url(tab?.BrowserUrl));

    /// <summary>ブラウザのタブを <c>[題](URL)</c> で写す（リッチテキストへ貼ればリンク）。</summary>
    [RelayCommand]
    private void CopyBrowserLink(TabEntryViewModel? tab)
    {
        if (tab is null || BrowserTabLink.Markdown(tab.Title, tab.BrowserUrl) is not { } markdown)
            return;
        ClipboardText.SetLink(markdown, BrowserTabLink.Html(tab.Title, tab.BrowserUrl)!);
    }

    [RelayCommand]
    private void RevealInExplorer(TabEntryViewModel? tab)
    {
        // 消えたファイルは選べないので、最も近い存在する親フォルダーを開く（何も起きないのを防ぐ）。
        if (tab?.FilePath is { Length: > 0 } path)
            FileExplorerLauncher.RevealNearestExisting(path);
    }
}


/// <summary>Viewer ペインのタブ 1 つを TABS の行へ写すための形。</summary>
public sealed record ViewerTabRow(Guid Id, string Title, string ToolTip, string? FilePath, bool IsActive);
