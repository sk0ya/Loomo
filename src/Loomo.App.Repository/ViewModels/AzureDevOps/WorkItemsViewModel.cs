using System.Net;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace sk0ya.Loomo.App.ViewModels;

/// <summary>
/// Work Items 一覧の1行（Work Item・PR・見出しのどれか）。種類の文字と ID は出さない——種類は左端の色で分かり、
/// ID はツールチップとコピーで足りる。そのぶんタイトルに幅を回す。
/// </summary>
public sealed partial class WorkItemListRowViewModel(WorkItemListEntry entry, bool hasChildren = false, bool isCollapsed = false) : ObservableObject
{
    /// <summary>右側に中身を出している行。</summary>
    [ObservableProperty] private bool _isSelected;

    /// <summary>一覧を作り直しても同じ課題・PR だと分かる鍵。</summary>
    internal string Key => entry.PullRequest is { } pr ? $"P{pr.Project}/{pr.Repository}/{pr.Id}" : $"W{entry.WorkItem?.Id}";

    /// <summary>PR の色（Azure DevOps の PR アイコンの青）。</summary>
    private const string PullRequestColor = "#0078D4";

    public WorkItemListEntry Entry => entry;
    public bool IsWorkItem => entry.Kind == WorkItemListEntryKind.WorkItem;
    public bool IsPullRequest => entry.Kind == WorkItemListEntryKind.PullRequest;
    public bool IsSection => entry.Kind == WorkItemListEntryKind.Section;
    public bool CanOpen => !IsSection;

    /// <summary>見えている子を持つ（▸／▾ を出して畳める）。</summary>
    public bool HasChildren => hasChildren;

    public bool IsCollapsed => isCollapsed;

    public string Chevron => !hasChildren ? "" : isCollapsed ? "▸" : "▾";

    public string ChevronToolTip => isCollapsed ? "展開" : "折りたたむ";

    public string Title => entry.WorkItem?.Title ?? entry.PullRequest?.Title ?? entry.SectionTitle;

    /// <summary>右端の小さな文字：Work Item は状態、PR はリポジトリ（下書きならその旨）。</summary>
    public string Detail => entry.WorkItem?.State
        ?? (entry.PullRequest is { } pull ? (pull.IsDraft ? $"下書き ・ {pull.Repository}" : pull.Repository) : "");

    public string WebUrl => entry.WorkItem?.WebUrl ?? entry.PullRequest?.WebUrl ?? "";

    /// <summary>コピーする ID（番号だけ。貼る先で番号として使う）。</summary>
    public string IdText => entry.WorkItem?.Id.ToString() ?? entry.PullRequest?.Id.ToString() ?? "";

    /// <summary>人に見せる短い名前（ブラウザのタブ名・リンク文字）。</summary>
    public string Label => entry.WorkItem is { } item
        ? $"{ShortType(item.WorkItemType)} {item.Id}"
        : entry.PullRequest is { } pull ? $"PR {pull.Id}" : "";

    public string MarkdownLink => $"[{Label}: {Title}]({WebUrl})";
    public string HtmlLink => $"<a href=\"{WebUtility.HtmlEncode(WebUrl)}\">{WebUtility.HtmlEncode(Label)}</a>: {WebUtility.HtmlEncode(Title)}";

    public System.Windows.Thickness Indent => new(entry.Depth * 14, 0, 0, 0);

    /// <summary>自分の担当ではない親（文脈のために出している Story など）は薄く出す。</summary>
    public double Opacity => entry.IsAssigned ? 1.0 : 0.55;

    public string TypeColor => entry.Kind switch
    {
        WorkItemListEntryKind.PullRequest => PullRequestColor,
        WorkItemListEntryKind.WorkItem => ColorFor(entry.WorkItem!.WorkItemType),
        _ => "Transparent",
    };

