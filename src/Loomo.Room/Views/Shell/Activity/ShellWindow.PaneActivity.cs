namespace sk0ya.Loomo.App.Views;
/// <summary>ShellWindow: ペイン活動インジケータ（袖＝周辺視野）。Terminal / IDE / TS IDE の長い処理を
/// 袖カードのバッジで知らせ、ペインを見ていない間も実行中／承認待ち／完了／失敗を
/// 目の端で追えるようにする。ターミナルで動く Claude Code の作業中／人の番もここに出す（§24.1.1）。
/// 未確認結果は対象ペインが見えると消える。見張りは <see cref="PaneActivityMonitor"/>、ここはバッジ・タスクバーを描く側。</summary>
public partial class ShellWindow {
    private readonly PaneActivityTracker _paneActivity = new();
    private readonly Dictionary<PaneKind, (Border Chip, TextBlock Label)> _stageActivityBadges = new();

    private PaneActivityMonitor? _paneActivityMonitor;
    /// <summary>ターミナルと IDE の活動の見張り（<see cref="PaneActivityMonitor"/>）。描くのはこの partial。</summary>
    private PaneActivityMonitor PaneActivity {
        get {
            if (_paneActivityMonitor is not null)
                return _paneActivityMonitor;
            var monitor = new PaneActivityMonitor(_paneActivity, _settings, TerminalStatus, IsPaneWatched, this, this);
            monitor.BadgeChanged += UpdatePaneActivityBadge;
            monitor.FlashRequested += FlashTaskbarUntilForeground;
            monitor.ProgramsChanged += () => Running.RequestRefresh();
            monitor.ClaudeStateChanged += OnClaudeStateChanged;
            monitor.ClaudeTurnEnded += OnClaudeTurnEnded;
            return _paneActivityMonitor = monitor;
        }
    }
    /// <summary>普段使いの安定版を新しい版へ入れ替えてはいけない理由（§46。無ければ null）。乗り換えはシェルを残すが、
    /// 作業中の Claude Code は IDE の接続が切れ、開いているダイアログは答えを待ったまま閉じられる。</summary>
    internal string? StableSwitchBlocker() {
        if (_paneActivity.AgentTabs().Any(t => t.State == ClaudeAgentState.Working || ClaudeAgentTab.IsBlocked(t.State)))
            return "Claude Code が作業中";
        if (Application.Current.Windows.OfType<Window>().Any(w => w != this && w.IsVisible && w is not DetachedPaneWindow))
            return "ほかの窓が開いている";
        return null;
    }
    private void GoToTerminalTab(Guid tabId) {
        if (RevealDetachedTerminal(tabId))
            return;
        if (_terminalTabs.All(t => t.Id != tabId))
            return;   // 知らせを見るまでの間に閉じられた
        TileGroups.PrepareFor(PaneKind.Terminal, tabId);
        EnsurePaneVisibleOrSwapTopLeft(PaneKind.Terminal);
        ActivateTerminalTab(tabId);
        FocusPane(PaneKind.Terminal);
    }
    /// <summary>Claude Code が起きた・終わった：「Claude Code へ渡す」を出し入れし（§41）、申告の変化は見出しのタイトルを動かさないので
    /// 印を付け直すにはこちらから組み直す（§24.61）。</summary>
    private void OnClaudeStateChanged(Guid tabId) {
        BrowserSupport.UpdateBrowserSupportClaude();
        if (CurrentTerminalWorkspace.AllTabs.FirstOrDefault(t => t.Id == tabId) is { } tab)
            UpdateTerminalTab(tab, tab.View.HeaderTitle);
    }
    /// <summary>Claude Code のターンが終わった。Claude が書き換えたファイルを開いたままだと、古い本文のまま保存して Claude の変更を消しうる。
    /// 書き換えはタブの見張り（§24.57）が拾うが、取りこぼした場合の網としてターンの終わりにも確かめる（未保存の編集があるタブは読み直さない）。</summary>
    private void OnClaudeTurnEnded(Guid tabId) {
        _ = RefreshOpenEditorTabsFromDiskAsync();
        MotionOrders.RecordAfterTurn(tabId);   // 動きを録る（§44.3。許された見どころがあるときだけ・裏で）
        if (_activeTerminalTab?.Id == tabId)
            ClaudeHooks.RefreshContext();
    }
    /// <summary>ターミナルの進捗を Loomo のタスクバーのボタンにも出す（§24.35）。Loomo の外で作業していても見える。</summary>
    private void UpdateTaskbarProgress(PaneActivityKind activity, TerminalProgress progress) {
        var info = TaskbarItemInfo ??= new System.Windows.Shell.TaskbarItemInfo();
        info.ProgressState = activity switch {
            PaneActivityKind.ProgressError => System.Windows.Shell.TaskbarItemProgressState.Error,
            PaneActivityKind.Progress => progress.Kind switch {
                TerminalProgressKind.Indeterminate => System.Windows.Shell.TaskbarItemProgressState.Indeterminate,
                TerminalProgressKind.Warning => System.Windows.Shell.TaskbarItemProgressState.Paused,
                _ => System.Windows.Shell.TaskbarItemProgressState.Normal,
            },
            _ => System.Windows.Shell.TaskbarItemProgressState.None,
        };
        info.ProgressValue = progress.Percent / 100.0;
        _boxed?.QueueReport();   // タスクバーのボタンは箱のもの
    }
    private void FlashTaskbarUntilForeground() {
        if (_boxed is { } box) {
            box.Flash();
            return;
        }
        var handle = new System.Windows.Interop.WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero)
            return;
        var info = new FlashWindowInfo {
            cbSize = (uint)System.Runtime.InteropServices.Marshal.SizeOf<FlashWindowInfo>(),
            hwnd = handle,
            dwFlags = FlashwTray | FlashwTimerNoFg,
        };
        FlashWindowEx(ref info);
    }
    private const uint FlashwTray = 0x2;
    private const uint FlashwTimerNoFg = 0xC;
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct FlashWindowInfo {
        public uint cbSize;
        public IntPtr hwnd;
        public uint dwFlags;
        public uint uCount;
        public uint dwTimeout;
    }
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool FlashWindowEx(ref FlashWindowInfo info);
    /// <summary>そのペインが目に入っているか。別の部屋を選んでいる間は、箱がこの部屋の窓ごと隠すので、どのペインも見えていない
    /// （箱は別プロセスから隠すので、WPF の IsVisible には出ない）。</summary>
    private bool IsPaneWatched(PaneKind kind)
        => BoxNative.IsWindowVisible(new WindowInteropHelper(this).Handle) && (_dockActive ? IsDockPaneShown(kind) : IsPaneVisible(kind));
    /// <summary>隠れていた部屋が前に出た：見えるようになったターミナルの印を流す。</summary>
    private void OnRoomShown() {
        if (IsPaneWatched(PaneKind.Terminal))
            PaneActivity.MarkSeen(PaneKind.Terminal);
    }
    private void UpdatePaneActivityBadge(PaneKind kind) {
        if (kind == PaneKind.Terminal) {
            Worktrees.RefreshAgentMarks();
            _vm.Tabs.SetAgentStates(_paneActivity.AgentTabs());   // TABS の行の Claude の状態（§38.10・§38.12）
            RequestTerminalSupportRefresh();   // Claude の状態・前面のコマンドの変化はターミナルサポートにも効く（§39）
        }
        Running.RequestRefresh();   // Claude の状態の変化は、動いているもの面にも効く（§24.54）
        var exitCode = 0;
        TerminalProgress progress = default;
        var activity = kind switch {
            PaneKind.Terminal => _paneActivity.AggregateTerminal(out exitCode, out progress),
            _ => PaneActivityKind.None,
        };
        UpdateDockBarBadge(kind, activity);   // 袖なしのドックでは帯のアイコンが周辺視野（§24.1）
        if (kind == PaneKind.Terminal)
            UpdateTaskbarProgress(activity, progress);
        if (!_stageActivityBadges.TryGetValue(kind, out var badge))
            return;
        var (chip, label) = badge;
        switch (PaneActivityPresentation.BadgeTone(activity))
        {
            case PaneActivityBadgeTone.Accent:
                chip.Visibility = Visibility.Visible;
                chip.Background = (Brush)FindResource("Accent");
                // アクセント塗りの上なので文字色もテーマ連動（白固定だと明るいアクセントで読めない）。
                label.Foreground = (Brush)FindResource("AccentFg");
                break;
            case PaneActivityBadgeTone.Failed:
                chip.Visibility = Visibility.Visible;
                chip.Background = PaneActivityFailedBrush;
                label.Foreground = Brushes.White;   // 固定の赤地
                break;
            case PaneActivityBadgeTone.Succeeded:
                chip.Visibility = Visibility.Visible;
                chip.Background = PaneActivitySucceededBrush;
                label.Foreground = Brushes.White;   // 固定の緑地
                break;
            default:
                chip.Visibility = Visibility.Collapsed;
                break;
        }
        label.Text = PaneActivityPresentation.BadgeText(activity, kind == PaneKind.Terminal, exitCode, progress);
    }
    private static readonly Brush PaneActivitySucceededBrush =
        new SolidColorBrush(Color.FromRgb(0x2E, 0x9E, 0x5B));
    private static readonly Brush PaneActivityFailedBrush =
        new SolidColorBrush(Color.FromRgb(0xD9, 0x53, 0x4D));
    private void AttachActivityBadge(Grid cardRoot, PaneKind kind) {
        if (kind is not PaneKind.Terminal)
            return;
        var label = new TextBlock {
            FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, };
        var chip = new Border {
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 5, 5, 0), Padding = new Thickness(7, 2, 7, 2), CornerRadius = new CornerRadius(9), Visibility = Visibility.Collapsed, IsHitTestVisible = false, Child = label, };
        cardRoot.Children.Add(chip);
        _stageActivityBadges[kind] = (chip, label);
        UpdatePaneActivityBadge(kind);
    }
}
