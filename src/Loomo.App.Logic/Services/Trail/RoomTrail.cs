using System.ComponentModel;
using System.IO;
using System.Windows.Threading;
using sk0ya.Loomo.App.ViewModels;

namespace sk0ya.Loomo.App.Services;

/// <summary>
/// 軌跡（§27）の部屋の側：人の動き（ファイル・プレビュー・ブラウザ・ターミナル・ペイン・パネル・配置・Git・コミット）を記録し、点から元の場所へ戻る。しおり（§27.13）も。
/// </summary>
internal sealed partial class RoomTrail
{
    private readonly MenuItem TrailBookmarkMenuItem;
    private readonly Popup TrailDateTimePopup;
    private readonly ScrollViewer TrailScroll;
    private readonly ItemsControl TrailDots;
    private readonly RoomTabs _tabs;
    private readonly ShellViewModel _vm;
    private readonly CommandPaletteController Palette;
    private readonly EditorSupportController _editorSupport;
    private readonly IRoomEditors editors;
    private readonly IRoomPanes panes;
    private readonly IRoomTerminals terminals;
    private readonly IRoomWindow window;

    public RoomTrail(ITrailRoomView view, sk0ya.Loomo.Services.GitService git, TrailBarController trailBar, MenuItem trailBookmarkMenuItem, Popup trailDateTimePopup, ScrollViewer trailScroll, ItemsControl trailDots, RoomTabs tabs, ShellViewModel vm, CommandPaletteController palette, EditorSupportController editorsupport, IRoomEditors editors, IRoomPanes panes, IRoomTerminals terminals, IRoomWindow window)
    {
        this.view = view;
        _git = git;
        _trailBar = trailBar;
        TrailBookmarkMenuItem = trailBookmarkMenuItem;
        TrailDateTimePopup = trailDateTimePopup;
        TrailScroll = trailScroll;
        TrailDots = trailDots;
        _tabs = tabs;
        _vm = vm;
        Palette = palette;
        _editorSupport = editorsupport;
        this.editors = editors;
        this.panes = panes;
        this.terminals = terminals;
        this.window = window;
    }

    private System.Windows.Threading.Dispatcher Dispatcher => window.Window.Dispatcher;
    private List<EditorTab> _editorTabs => _tabs.Editors;
    private DisplayMode CurrentDisplayMode => view.CurrentDisplayMode;
    private PaneKind? FocusedPane => panes.Focused;
    private string? CurrentLayoutJson() => TrailLogic.SerializeLayout(view.LayoutSnapshot);
    private TrailFilePosition? ExcerptSourcePosition(EditorTab tab) => view.ExcerptSourcePosition(tab);
    private List<TerminalTab> _terminalTabs => _tabs.Terminals;
    private EditorTab? _activeEditorTab => _tabs.ActiveEditor;
    private TerminalTab? _activeTerminalTab => _tabs.ActiveTerminal;
    private BrowserTab? _activeBrowserTab => _tabs.ActiveBrowser;
    private Task OpenFileInNewEditorTabAsync(string path) => editors.OpenFileAsync(path);
    private void EnsurePaneVisibleOrSwapTopLeft(PaneKind kind) => panes.EnsureVisible(kind);
    private void FocusPane(PaneKind kind) => panes.Focus(kind);
    private void OpenCommandPalette(PaletteMode mode = PaletteMode.All, IReadOnlyList<PaletteCommand>? items = null) => Palette.Open(mode, items);
    private void ActivateTerminalTab(Guid id, bool focusView = true) => terminals.Activate(id, focusView);