    public string ToolTip => entry.Kind switch
    {
        WorkItemListEntryKind.WorkItem when entry.WorkItem is { } item =>
            $"{item.WorkItemType} {item.Id}: {item.Title}\n{item.State} ・ {item.IterationPath}"
            + (entry.IsAssigned ? "" : "\n（自分の担当の親。自分には割り当たっていない）"),
        WorkItemListEntryKind.PullRequest when entry.PullRequest is { } pull =>
            $"PR {pull.Id}: {pull.Title}\n{pull.Project} / {pull.Repository}" + (pull.IsDraft ? "（下書き）" : ""),
        _ => "",
    };

    private static string ShortType(string type) => type switch
    {
        "User Story" => "Story",
        "Product Backlog Item" => "PBI",
        _ => type,
    };

    /// <summary>種類の色（Azure DevOps の配色に寄せる）。</summary>
    internal static string ColorFor(string type) => type switch
    {
        "Bug" => "#CC293D",
        "User Story" or "Product Backlog Item" or "Requirement" => "#009CCC",
        "Task" => "#F2CB1D",
        "Feature" => "#773B93",
        "Epic" => "#FF7B00",
        "Issue" or "Impediment" => "#B4009E",
        "Test Case" => "#004B50",
        _ => "#888888",
    };
}

/// <summary>状態・種類の絞り込みの選択肢1つ（☑ で複数選ぶ）。</summary>
public sealed partial class WorkItemFilterOption(string value, bool isChecked, Action changed) : ObservableObject
{
    public string Value => value;

    [ObservableProperty] private bool _isChecked = isChecked;

    partial void OnIsCheckedChanged(bool value) => changed();
}

/// <summary>
/// 自分の Work Items（箱の帯の 📋、§24.140）。部屋では PR を読む機能の接続（<see cref="ConnectAsync"/>）にだけ使う。<b>TaskAzure と同じ方式</b>：設定の組織 URL・プロジェクトで
/// 自分に割り当たっている未完了の Work Item を引き、設定した PR 対象（プロジェクト/リポジトリ）から自分の進行中の PR を引いて
/// 紐づく Work Item の下に添える。
/// 設定と認証を選んで読むのは <see cref="AzureDevOpsAccess"/>。PAT は古い値が混ざる・期限が切れると一覧が止まったので、
/// PAT で読んでいる間はサインインを勧める帯を出す。
/// </summary>
public sealed partial class WorkItemsViewModel : ObservableObject
{
    /// <summary>開き直したときに取り直すまでの間隔。開くたびに取りに行くと、ちらっと覗くだけでも待たされる。</summary>
    private static readonly TimeSpan StaleAfter = TimeSpan.FromMinutes(2);

    private readonly LoomoSettings _settings;
    private readonly AzureDevOpsSignIn _signIn;
    private readonly AzureDevOpsWorkItemClient _client;
    private readonly AzureDevOpsAccess _access;
    private readonly LatestRun _loading = new();
    private IReadOnlyList<WorkItemListEntry> _entries = [];
    private DateTime _loadedAt = DateTime.MinValue;

    /// <summary>畳んでいる行の鍵（<see cref="WorkItemList.CollapseKey"/>）。更新で一覧を作り直しても畳んだままにする。</summary>
    private readonly HashSet<string> _collapsed = new(StringComparer.Ordinal);

    /// <summary>☑ をまとめて変えている最中（1つ変わるごとに絞り込み直さない）。</summary>
    private bool _batchingOptions;

    public WorkItemsViewModel(LoomoSettings settings, SettingsStore settingsStore,
        AzureDevOpsPatStore pats, AzureDevOpsSignIn signIn, AzureDevOpsWorkItemClient client)
    {
        _settings = settings;
        _signIn = signIn;
        _client = client;
        _access = new AzureDevOpsAccess(settings, settingsStore, pats, signIn, client);
        var dispatcher = System.Windows.Threading.Dispatcher.CurrentDispatcher;
        _signIn.Changed += (_, _) => dispatcher.BeginInvoke(NotifySignInChanged);
        LoadSettingsInputs();
    }

    // ===== サインイン（職場のアカウント） =====

    /// <summary>サインインしているアカウント。していなければ空。</summary>
    public string SignedInAccount => _signIn.Account;

    public bool IsSignedIn => _signIn.IsSignedIn;

    /// <summary>サインインを勧める帯を出すか：一度読みに行ってサインインしていなかった、またはサインインのトークンが受け付けられなかった。</summary>
    public bool ShowSignIn => _access.SignInChecked && (!_signIn.IsSignedIn || _access.SignInRejected);

    /// <summary>帯の説明の1行。</summary>
    public string SignInHint => _access.SignInRejected
        ? $"{_signIn.Account} では読めませんでした。別のアカウントでサインインしてください。"
        : _access.UsingPat
            ? "いまは PAT（ADO_PAT）で読んでいます。サインインすると PAT の期限切れで止まらなくなります。"
            : "Azure DevOps に職場のアカウントで入ります。";

    public string SignInButtonText => _access.SignInRejected ? "別のアカウントでサインイン" : "Microsoft アカウントでサインイン";

    [ObservableProperty] private bool _isSigningIn;

    private void NotifySignInChanged()
    {
        foreach (var name in new[] { nameof(SignedInAccount), nameof(IsSignedIn), nameof(ShowSignIn), nameof(SignInHint), nameof(SignInButtonText) })
            OnPropertyChanged(name);
    }

    /// <summary>普段のブラウザでサインインのページを開き、入れたら読み直す。</summary>
    [RelayCommand]
    private async Task SignInAsync()
    {
        if (IsSigningIn) return;
        IsSigningIn = true;
        try
        {
            var owner = System.Windows.Application.Current?.MainWindow is { } window
                ? new System.Windows.Interop.WindowInteropHelper(window).Handle
                : IntPtr.Zero;
            await _access.SignInAsync(owner);
            NotifySignInChanged();
        }
        catch (AzureDevOpsException ex)
        {
            ErrorText = ex.Message;
            return;
        }
        finally { IsSigningIn = false; }
        await RefreshAsync();
    }

    /// <summary>サインアウト（次からは PAT の予備か、サインインし直し）。</summary>
    [RelayCommand]
    private async Task SignOutAsync()
    {
        await _access.SignOutAsync();
        NotifySignInChanged();
        await RefreshAsync();
    }

    /// <summary>いま見せている行（フィルター後）。</summary>
    public RowCollection<WorkItemListRowViewModel> Items { get; } = new();

    /// <summary>状態の選択肢（取れた Work Item に現れたものだけ）。1つも ☑ が無ければ絞らない。</summary>
    public RowCollection<WorkItemFilterOption> StateOptions { get; } = new();

    /// <summary>種類の選択肢。</summary>
    public RowCollection<WorkItemFilterOption> TypeOptions { get; } = new();

    /// <summary>状態の絞り込みボタンの文字（選んだものを並べる）。</summary>
    public string StateFilterLabel => FilterLabel("状態", StateOptions);

    public string TypeFilterLabel => FilterLabel("種類", TypeOptions);

    public bool IsStateFiltered => StateOptions.Any(o => o.IsChecked);

    public bool IsTypeFiltered => TypeOptions.Any(o => o.IsChecked);

    /// <summary>絞り込み（文字・状態・種類のどれか）が効いている。× を出す。</summary>
    public bool HasAnyFilter => FilterText.Length > 0 || IsStateFiltered || IsTypeFiltered;

    [ObservableProperty] private bool _isStateFilterOpen;

    [ObservableProperty] private bool _isTypeFilterOpen;

    /// <summary>一覧を見せているか（箱の窓が立てる）。見せたときに古ければ取り直す。</summary>
    [ObservableProperty] private bool _isShown;

    [ObservableProperty] private bool _isLoading;

    /// <summary>見出しに出す組織名。</summary>
    [ObservableProperty] private string _organizationName = "";

    /// <summary>件数や更新時刻などの一行。</summary>
    [ObservableProperty] private string _statusText = "";

    /// <summary>失敗の理由（空なら出さない）。</summary>
    [ObservableProperty] private string _errorText = "";

    /// <summary>設定欄（組織 URL・プロジェクト・PR 対象＝TaskAzure の設定と同じ項目）を出すか。</summary>
    [ObservableProperty] private bool _isSettingsVisible;