    /// <summary>軌跡（操作ログ）バーの配線。エディタのファイル活性化・ブラウザ遷移・ ペイン／パネル切替を <see cref="TrailViewModel"/> へ記録し、ドットのクリックや バー上の Shift+ホイール（現在地の前後移動）でその地点へ戻る（素のホイールはバーの水平スクロール）。 バー左端の日付クリック→カレンダーで 過去の日の軌跡も表示できる。アイデア.md「Semantic Depth」構想の Thread Rail の種。 <para><b>新しい軌跡ソースの足し方（登録側はこれだけ）</b>： ①<see cref="TrailEntryKind"/> に enum 値を1つ追加し <c>Glyph</c>（ツールチップ・一意性テスト用）と <c>IconGeometry</c>（バーに描く絵姿）を対で1本ずつ足す。 ②<see cref="RegisterTrailJumps"/> にその種別の「戻る」処理を1行登録する。 ③記録したい場所（イベントハンドラ等）で <see cref="RecordTrail"/> を呼ぶ。 記録の抑制（復元・ジャンプ中）と離脱位置の上書きは <see cref="RecordTrail"/> が共通で面倒を見るので、 各ソースはこの3点以外を書かなくてよい。</para></summary>
    private TrailJumpCoordinator _trailJumpCoordinator = null!;
    private readonly sk0ya.Loomo.Services.GitService _git;
    private readonly ITrailRoomView view;
    private readonly TrailBarController _trailBar;
    private bool _trailSuppressed;
    private TrailPaneCommitController _trailPaneCommit = null!;
    private TrailEditCommitController _trailEditCommit = null!;
    private TrailCaretCommitController? _trailCaret;