    [ObservableProperty] private string _organizationUrlInput = "";

    [ObservableProperty] private string _projectInput = "";

    /// <summary>PR 対象。1行に「プロジェクト/リポジトリ」。</summary>
    [ObservableProperty] private string _prTargetsInput = "";

    /// <summary>文字で絞る（タイトル・状態・種類・ID・プロジェクト、PR はタイトル・リポジトリ・ID）。</summary>
    [ObservableProperty] private string _filterText = "";

    /// <summary>取れたが絞り込みで1件も残らない／そもそも0件のときの一言。</summary>
    [ObservableProperty] private string _emptyText = "";

    /// <summary>行が選ばれた（ブラウザペインで開く）。ホストが購読する。</summary>
    public event Action<string, string>? OpenRequested;

    /// <summary>PR の行から「部屋の中で扱う」（概要と会話・差分・ワークツリー、§24.27.1）を頼まれた。</summary>
    public event Action<AzureDevOpsPullRequest>? PullRequestActionsRequested;

    [RelayCommand(CanExecute = nameof(IsPullRequestRow))]
    private void OpenPullRequestInRoom(WorkItemListRowViewModel? row)
    {
        if (row?.Entry.PullRequest is { } pull)
            PullRequestActionsRequested?.Invoke(pull);
    }

    private static bool IsPullRequestRow(WorkItemListRowViewModel? row) => row?.IsPullRequest == true;

    /// <summary>Work Item の行から「この課題で作業を始める」（ブランチ＋ワークツリー＋部屋、§24.56）を頼まれた。</summary>
    public event Action<WorkTicket>? WorkStartRequested;

    [RelayCommand(CanExecute = nameof(IsWorkItemRow))]
    private void StartWork(WorkItemListRowViewModel? row)
    {
        if (row?.Entry.WorkItem is { } item)
            WorkStartRequested?.Invoke(new WorkTicket(WorkTicketSource.AzureBoards, item.Id, item.Title, item.WebUrl));
    }

    public AzureDevOpsWorkItemClient Client => _client;

    /// <summary>PR 用の接続を作る（<see cref="AzureDevOpsAccess.ConnectAsync"/>）。</summary>
    public Task<AzureDevOpsConnection> ConnectAsync(CancellationToken cancellationToken) => _access.ConnectAsync(cancellationToken);

    partial void OnIsShownChanged(bool value)
    {
        if (!value)
            return;
        Reselect();
        if (!IsLoading && DateTime.UtcNow - _loadedAt > StaleAfter)
            _ = RefreshAsync();
    }

    partial void OnFilterTextChanged(string value) => ApplyFilter();

    /// <summary>絞り込みを外す。</summary>
    [RelayCommand]
    private void ClearFilter()
    {
        _batchingOptions = true;
        try
        {
            foreach (var option in StateOptions.Concat(TypeOptions)) option.IsChecked = false;
        }
        finally { _batchingOptions = false; }
        FilterText = "";
        ApplyFilter();
    }

    /// <summary>1行の開閉（▸／▾）。</summary>
    [RelayCommand]
    private void ToggleCollapse(WorkItemListRowViewModel? row)
    {
        if (row is not { HasChildren: true } || WorkItemList.CollapseKey(row.Entry) is not { } key) return;
        if (!_collapsed.Remove(key)) _collapsed.Add(key);
        ApplyFilter();
    }

    /// <summary>すべて折りたたむ：子を持つ行をすべて畳む（いちばん上の段だけが並ぶ）。</summary>
    [RelayCommand]
    private void CollapseAll()
    {
        var hasChildren = WorkItemList.HasVisibleChildren(_entries, Enumerable.Repeat(true, _entries.Count).ToArray());
        for (var i = 0; i < _entries.Count; i++)
            if (hasChildren[i] && WorkItemList.CollapseKey(_entries[i]) is { } key)
                _collapsed.Add(key);
        ApplyFilter();
    }

    /// <summary>すべて展開。</summary>
    [RelayCommand]
    private void ExpandAll()
    {
        _collapsed.Clear();
        ApplyFilter();
    }

    /// <summary>ブラウザペインで開く（既定の動き。部屋の中で読む）。</summary>
    [RelayCommand]
    private void Open(WorkItemListRowViewModel? row)
    {
        if (row is not { CanOpen: true }) return;
        OpenRequested?.Invoke(row.WebUrl, row.Label);
    }

    /// <summary>既定のブラウザで開く（サインイン済みの普段のブラウザで操作したいとき）。</summary>
    [RelayCommand]
    private void OpenExternal(WorkItemListRowViewModel? row)
    {
        if (row is not { CanOpen: true }) return;
        try { Process.Start(new ProcessStartInfo(row.WebUrl) { UseShellExecute = true }); }
        catch (Exception ex) { ToastService.Error($"ブラウザで開けませんでした: {ex.Message}"); }
    }

    [RelayCommand]
    private void CopyId(WorkItemListRowViewModel? row) => ClipboardText.Set(row?.IdText);

    [RelayCommand]
    private void CopyTitle(WorkItemListRowViewModel? row) => ClipboardText.Set(row?.Title);

    /// <summary>指示用にコピー（<c>AB#1234 タイトル</c>）。番号だけでは PR か Issue か決まらないので、この形で渡す。</summary>
    [RelayCommand(CanExecute = nameof(IsWorkItemRow))]
    private void CopyMention(WorkItemListRowViewModel? row)
    {
        if (row?.Entry.WorkItem is { } item)
            ClipboardText.Set($"{WorkTicketStart.AzureBoardsPrefix}{item.Id} {item.Title}");
    }

    private static bool IsWorkItemRow(WorkItemListRowViewModel? row) => row?.IsWorkItem == true;

    [RelayCommand]
    private void CopyUrl(WorkItemListRowViewModel? row) => ClipboardText.Set(row?.WebUrl);

    /// <summary>リンクをコピー：貼る先がリッチテキストならリンク、プレーンテキストなら Markdown（TaskAzure と同じ）。</summary>
    [RelayCommand]
    private void CopyLink(WorkItemListRowViewModel? row)
    {
        if (row is not { CanOpen: true }) return;
        ClipboardText.SetLink(row.MarkdownLink, row.HtmlLink);
    }

    [RelayCommand]
    private void ToggleSettings()
    {
        if (!IsSettingsVisible) LoadSettingsInputs();
        IsSettingsVisible = !IsSettingsVisible;
    }

    private void LoadSettingsInputs()
    {
        var a = _settings.AzureDevOps;
        OrganizationUrlInput = a.OrganizationUrl;
        ProjectInput = a.Project;
        PrTargetsInput = string.Join(Environment.NewLine, a.PrTargets.Select(t => $"{t.Project}/{t.Repository}"));
    }

    /// <summary>設定を保存して取り直す。</summary>
    [RelayCommand]
    private async Task SaveSettingsAsync()
    {
        _access.Save(AzureDevOpsWorkItemClient.NormalizeOrganizationUrl(OrganizationUrlInput ?? ""), (ProjectInput ?? "").Trim(),
            (PrTargetsInput ?? "").Split('\n').Select(line => line.Split('/', 2, StringSplitOptions.TrimEntries))
                .Where(parts => parts is [{ Length: > 0 }, { Length: > 0 }]).Select(parts => (parts[0], parts[1])).ToList());
        IsSettingsVisible = false;
        await RefreshAsync();
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        var token = _loading.Next();
        IsLoading = true;
        ErrorText = "";
        StatusText = "読み込み中…";
        try
        {
            if (_access.ImportFromTaskAzure()) LoadSettingsInputs();
            if (_access.OrganizationUrl.Length == 0 || _access.Project.Length == 0)
            {
                OrganizationName = "";
                SetEntries([]);
                StatusText = "";
                ErrorText = "組織 URL とプロジェクトを設定してください（TaskAzure の設定と同じ値）。";
                LoadSettingsInputs();
                IsSettingsVisible = true;
                return;
            }
            OrganizationName = _access.Project;
            var read = await _access.ReadMineAsync(token);
            if (token.IsCancellationRequested) return;
            TakeIn(read.OrganizationUrl, read.Auth, read.Entries);
            StatusText = read.Summary;
            ErrorText = read.Warning;
        }
        catch (Exception ex)
        {
            // どんな失敗でもアプリは落とさない（⟳・F5 の非同期コマンドから例外が漏れると落ちる）。
            if (token.IsCancellationRequested) return;
            StatusText = "";
            ErrorText = _access.Explain(ex);
        }
        finally
        {
            NotifySignInChanged();
            if (!token.IsCancellationRequested) IsLoading = false;
        }
    }