    /// <summary>記録を止めているか（復元・軌跡を辿っている間・ワークスペースの切替中）。</summary>
    public bool Suppressed { get => _trailSuppressed; set => _trailSuppressed = value; }
    /// <summary>編集の点を「とどまったら確定」する係（保存の整形中は編集に数えない）。</summary>
    public TrailEditCommitController EditCommit => _trailEditCommit;
    /// <summary>同じファイルの遠くへ移ったときの点の係。</summary>
    public TrailCaretCommitController? Caret => _trailCaret;
    /// <summary>ペイン切替の点の係。</summary>
    public TrailPaneCommitController PaneCommit => _trailPaneCommit;
    private bool _trailBrowsingPast {
        get => _trailBar.BrowsingPast;
        set => _trailBar.BrowsingPast = value;
    }
    private string? _trailLastLayoutKey;
    public void InitializeTrail() {
        RegisterTrailJumps();
        InitializeTrailCommits();
        InitializeTrailBookmarks();
        _trailEditCommit = new TrailEditCommitController(_vm.Trail, () => _trailSuppressed,
            (position, record) => RecordTrail(position, record), TrailFilePositionOf);
        _trailCaret = new TrailCaretCommitController(_vm.Trail, () => _trailSuppressed,
            ActiveTrailFilePosition, TrailFilePositionOfOpenFile, CommitTrailCaret);
        _trailPaneCommit = new TrailPaneCommitController(
            () => _trailSuppressed,
            () => CurrentDisplayMode,
            () => FocusedPane,
            CommitTrailPane);
        _vm.Trail.JumpRequested += (_, entry) => JumpToTrailEntry(entry);
        _git.OperationExecuted += (_, e) =>
            Dispatcher.BeginInvoke(new Action(() => RecordTrailGit(e.Command, e.Success)));
        _vm.Trail.Entries.CollectionChanged += (_, _) =>
            Dispatcher.BeginInvoke(new Action(() => {
                if (!_trailBrowsingPast)
                    ScrollTrailToCurrent();
            }), DispatcherPriority.Loaded);
        TrailScroll.SizeChanged += (_, _) => _trailBar.UpdateTrailingMargin();
        TrailDateTimePopup.Closed += (_, _) => _trailBar.PopupClosed();
        window.Window.Deactivated += (_, _) => {
            if (TrailDateTimePopup.IsOpen) TrailDateTimePopup.IsOpen = false;
            _vm.Notifications.IsOpen = false;
        };
        _trailHourTicker = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
        _trailHourTicker.Tick += (_, _) => _vm.Trail.RefreshHourLabel();
        _trailHourTicker.Start();
        _ = Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() => _vm.Trail.EnsureLoaded()));
    }
    private DispatcherTimer? _trailHourTicker;
    private void RecordTrail(Action<DisplayMode, PaneKind?, string?> record) => RecordTrail(null, record);

    /// <param name="arriving">これから積む地点のファイル位置（分かるなら）。いま離れる場所がその近くなら、
    /// 離れた場所を別の点にしない（§27.3.3）。</param>
    private void RecordTrail(TrailFilePosition? arriving, Action<DisplayMode, PaneKind?, string?> record) {
        if (_trailSuppressed)
            return;
        // 待っている編集を先に確定する：後から確定すると、編集の点が移った先の点より後ろに並ぶ。
        _trailEditCommit?.CommitPending();
        var mode = CurrentDisplayMode;
        PaneKind? stagePane = null;   // 舞台（ソロ）は撤去済み。軌跡の列は旧データのために残っている
        var paneLayout = CurrentLayoutJson();
        if (_trailCaret?.TakeDeparture(arriving) is { } left) {
            // 立っている場所から遠くで離れた：近くの点の行を書き換えず、離れた場所を別の点にする。
            _vm.Trail.UpdateLatestPaneLayout(paneLayout);
            _vm.Trail.RecordFile(left.Path, left.Line, left.Column, mode, stagePane, paneLayout);
        }
        else
            RefreshLatestTrailFilePosition();
        _vm.Trail.UpdateLatestPaneLayout(paneLayout);
        record(mode, stagePane, paneLayout);
        _trailCaret?.Recorded();
    }
    /// <summary>同じファイルの遠くへ移ってとどまった（<see cref="TrailCaretCommitController"/>）。</summary>
    private void CommitTrailCaret(TrailFilePosition here) {
        // 待っていた編集がここで確定し、それが同じ場所を代表するなら File の点は要らない。
        _trailEditCommit.CommitPending();
        if (_trailCaret?.IsAwayFromAnchor(here) != true)
            return;
        RecordTrail(here, (mode, stagePane, layout) =>
            _vm.Trail.RecordFile(here.Path, here.Line, here.Column, mode, stagePane, layout));
    }
    private TrailFilePosition? ActiveTrailFilePosition()
        => _activeEditorTab is { IsRealized: true } tab ? TrailFilePositionOf(tab) : null;
    public void RefreshLatestTrailPaneLayout() {
        if (_trailSuppressed)
            return;
        var paneLayout = CurrentLayoutJson();
        _vm.Trail.UpdateLatestPaneLayout(paneLayout);
    }
    public void RecordTrailLayoutIfChanged() {
        var state = CurrentTrailLayoutState();
        var transition = TrailLogic.AdvanceLayoutKey(_trailLastLayoutKey, state.Key, _trailSuppressed);
        _trailLastLayoutKey = transition.Key;
        if (!transition.ShouldRecord)
            return;
        var label = TrailLogic.LayoutChangeLabel(state.Mode, state.StagePane);
        RecordTrail((recordMode, recordStagePane, layout) =>
            _vm.Trail.RecordLayout(state.Key, label, recordMode, recordStagePane, layout));
    }
    public void BeginTrailLayoutChange() {
        _trailLastLayoutKey = CurrentTrailLayoutState().Key;
    }
    private TrailLayoutState CurrentTrailLayoutState() {
        var snapshot = view.LayoutSnapshot;
        return TrailLogic.CreateLayoutState(CurrentDisplayMode, stagePane: null, snapshot, view.CurrentDockKey);
    }
    /// <summary>タブの「どのファイルのどこか」。抜粋タブは仮想文書なので、キャレットの下の抜粋の元ファイルの
    /// 位置に直す（§35.3）——戻るときは元ファイルを開き直す（抜粋タブは軌跡の戻り先にならない）。</summary>
    private TrailFilePosition? TrailFilePositionOf(EditorTab tab) {
        if (ExcerptSourcePosition(tab) is { } excerpt)
            return excerpt;
        var path = tab.PeekFilePath;
        if (!TrailLogic.IsRecordableFile(path, tab.PeekIsVirtual))
            return null;
        return tab.IsRealized ? new(path!, tab.Control.Caret.Line, tab.Control.Caret.Column) : new(path!, -1, -1);
    }
    public void RecordTrailEditorTab(EditorTab tab) {
        if (TrailFilePositionOf(tab) is not { } position)
            return;
        RecordTrail((mode, stagePane, layout) =>
            _vm.Trail.RecordFile(position.Path, position.Line, position.Column, mode, stagePane, layout));
    }
    /// <summary>離脱位置の上書き（§27.3.3）。近くで離れたときだけ——遠くで離れた分は <see cref="RecordTrail"/> が別の点にする。</summary>
    private void RefreshLatestTrailFilePosition() {
        if (_vm.Trail.LatestFilePosition is not { } latest || _vm.Trail.LatestFileTarget is not { } target)
            return;
        if (TrailFilePositionOfOpenFile(target) is { } here && TrailLogic.IsNearLine(latest.Line, here.Line))
            _vm.Trail.UpdateLatestFilePosition(target, here.Line, here.Column);
    }
    /// <summary>開いているファイルのいまのキャレット位置。抜粋タブを見ているなら、裏で開いている元タブの
    /// キャレットではなく抜粋の中の位置（そのときは他のファイルは分からない扱い）。</summary>
    private TrailFilePosition? TrailFilePositionOfOpenFile(string path) {
        if (_activeEditorTab is { } active && ExcerptSourcePosition(active) is { } excerpt)
            return string.Equals(excerpt.Path, path, StringComparison.OrdinalIgnoreCase) ? excerpt : null;
        var tab = _editorTabs.FirstOrDefault(t => t.IsRealized
            && string.Equals(t.PeekFilePath, path, StringComparison.OrdinalIgnoreCase));
        return tab is null ? null : new(path, tab.Control.Caret.Line, tab.Control.Caret.Column);
    }
    private void RecordTrailGit(string command, bool success) {
        if (!success)
            return;
        var (key, label) = TrailLogic.DescribeGitOperation(command);
        if (string.IsNullOrEmpty(key))
            return;
        RecordTrail((mode, stagePane, _) =>
            _vm.Trail.RecordGit(key, label, mode, stagePane));
    }
    public void RecordTrailPreview(EditorTab? sourceTab) {
        var path = sourceTab?.PeekFilePath;
        if (!TrailLogic.IsRecordableFile(path, sourceTab?.PeekIsVirtual ?? true))
            return;
        RecordTrail((mode, stagePane, layout) =>
            _vm.Trail.RecordPreview(path, mode, stagePane, layout));
    }
    /// <param name="redirectFrom">中継ページ（<see cref="BrowserRedirectHop"/>）から来たなら、その URL。
    /// 直前の地点がそれなら、点を足さずにこの行き先で置き換える。</param>
    public void RecordTrailBrowser(string? url, string? title, string? redirectFrom = null) {
        if (!TrailLogic.IsRecordableBrowserUrl(url, BrowserPaneController.DefaultBrowserUrl))
            return;
        RecordTrail((mode, stagePane, layout) =>
            _vm.Trail.RecordBrowser(url!, title, mode, stagePane, layout, redirectFrom));
    }
    public void RecordTrailTerminalTab(TerminalTab tab) {
        var label = TrailLogic.TerminalLabel(
            TabsViewModel.TerminalShellTitle(tab.View.HeaderTitle), null);
        RecordTrail((mode, stagePane, layout) =>
            _vm.Trail.RecordTerminal(tab.Id, label, mode, stagePane, layout));
    }
    public void RecordTrailPane(PaneKind kind) => _trailPaneCommit.Request(kind);

    private void CommitTrailPane(PaneKind kind) {
        var editor = _activeEditorTab;
        var terminal = _activeTerminalTab;
        var preview = _editorSupport.Source;
        var editorPosition = editor is null ? null : TrailFilePositionOf(editor);
        var terminalLabel = terminal is null ? null : TrailLogic.TerminalLabel(
            TabsViewModel.TerminalShellTitle(terminal.View.HeaderTitle), null);
        var target = TrailLogic.CreatePaneRecordTarget(
            kind, editorPosition?.Path, editorPosition is null, editorPosition?.Line ?? -1, editorPosition?.Column ?? -1,
            terminal?.Id, terminalLabel, preview?.PeekFilePath, preview?.PeekIsVirtual ?? true,
            BrowserPaneController.BrowserUrlOf(_activeBrowserTab), _activeBrowserTab?.CurrentTitle,
            BrowserPaneController.DefaultBrowserUrl);
        RecordTrail((recordMode, recordStagePane, recordLayout) =>
            _vm.Trail.Record(target.Kind, target.Target, target.Label, target.Line, target.Column,
                recordMode, recordStagePane, recordLayout));
    }
    public void RecordTrailPanel(SidebarPanel panel)
        => RecordTrail((mode, stagePane, layout) =>
            _vm.Trail.RecordPanel(panel.ToString(), TrailLogic.PanelDisplayName(panel), mode, stagePane, layout));
    private void RegisterTrailJumps() {
        _trailJumpCoordinator = new TrailJumpCoordinator(
            _vm.Trail,
            CanJumpToTrailEntry,
            RestoreTrailDisplayContext,
            () => _trailSuppressed,
            value => _trailSuppressed = value,
            value => _trailBrowsingPast = value);
        _trailJumpCoordinator.Register(TrailEntryKind.File, JumpToFileAsync);
        _trailJumpCoordinator.Register(TrailEntryKind.Browser, entry => { JumpToBrowser(entry); return Task.CompletedTask; });
        _trailJumpCoordinator.Register(TrailEntryKind.Pane, entry => { JumpToPane(entry); return Task.CompletedTask; });
        _trailJumpCoordinator.Register(TrailEntryKind.Panel, entry => { JumpToPanel(entry); return Task.CompletedTask; });
        _trailJumpCoordinator.Register(TrailEntryKind.Terminal, entry => { JumpToTerminal(entry); return Task.CompletedTask; });
        _trailJumpCoordinator.Register(TrailEntryKind.Preview, JumpToPreviewAsync);
        _trailJumpCoordinator.Register(TrailEntryKind.Session, _ => Task.CompletedTask);   // AI ペインの会話（撤去済み）。旧データの点は戻り先を持たない
        _trailJumpCoordinator.Register(TrailEntryKind.Layout, _ => Task.CompletedTask);
        _trailJumpCoordinator.Register(TrailEntryKind.Edit, JumpToFileAsync);
        _trailJumpCoordinator.Register(TrailEntryKind.Git, _ => Task.CompletedTask);
    }
    public void JumpToTrailEntry(TrailEntryViewModel entry) {
        _trailJumpCoordinator.Request(entry);
    }
    private bool CanJumpToTrailEntry(TrailEntryViewModel entry) => TrailLogic.CanJumpToEntry(
        entry.Kind,
        entry.Target,
        entry.PaneLayout,
        view.HasPane,
        id => _terminalTabs.Any(t => t.Id == id),
        _ => false);
    /// <summary>点を打ったときのタイル配置へ戻す。旧ソロ（撤去済み）の点は、舞台の裏にあったタイル配置へ戻すだけ。</summary>
    private void RestoreTrailDisplayContext(TrailEntryViewModel entry) {
        if (!string.IsNullOrWhiteSpace(entry.PaneLayout)) {
            // 壊れた1件だけ配置復元を省略し、対象へのジャンプは続ける。
            if (TrailLogic.TryDeserializeLayout(entry.PaneLayout, out var snapshot) && snapshot is not null)
                view.ApplyLayout(snapshot);
        }
    }
    private async Task JumpToFileAsync(TrailEntryViewModel entry) {
        if (!File.Exists(entry.Target))
            return;   // 消えたファイルはそっと何もしない（ブランチ切替等で戻ることもある）
        await OpenFileInNewEditorTabAsync(entry.Target);
        FocusPane(PaneKind.Editor);
        if (entry.Line >= 0)
            _activeEditorTab?.Control.NavigateTo(entry.Line, Math.Max(0, entry.Column));
        _trailCaret?.Land(ActiveTrailFilePosition());   // 過去の点に立った：ここからの遠い移動を新しい点にする
    }
    private async Task JumpToPreviewAsync(TrailEntryViewModel entry) {
        if (!File.Exists(entry.Target))
            return;   // 消えたファイルはそっと何もしない（ブランチ切替等で戻ることもある）
        await OpenFileInNewEditorTabAsync(entry.Target);
        if (_activeEditorTab is { } tab)
            view.OpenPreview(tab);
        _trailCaret?.Land(ActiveTrailFilePosition());
    }
    private void JumpToBrowser(TrailEntryViewModel entry) {
        EnsurePaneVisibleOrSwapTopLeft(PaneKind.Browser);
        FocusPane(PaneKind.Browser);
        view.NavigateBrowser(entry.Target);
    }
    private void JumpToPane(TrailEntryViewModel entry) {
        if (!Enum.TryParse<PaneKind>(entry.Target, out var pane))
            return;
        EnsurePaneVisibleOrSwapTopLeft(pane);
        FocusPane(pane);
        _trailPaneCommit.Remember(pane, entry.Mode);
    }
    private void JumpToPanel(TrailEntryViewModel entry) {
        if (!Enum.TryParse<SidebarPanel>(entry.Target, out var panel))
            return;
        _vm.RestorePanel(panel);   // 出せなくなったパネル（C# の消えた部屋）はそっと何もしない
    }
    private void JumpToTerminal(TrailEntryViewModel entry) {
        if (!Guid.TryParse(entry.Target, out var id) || _terminalTabs.All(t => t.Id != id))
            return;   // 閉じられたタブは復元不能なので何もしない
        EnsurePaneVisibleOrSwapTopLeft(PaneKind.Terminal);
        ActivateTerminalTab(id);
        FocusPane(PaneKind.Terminal);
        // 過去の地点なら、その頃の出力へ（§24.51）。いまに近い地点で飛ぶと、流れている出力の追従を止めてしまう。
        if (TerminalLineTimePolicy.ShouldScrollTo(entry.Timestamp, DateTime.Now)
            && _terminalTabs.FirstOrDefault(t => t.Id == id) is { } tab) {
            var at = entry.Timestamp;
            _ = Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() => tab.View.ScrollToTime(at)));
        }
    }
    public void OnTrailWheel(object sender, MouseWheelEventArgs e) => _trailBar.OnWheel(e);
    private void ScrollTrailToCurrent() => _trailBar.ScrollToCurrent();
    private void UpdateTrailTrailingMargin() => _trailBar.UpdateTrailingMargin();
    public void OnTrailBackToLatest(object sender, RoutedEventArgs e) => _trailBar.BackToLatest();
    public void OnTrailBackToLatestFromPopup(object sender, RoutedEventArgs e) => _trailBar.BackToLatestFromPopup();
    public void OnTrailDaySummaryFromPopup(object sender, RoutedEventArgs e) {
        TrailDateTimePopup.IsOpen = false;
        view.ShowTrailDay();
    }
    public void OnTrailShowDaySummary(object sender, RoutedEventArgs e) => view.ShowTrailDay();
    public void OnTrailReshowAwaySummary(object sender, RoutedEventArgs e) => view.ReshowAwaySummary();
    public void OnTrailDateTimeClick(object sender, RoutedEventArgs e) => _trailBar.ToggleDateTimePopup();
    public void OnTrailCalendarSelected(object? sender, SelectionChangedEventArgs e) => _trailBar.SelectCalendarDate();
    public void OnTrailHourSelected(object sender, RoutedEventArgs e) {
        if (sender is FrameworkElement { DataContext: TrailHourViewModel hour })
            _trailBar.SelectHour(hour);
    }
    public void OnTrailDateTimeLostFocus(object sender, KeyboardFocusChangedEventArgs e)
        => _trailBar.ClosePopupIfFocusLeaves(e);

    /// <summary>
    /// Git ペインで読んだコミットを軌跡の点にする（§24.103・GitLens 18.1.0 のコミット詳細の戻る／進む）。
    /// <para>Git ペインへ移っただけでは <c>Pane</c> の点しか残らず、blame・行の履歴・親コミットと飛び歩いたあとに「さっき読んでいたあのコミット」へ
    /// 戻れなかった。エディタ・ブラウザ・プレビューが対象まで戻るのと同じく、Git の面でも対象（コミット）まで戻す。</para>
    /// <para>点にするのは <b>人が Git ペインで読んでいるとき</b>だけ：選んだコミットに <see cref="CommitDwell"/> とどまり、そのとき Git ペインに
    /// フォーカスがある。矢印キーで一覧を流している間・読み直しで選択が付け直されただけ・軌跡を辿っている間（<c>_trailSuppressed</c>）は積まない。</para>
    /// </summary>
    /// <summary>選んだコミットにこれだけとどまったら点にする（§27.3.3 の「とどまったら確定」と同じ考え方）。</summary>
    private static readonly TimeSpan CommitDwell = TimeSpan.FromSeconds(1.5);

    private DispatcherTimer? _trailCommitTimer;

    private void InitializeTrailCommits() {
        _trailCommitTimer = new DispatcherTimer { Interval = CommitDwell };
        _trailCommitTimer.Tick += (_, _) => {
            _trailCommitTimer.Stop();
            CommitTrailCommit();
        };
        _vm.GitSession.History.PropertyChanged += OnGitHistoryPropertyChanged;
        _trailJumpCoordinator.Register(TrailEntryKind.Commit, JumpToCommitAsync);
    }

    private void OnGitHistoryPropertyChanged(object? sender, PropertyChangedEventArgs e) {
        if (e.PropertyName != nameof(ViewModels.GitHistoryViewModel.SelectedLogRow) || _trailCommitTimer is null)
            return;
        _trailCommitTimer.Stop();
        // 軌跡を辿って選び直した分は点にしない（辿った先で新しい点を積むと、過去を見ているだけで軌跡が伸びる）。
        if (_trailSuppressed)
            return;
        if (_vm.GitSession.History.SelectedLogRow?.Hash is not null)
            _trailCommitTimer.Start();
    }

    private void CommitTrailCommit() {
        if (_vm.GitSession.History.SelectedLogRow is not { Hash: { } hash } row
            || _vm.GitSession.RepositoryRoot is not { Length: > 0 } repository)
            return;
        // 人が Git ペインを読んでいるときだけ。読み直し・裏の fetch で選択が付け直されただけのものは積まない。
        if (FocusedPane != PaneKind.Git)
            return;
        RecordTrail((mode, stagePane, layout) =>
            _vm.Trail.RecordCommit(repository, hash, row.Subject, mode, stagePane, layout));
    }

    private async Task JumpToCommitAsync(TrailEntryViewModel entry) {
        if (!TrailLogic.TryParseCommitTarget(entry.Target, out var repository, out var hash))
            return;
        if (!Directory.Exists(repository)) {
            ToastService.Info($"このコミットのリポジトリがありません: {repository}");
            return;
        }
        EnsurePaneVisibleOrSwapTopLeft(PaneKind.Git);
        if (!await _vm.GitSession.SelectCommitInRepositoryAsync(repository, hash))
            ToastService.Info($"コミット {hash[..Math.Min(hash.Length, 8)]} が見つかりません（消えたか、別のリポジトリへ移っています）");
        FocusPane(PaneKind.Git);
    }

    /// <summary>軌跡のしおり（§27.13）。軌跡は自動で積まれる通過記録で、人が意味を付けた点が無かった——
    /// 「ここまで調べた」「この状態で再現した」と一言添えて残し、日をまたいだ一覧からそこへ戻る。
    /// しおりはメモ1つを地点（SQLite の行）に足すだけで、戻り方は普通のドットのクリックと同じ（§27.6）。</summary>
    /// <summary>右クリックされたドット（ドットの外で右クリックしたら null＝現在地が対象）。</summary>
    private TrailEntryViewModel? _trailContextEntry;
    /// <summary>開いているメニューが対象にしている地点。</summary>
    private TrailEntryViewModel? _trailMenuTarget;

    private void InitializeTrailBookmarks() {
        TrailDots.PreviewMouseRightButtonDown += (_, e) =>
            _trailContextEntry = (e.OriginalSource as FrameworkElement)?.DataContext as TrailEntryViewModel;
    }

    /// <summary>バーの右クリックメニューを開いた：対象（右クリックしたドット、無ければ現在地）に合わせて
    /// 「付ける／編集する」の見出しと可否を決める。</summary>
    public void OnTrailContextMenuOpened(object sender, RoutedEventArgs e) {
        _trailMenuTarget = _trailContextEntry ?? _vm.Trail.CurrentEntry;
        _trailContextEntry = null;
        var target = _trailMenuTarget;
        TrailBookmarkMenuItem.IsEnabled = CanBookmark(target);
        TrailBookmarkMenuItem.Header = target is { HasNote: true }
            ? "この地点のしおりを編集…"
            : _trailMenuTarget is not null && ReferenceEquals(target, _vm.Trail.CurrentEntry)
                ? "現在地にしおりを付ける…"
                : "この地点にしおりを付ける…";
    }

    public void OnTrailBookmarkEntry(object sender, RoutedEventArgs e) => BookmarkTrailEntry(_trailMenuTarget);

    public void OnTrailShowBookmarks(object sender, RoutedEventArgs e) => OpenTrailBookmarks();

    /// <summary>展開ビュー（§27.14）の開閉。バーを隠している間に開くなら、バーごと出す（展開ビューはバーの上に載る）。</summary>
    public void ToggleTrailExpanded() {
        var open = !_vm.Trail.Expanded || !_vm.Trail.Visible;
        if (open)
            _vm.Trail.Visible = true;
        _vm.Trail.Expanded = open;
    }

    /// <summary>Git の地点はログ専用で戻り先が無い（§27.6）ので、しおりを付けても戻れない。</summary>
    private static bool CanBookmark(TrailEntryViewModel? entry)
        => entry is not null && entry.Kind != TrailEntryKind.Git;

    /// <summary>地点にしおりを付ける（既にあれば編集・空にすれば外す）。</summary>
    public void BookmarkTrailEntry(TrailEntryViewModel? entry) {
        if (!CanBookmark(entry)) {
            ToastService.Info(entry is null
                ? "しおりを付ける地点がまだありません（ファイルやページを開くと軌跡に点が積まれます）。"
                : "Git の操作記録には戻り先が無いため、しおりを付けられません。");
            return;
        }
        var target = entry!;
        var answer = Dialogs.Prompt(window.Window, "しおり",
            $"「{target.Label}」（{target.Timestamp:M/d HH:mm}）に残す一言。空にするとしおりを外します。",
            target.Note ?? "", allowEmpty: true);
        if (answer is null)
            return;   // キャンセル
        _vm.Trail.SetNote(target, answer);
    }

    private const string TrailBookmarkCategory = "しおり";

    /// <summary>しおり一覧（新しい順・日をまたぐ）をパレットで開く。選ぶとその日の軌跡を出してその地点へ戻る。</summary>
    public void OpenTrailBookmarks() {
        var bookmarks = _vm.Trail.ListBookmarks();
        var items = bookmarks.Select(bookmark => new PaletteCommand(TrailBookmarkCategory, bookmark.Note,
            () => {
                if (!_vm.Trail.JumpToBookmark(bookmark))
                    ToastService.Info("そのしおりの地点が見つかりませんでした。");
            }) {
            Badge = bookmark.Timestamp.ToString("M/d HH:mm"),
            Detail = TrailBookmarkDetail(bookmark),
        }).ToList();
        if (items.Count == 0)
            items.Add(new PaletteCommand(TrailBookmarkCategory, "しおりはまだありません", () => { }) {
                Detail = "軌跡バーのドットを右クリック →「この地点にしおりを付ける…」、またはパレットの"
                         + "「いまの地点にしおりを付ける」で、通った地点に一言添えて残せます。",
            });
        OpenCommandPalette(PaletteMode.Command, items);
    }

    private static string TrailBookmarkDetail(TrailNoteRecord bookmark) {
        var kind = (TrailEntryKind)bookmark.Kind;
        var where = kind is TrailEntryKind.File or TrailEntryKind.Edit or TrailEntryKind.Preview or TrailEntryKind.Browser
            ? bookmark.Target
            : bookmark.Label;
        return $"{bookmark.Note}{Environment.NewLine}{Environment.NewLine}"
               + $"{bookmark.Label}{Environment.NewLine}{where}{Environment.NewLine}"
               + $"{bookmark.Timestamp:yyyy-MM-dd HH:mm:ss}{Environment.NewLine}{Environment.NewLine}"
               + "Enter でその日の軌跡を出し、この地点へ戻る";
    }
}