    /// <summary>読めた一覧を出す。</summary>
    internal void TakeIn(string organizationUrl, System.Net.Http.Headers.AuthenticationHeaderValue auth, IReadOnlyList<WorkItemListEntry> entries)
    {
        _loadedAt = DateTime.UtcNow;
        _reading = (organizationUrl, auth);
        SetEntries(entries);
        ForgetDetails();
    }

    private void SetEntries(IReadOnlyList<WorkItemListEntry> entries)
    {
        _entries = entries;
        var items = entries.Where(e => e.WorkItem is not null).Select(e => e.WorkItem!).ToList();
        ResetOptions(StateOptions, items.Select(i => i.State));
        ResetOptions(TypeOptions, items.Select(i => i.WorkItemType));
        ApplyFilter();
    }

    /// <summary>選択肢を取れた値で作り直す。☑ は値で引き継ぎ、消えた値の ☑ は捨てる（見えない条件で全部消えないように）。</summary>
    private void ResetOptions(RowCollection<WorkItemFilterOption> options, IEnumerable<string> values)
    {
        var distinct = values.Where(v => v.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(v => v, StringComparer.CurrentCulture).ToList();
        if (options.Select(o => o.Value).SequenceEqual(distinct))
            return;
        var checkedValues = options.Where(o => o.IsChecked).Select(o => o.Value).ToHashSet(StringComparer.OrdinalIgnoreCase);
        options.ReplaceAll(distinct.Select(value => new WorkItemFilterOption(value, checkedValues.Contains(value), OnFilterOptionChanged)));
    }

    private void OnFilterOptionChanged()
    {
        if (!_batchingOptions) ApplyFilter();
    }

    private static string FilterLabel(string name, IEnumerable<WorkItemFilterOption> options)
    {
        var selected = options.Where(o => o.IsChecked).Select(o => o.Value).ToList();
        return selected.Count == 0 ? name : $"{name}: {string.Join(", ", selected)}";
    }

    private void ApplyFilter()
    {
        var filter = new WorkItemListFilter(FilterText,
            StateOptions.Where(o => o.IsChecked).Select(o => o.Value).ToList(),
            TypeOptions.Where(o => o.IsChecked).Select(o => o.Value).ToList());
        var visible = WorkItemList.Visible(_entries, filter);
        var hasChildren = WorkItemList.HasVisibleChildren(_entries, visible);
        // 文字で探している間は畳みを無視する——畳んだ中に合う行があっても見つからない、を避ける。
        var searching = FilterText.Trim().Length > 0;
        bool IsCollapsed(int i) => !searching && WorkItemList.CollapseKey(_entries[i]) is { } key && _collapsed.Contains(key);
        var shown = WorkItemList.Collapse(_entries, visible, IsCollapsed);
        Items.ReplaceAll(Enumerable.Range(0, _entries.Count).Where(i => shown[i])
            .Select(i => new WorkItemListRowViewModel(_entries[i], hasChildren[i], hasChildren[i] && IsCollapsed(i))));
        Reselect();
        foreach (var name in new[] { nameof(StateFilterLabel), nameof(TypeFilterLabel), nameof(IsStateFiltered), nameof(IsTypeFiltered), nameof(HasAnyFilter) })
            OnPropertyChanged(name);
        EmptyText = Items.Count > 0 ? ""
            : _entries.Count > 0 ? "条件に合うものはありません。"
            : _loadedAt != DateTime.MinValue ? "割り当たっている Work Item も進行中の PR もありません。" : "";
    }
}
