using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Threading;
using sk0ya.Loomo.App.Layout;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.Services.Terminal;
using static sk0ya.Loomo.App.Views.WindowNative;

namespace sk0ya.Loomo.App.Views;

/// <summary>箱の窓。上の帯と設定の窓だけを持ち、その下の区画には部屋（別のプロセスの窓）が重なる。部屋をどう起こし、並べ、
/// 重ねるかは <see cref="BoxController"/> が決める。</summary>
internal sealed partial class BoxWindow : Window, IBoxView
{
    private const double GapWidth = 8;
    private readonly BoxController _box;
    private readonly WorkspaceListViewModel _workspaces;
    private readonly Lazy<BoxSettingsViewModel> _settings;
    private readonly TaskbarWorkspaceRecentService _recent;
    private readonly ShellWindowPlacementStore _placements = new();
    private readonly DispatcherTimer _settingsPoll = new() { Interval = TimeSpan.FromSeconds(3) };
    private readonly List<Window> _tools = [];
    private readonly IdleMemoryTrim _trim;
    private SettingsWindow? _settingsWindow, _keyboardWindow;
    private ShellWindowPlacement? _startup;
    private ScreenRect? _normalBounds, _spanRestore;
    private WindowState _lastShownState;
    private IntPtr _handle;
    private int _openMenus;
    private DateTime _mainMenuClosedAt;

    public BoxWindow(BoxController box, WorkspaceListViewModel workspaces, Lazy<BoxSettingsViewModel> settings, TaskbarWorkspaceRecentService recent,
        TitleBarViewModel titleBar, WorkItemsViewModel workItems, Lazy<FilesBoardViewModel> files)
    {
        (_box, _workspaces, _settings, _recent, _titleBar, _workItems, _files) = (box, workspaces, settings, recent, titleBar, workItems, files);
        InitializeComponent();
        _trim = new IdleMemoryTrim(TimeSpan.FromSeconds(5), () => _tools.Count > 0 || _filesWindow.IsOpen || ((IBoxView)this).HoldsForeground);
        box.FirstUp.ContinueWith(_ => _trim.Request(), CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.FromCurrentSynchronizationContext());
        TaskbarItemInfo = new TaskbarItemInfo();
        Tabs.ItemsSource = box.Rooms;
        WorkspaceSwitcher.DataContext = workspaces;
        WorkspaceSwitcher.CloseRequested += (_, _) => WorkspacePopup.IsOpen = false;
        WorkspaceSwitcher.RemoveRequested += OnRemoveWorkspace;
        PopupReopenGuard.Track(WorkspacePopup);
        InitializeItems();
        InitializeSearch();
        WorkspacePopup.Closed += (_, _) => _box.GiveForegroundSoon();
        Deactivated += (_, _) =>
        {
            WorkspacePopup.IsOpen = false;
            LeaveSearch();
        };
        workspaces.WorkspaceRemoved += (_, id) => _ = new PtyHostClient().KillWorkspaceAsync(id);   // 常駐ホストに残るシェル（§34）
        _settingsPoll.Tick += (_, _) => _settings.Value.Poll();

        Bar.SizeChanged += (_, _) => FitTabs();
        RightButtons.SizeChanged += (_, _) => FitTabs();
        TabScroll.ScrollChanged += (_, e) =>
        {
            if (e.ExtentWidthChange != 0)
                FitTabs();   // 印や名前が変わってタブの幅が変わった
        };
        StateChanged += (_, _) => OnStateChanged();
        LocationChanged += (_, _) => RememberBounds();
        SizeChanged += (_, _) => RememberBounds();
        Loaded += (_, _) =>
        {
            if (_startup?.Shape == ShellWindowShape.Span)
                Span();
            _box.Attach(this, _workspaces);
        };

        var monitors = MonitorAreas.All();
        if (box.OpenAt is { } at)
        {
            _startup = new ShellWindowPlacement(at, ShellWindowShape.Normal);
            WindowStartupLocation = WindowStartupLocation.Manual;
        }
        else if (_placements.Load(ShellWindowPlacementPolicy.MonitorKey(monitors)) is { } saved)
        {
            _startup = saved;
            if (ShellWindowPlacementPolicy.IsReachable(saved.Bounds, monitors))
                WindowStartupLocation = WindowStartupLocation.Manual;
        }
    }

    /// <summary>サインアウト中：部屋の終わりを待たずに閉じる。</summary>
    public bool IsSessionEnding { get; set; }

    public void TakeInSettings(IReadOnlySet<string> changed)
    {
        if (_settings.IsValueCreated)
            _settings.Value.TakeInSettings(changed);
        if (changed.Contains("titleBar"))
            _titleBar.TakeIn();
    }

    // ── 窓の場所と大きさ

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var source = (HwndSource)PresentationSource.FromVisual(this)!;
        _handle = source.Handle;
        // 箱が描くのは上の帯だけで、残りは部屋の窓が覆う。GPU で描くと窓ぜんぶの大きさの描画先を抱え、それだけで 16MB ほど使う（§31.22）。
        // 一覧・設定の窓は別の窓なので、これまでどおり GPU で描く。
        source.CompositionTarget!.RenderMode = RenderMode.SoftwareOnly;
        source.AddHook(WndProc);
        MaximizedWorkArea.Attach(this);
        if (_startup is { } saved && WindowStartupLocation == WindowStartupLocation.Manual)
        {
            // 拡大率の違うモニタへ移すと 1 回目は大きさが変わるので、同じモニタの上でもう 1 回置く。
            SetBounds(saved.Bounds);
            SetBounds(saved.Bounds);
            _normalBounds = saved.Bounds;
        }
        else
            RememberBounds();
        if (_startup?.Shape == ShellWindowShape.Maximized)
            WindowState = WindowState.Maximized;
        UpdateWindowButtons();
    }

    private void SetBounds(ScreenRect at)
        => SetWindowPos(_handle, IntPtr.Zero, at.Left, at.Top, at.Right - at.Left, at.Bottom - at.Top, SWP_NOZORDER | SWP_NOACTIVATE);

    private ScreenRect? Bounds => _handle != IntPtr.Zero && GetWindowRect(_handle, out var r) && r.Right > r.Left
        ? new ScreenRect(r.Left, r.Top, r.Right, r.Bottom) : null;

    private void RememberBounds()
    {
        if (WindowState == WindowState.Normal && _spanRestore is null && Bounds is { } bounds)
            _normalBounds = bounds;
    }

    private void OnStateChanged()
    {
        if (WindowState != WindowState.Minimized)
            _lastShownState = WindowState;
        UpdateWindowButtons();
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, _box.Place);
    }

    private void UpdateWindowButtons()
    {
        var wide = _spanRestore is not null || WindowState == WindowState.Maximized;
        MaximizeIcon.Data = wide ? CaptionGlyphs.Restore : CaptionGlyphs.Maximize;
        MaximizeButton.ToolTip = wide ? "元に戻す" : "最大化";
        SpanButton.ToolTip = _spanRestore is not null ? "元に戻す" : "全モニタへ最大化";
        SpanButton.Visibility = MonitorAreas.Of(_handle) is { } area && MonitorAreas.SideBySide(area).Count >= 2
            ? Visibility.Visible : Visibility.Collapsed;
        // 縁を掴む幅。最大化中は要らない。
        Body.Margin = wide ? new Thickness(0, 0, 4, 0) : new Thickness(4, 0, 4, 4);
    }

    /// <summary>横に並んだモニタぜんぶへ広げる。並んでいなければ false。</summary>
    private bool Span()
    {
        if (MonitorAreas.Of(_handle) is not { } current || MonitorAreas.SideBySide(current) is not { Count: >= 2 } areas)
            return false;
        WindowState = WindowState.Normal;
        if (Bounds is not { } before)
            return false;
        _spanRestore = before;
        SetBounds(SpanLayoutPlanner.MaximizeRect(current, areas));
        AfterSpan();
        return true;
    }

    private void Unspan()
    {
        if (_spanRestore is not { } before)
            return;
        _spanRestore = null;
        SetBounds(before);
        AfterSpan();
    }

    private void AfterSpan()
    {
        UpdateWindowButtons();
        UpdateLayout();
        _box.Place();
    }

    private void SavePlacement()
    {
        if ((_spanRestore ?? _normalBounds) is not { } bounds)
            return;
        var state = WindowState == WindowState.Minimized ? _lastShownState : WindowState;
        var shape = _spanRestore is not null ? ShellWindowShape.Span
            : state == WindowState.Maximized ? ShellWindowShape.Maximized : ShellWindowShape.Normal;
        _placements.Save(new ShellWindowPlacement(bounds, shape), ShellWindowPlacementPolicy.MonitorKey(MonitorAreas.All()));
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        SavePlacement();
        if (!IsSessionEnding && !_box.TryClose())
            e.Cancel = true;   // 部屋が全部閉じたら、もう一度閉じにくる
    }

    private const int WmSysCommand = 0x0112, WmNcLeftButtonDown = 0x00A1, WmNcRightButtonUp = 0x00A5, ScSize = 0xF000, ScMove = 0xF010, ScMaximize = 0xF030, HtCaption = 2;

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr w, IntPtr l, ref bool handled)
    {
        switch (msg)
        {
            case BoxNative.WmMouseActivate:
                _box.OnActivated();   // 前面になる前に部屋を上げておく（後からだと一瞬覆う）
                break;
            case BoxNative.WmActivate when (w.ToInt64() & 0xFFFF) != 0 && (w.ToInt64() >> 16 & 0xFFFF) == 0:
                _box.OnActivated();
                break;
            case BoxNative.WmSetCursor:
                _box.OnCursorOverBox();
                break;
            case BoxNative.WmWindowPosChanged:
                _box.Place();
                break;
            case WmNcLeftButtonDown:
                LeaveSearch();   // 帯の空きを押した
                break;
            case WmNcRightButtonUp when w.ToInt64() == HtCaption:
                handled = true;
                OpenBarMenu();
                break;
            case BoxNative.WmEnterSizeMove:
                _box.OnSizing(true);
                break;
            case BoxNative.WmExitSizeMove:
                _box.OnSizing(false);
                break;
            case BoxNative.WmDisplayChange:
                UpdateWindowButtons();
                break;
            case WmSysCommand when _spanRestore is { } before:
                var command = (int)(w.ToInt64() & 0xFFF0);
                if (command == ScMaximize)
                {
                    Unspan();
                    handled = true;
                }
                else if (command is ScMove or ScSize)
                {
                    _spanRestore = null;
                    if (command == ScMove && (w.ToInt64() & 0xF) == HtCaption && Bounds is { } now && GetCursorPos(out var cursor))
                    {
                        var at = SpanPaneLayoutPolicy.RestorePlacement(now.Left, now.Top, now.Right - now.Left, cursor.X,
                            before.Left, before.Top, before.Right, before.Bottom);
                        SetBounds(new ScreenRect(at.Left, at.Top, at.Left + at.Width, at.Top + at.Height));
                    }
                    AfterSpan();
                }
                break;
        }
        return IntPtr.Zero;
    }

    // ── 箱の働きから見える窓（IBoxView）

    IntPtr IBoxView.Handle => _handle;
    bool IBoxView.IsMinimized => WindowState == WindowState.Minimized;
    bool IBoxView.IsSpanned => _spanRestore is not null;
    bool IBoxView.HoldsForeground => WorkspacePopup.IsOpen || _running.IsPinned || _work.IsPinned || _filesWindow.IsPinned || _openMenus > 0 || _searching || !IsWindowEnabled(_handle);
    bool IBoxView.HasOpenWindows => _tools.Count > 0;

    ScreenRect? IBoxView.Slot(int index)
    {
        return PhysicalBounds(index == 0 ? LeftSlot : RightSlot);
    }

    private static ScreenRect? PhysicalBounds(FrameworkElement slot)
    {
        if (slot.ActualWidth < 4 || slot.ActualHeight < 4 || PresentationSource.FromVisual(slot) is null)
            return null;
        var a = slot.PointToScreen(new Point());
        var b = slot.PointToScreen(new Point(slot.ActualWidth, slot.ActualHeight));
        return new ScreenRect((int)Math.Round(a.X), (int)Math.Round(a.Y), (int)Math.Round(b.X), (int)Math.Round(b.Y));
    }

    void IBoxView.Refresh()
    {
        var pair = _box.Shown.Count == 2;
        LeftColumn.Width = new GridLength(pair ? _box.Ratio : 1, GridUnitType.Star);
        RightColumn.Width = pair ? new GridLength(1 - _box.Ratio, GridUnitType.Star) : new GridLength(0);
        GapColumn.Width = new GridLength(pair ? GapWidth : 0);
        LeftColumn.MinWidth = RightColumn.MinWidth = pair ? 160 : 0;
        LeftSlot.Child = Cover(_box.Shown.ElementAtOrDefault(0));
        RightSlot.Child = Cover(_box.Shown.ElementAtOrDefault(1));
        ShowStart(_box.AtStart);
        SearchBox.IsEnabled = SearchButton.IsEnabled = _box.CanSearch;
        SearchPlaceText.Text = _box.SearchPlaceLabel;
        SearchPlaceButton.ToolTip = $"探す場所：{SearchPlaceText.Text}";   // 長い名前は欄では切れる
        ShowItems();
        RefreshFiles();
        TileButton.ToolTip = pair ? "並べるのをやめる" : "左右に並べる";
        System.Windows.Automation.AutomationProperties.SetName(TileButton, (string)TileButton.ToolTip);
        if (pair)
            TileButton.SetResourceReference(BackgroundProperty, "SelectionBg");
        else
            TileButton.ClearValue(BackgroundProperty);
        Title = _box.Active is { } active ? $"{active.Label} - Loomo" : "Loomo";
        UpdateLayout();
        FitTabs();
        if (_box.Active is { } room)
            (Tabs.ItemContainerGenerator.ContainerFromItem(room) as FrameworkElement)?.BringIntoView();
    }

    private WorkspaceSwitcherView? _start;

    /// <summary>何も開いていないときの開始画面。＋と同じ一覧なので、その間は＋を出さない。</summary>
    private void ShowStart(bool on)
    {
        NewButton.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
        if (on == _start is not null)
            return;
        if (!on)
        {
            Body.Children.Remove(_start);
            _start = null;
            return;
        }
        _start = new WorkspaceSwitcherView { IsPage = true, DataContext = _workspaces };
        _start.RemoveRequested += OnRemoveWorkspace;
        Grid.SetColumnSpan(_start, 3);
        Body.Children.Add(_start);
        _start.PrepareForOpen();
    }

    /// <summary>部屋の窓がまだ無い・終わってしまった区画に見せるもの。</summary>
    private FrameworkElement? Cover(BoxRoom? room)
    {
        if (room is null or { IsUp: true })
            return null;
        TextBlock Line(string text) => new()
        {
            Text = text, HorizontalAlignment = HorizontalAlignment.Center, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center,
        };
        var panel = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16) };
        var line = Line(room.HasEnded ? $"「{room.Label}」が予期せず終了しました。" : "開いています…");
        line.SetResourceReference(TextBlock.ForegroundProperty, room.HasEnded ? "Fg" : "FgDim");
        line.SetResourceReference(TextBlock.FontSizeProperty, "Fs13");
        panel.Children.Add(line);
        if (!room.HasEnded)
            return panel;
        var button = new Button { Content = "開き直す", Margin = new Thickness(0, 12, 0, 0), HorizontalAlignment = HorizontalAlignment.Center, Style = (Style)FindResource("FlatButton") };
        button.Click += (_, _) => _box.Reopen(room);
        panel.Children.Add(button);
        return panel;
    }

    void IBoxView.RefreshReport(RoomReport report)
    {
        TaskbarItemInfo.ProgressState = Enum.TryParse<TaskbarItemProgressState>(report.Progress, out var progress) ? progress : TaskbarItemProgressState.None;
        TaskbarItemInfo.ProgressValue = report.ProgressValue;
    }

    void IBoxView.KeepToolWindowsInFront(bool on)
    {
        var front = BoxNative.GetForegroundWindow();
        foreach (var tool in _tools.OrderBy(t => t.IsActive))
        {
            var handle = new WindowInteropHelper(tool).Handle;
            if (handle == IntPtr.Zero)
                continue;
            if (on)
                BoxNative.Raise(handle);
            else
                BoxNative.PutBelow(handle, front);   // よそのアプリへ移った：その上に残らない
        }
        if (on)
            _running.Raise();
        else
            _running.Close();
        if (on)
            _work.Raise();
        else
            _work.Close();
        _filesWindow.OnForeground(on);
    }

    void IBoxView.ShowError(string message) => Dialogs.Message(this, message, "Loomo", MessageBoxButton.OK, MessageBoxImage.Error);

    bool IBoxView.Confirm(string message, string caption)
        => Dialogs.Message(this, message, caption, MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;

    void IBoxView.Restore()
    {
        if (WindowState == WindowState.Minimized)
            WindowState = _lastShownState;
        Activate();
    }

    void IBoxView.Minimize() => WindowState = WindowState.Minimized;
    void IBoxView.ToggleMaximize() => OnMaximizeClick(this, new RoutedEventArgs());
    void IBoxView.AddRecent(string folder, string? name) => _recent.AddRecent(new WorkspaceSnapshot { RootPath = folder, CustomName = name });

    /// <summary>左端の縦の帯（部屋の側）で掴まれた：ボタンを離すまで、カーソルに付いて動く。</summary>
    void IBoxView.FollowCursor()
    {
        if (WindowState != WindowState.Normal || _spanRestore is not null || Bounds is not { } from || !GetCursorPos(out var start))
            return;
        void Follow(object? sender, EventArgs e)
        {
            if (!BoxNative.LeftButtonDown || WindowState != WindowState.Normal)
            {
                CompositionTarget.Rendering -= Follow;
                return;
            }
            if (!GetCursorPos(out var now))
                return;
            int dx = now.X - start.X, dy = now.Y - start.Y;
            SetBounds(new ScreenRect(from.Left + dx, from.Top + dy, from.Right + dx, from.Bottom + dy));
        }
        CompositionTarget.Rendering += Follow;
    }

    // ── 帯：Loomo のメニュー

    private void OnMenuClick(object sender, RoutedEventArgs e)
    {
        // 開いている間にもう一度押したとき：押し下げでメニューは閉じているので、ここで開き直さない。
        if (PopupReopenPolicy.WasClosedRecently(_mainMenuClosedAt, DateTime.UtcNow))
            return;
        MainMenu.PlacementTarget = MenuButton;
        MainMenu.Placement = PlacementMode.Bottom;
        MainMenu.IsOpen = true;
    }

    private void OnMainMenuOpened(object sender, RoutedEventArgs e) => _openMenus++;

    private void OnMainMenuClosed(object sender, RoutedEventArgs e)
    {
        _mainMenuClosedAt = DateTime.UtcNow;
        OnMenuClosed(sender, e);
    }

    // ── 帯：検索

    /// <summary>検索欄に打っている。その間は前面を部屋へ渡さない。</summary>
    private bool _searching;

    private void OnSearchBoxMouseDown(object sender, MouseButtonEventArgs e)
    {
        SearchInput.Focus();   // 欄の余白を押した
        e.Handled = true;
    }

    private void OnSearchFocused(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (_searching)
            return;
        _searching = true;
        QueueSuggest();   // 前に打った語が残っていれば、その候補を出し直す
    }

    private void OnSearchUnfocused(object sender, KeyboardFocusChangedEventArgs e)
    {
        // 右クリックの「貼り付け」や、探す場所を選んでいる間は、欄に居るまま。
        if (e.NewFocus is not (MenuItem or System.Windows.Controls.ContextMenu)
            && !(e.NewFocus is Visual next && SearchBox.IsAncestorOf(next)))
            LeaveSearch();
    }

    private DateTime _searchPlaceClosedAt;

    private void OnSearchPlaceClick(object sender, RoutedEventArgs e)
    {
        if (PopupReopenPolicy.WasClosedRecently(_searchPlaceClosedAt, DateTime.UtcNow))
            return;
        SearchPlaceMenu.Items.Clear();
        foreach (var choice in _box.SearchChoices())
        {
            if (choice.Path is not null && SearchPlaceMenu.Items.Count == 2)
                SearchPlaceMenu.Items.Add(new Separator());
            var item = new MenuItem
            {
                Header = new TextBlock { Text = choice.Label },   // 名前の「_」をアクセスキーにしない
                IsChecked = choice.IsCurrent,
                ToolTip = choice.Path,
            };
            item.Click += (_, _) =>
            {
                _box.SearchIn(choice.Value);
                QueueSuggest();
                // 閉じたメニューが焦点を戻し終えてから、続けて打てるように欄へ。
                Dispatcher.BeginInvoke(DispatcherPriority.Input, () => SearchInput.Focus());
            };
            SearchPlaceMenu.Items.Add(item);
        }
        SearchPlaceMenu.PlacementTarget = SearchPlaceButton;
        SearchPlaceMenu.Placement = PlacementMode.Bottom;
        SearchPlaceMenu.IsOpen = true;
    }

    private void OnSearchPlaceMenuClosed(object sender, RoutedEventArgs e)
    {
        _searchPlaceClosedAt = DateTime.UtcNow;
        OnMenuClosed(sender, e);
    }

    /// <summary>欄から離れて、前面を部屋へ返す。焦点も外す（残すと、次に帯を押しただけで欄へ戻ってしまう）。</summary>
    private void LeaveSearch()
    {
        if (!_searching)
            return;
        _searching = false;
        CloseSuggestions();
        Keyboard.ClearFocus();
        FocusManager.SetFocusedElement(this, null);
        FitTabs();
        _box.GiveForegroundSoon();
    }

    private async void OnSearchKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            SearchInput.Clear();
            LeaveSearch();
        }
        else if (e.Key is Key.Up or Key.Down && SearchInput.IsKeyboardFocused && SearchPopup.IsOpen)
        {
            e.Handled = true;
            SearchSuggestions.Move(e.Key == Key.Down ? 1 : -1);
        }
        else if (e.Key == Key.Enter && SearchInput.IsKeyboardFocused)
        {
            e.Handled = true;
            if (SearchInput.Text.Trim().Length == 0 || e.IsRepeat)
                return;
            if (SearchPopup.IsOpen && SearchSuggestions.Selected is { } row)
                await ChooseAsync(row);
            else
                await SearchAllAsync();
        }
    }

    // ── 帯：タブとワークスペースの一覧

    /// <summary>タブの幅を、帯に残っている幅へ収める（あふれたらホイールで横に送る）。窓を掴む余白も残す。
    /// 検索欄は、タブが全部入るときだけ欄のまま出し、入らなければ虫眼鏡だけにする。</summary>
    private void FitTabs()
    {
        var search = SearchBox.IsVisible ? SearchBox.ActualWidth + SearchBox.Margin.Right : SearchButton.IsVisible ? SearchButton.ActualWidth : 0;
        var free = Bar.ActualWidth - RightButtons.ActualWidth - LeftItems.ActualWidth + search - MenuButton.ActualWidth - NewButton.ActualWidth - 60;
        if (SearchItem.Visibility != Visibility.Visible)
        {
            TabScroll.MaxWidth = Math.Max(120, free);
            Resources["TabNameWidth"] = Math.Clamp(TabScroll.MaxWidth - 82, 44, 220);
            return;
        }
        var box = SearchBox.Width + SearchBox.Margin.Right;
        var open = _searching || TabScroll.ExtentWidth <= free - box;
        SearchBox.Visibility = open && !_box.AtStart ? Visibility.Visible : Visibility.Collapsed;
        SearchButton.Visibility = open || _box.AtStart ? Visibility.Collapsed : Visibility.Visible;
        TabScroll.MaxWidth = Math.Max(120, free - (_box.AtStart ? 0 : open ? box : SearchButton.Width));
        Resources["TabNameWidth"] = Math.Clamp(TabScroll.MaxWidth - 82, 44, 220);   // 82：印・× と余白
    }

    private void OnTabWheel(object sender, MouseWheelEventArgs e)
    {
        TabScroll.ScrollToHorizontalOffset(TabScroll.HorizontalOffset - e.Delta);
        e.Handled = true;
    }

    private static BoxRoom? RoomOf(object sender) => (sender as FrameworkElement)?.DataContext as BoxRoom;

    private void OnTabClick(object sender, RoutedEventArgs e)
    {
        if (RoomOf(sender) is not { } room)
            return;
        if (room is { IsActive: true, IsUp: true, Folder: null })
            _workspaces.OpenFolderCommand.Execute(null);   // まだ何も開いていない部屋。タブの名前が「フォルダーを開く」
        else
            _box.Select(room);
    }

    private void OnTabMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Middle && RoomOf(sender) is { } room)
        {
            _box.CloseRoom(room);
            e.Handled = true;
        }
    }

    private void OnTabMenuOpened(object sender, RoutedEventArgs e)
    {
        _openMenus++;
        if (((ContextMenu)sender).DataContext is not BoxRoom room)
            return;
        var tiled = room.IsPaired && _box.Shown.Count == 2;
        var index = _box.Rooms.IndexOf(room);
        foreach (var item in ((ContextMenu)sender).Items.OfType<MenuItem>())
            switch (item.Header)
            {
                case "左に並べる": item.IsEnabled = _box.Rooms.Count > 1 && !(tiled && _box.Shown[0] == room); break;
                case "タブを左へ動かす": item.IsEnabled = index > 0; break;
                case "タブを右へ動かす": item.IsEnabled = index < _box.Rooms.Count - 1; break;
                case "新しいウィンドウへ移す": item.IsEnabled = _box.Rooms.Count > 1 && _box.CanMoveOut(room); break;
                case "別のウィンドウへ移す": FillOtherWindows(item, room); break;
                case "右に並べる": item.IsEnabled = _box.Rooms.Count > 1 && !(tiled && _box.Shown[1] == room); break;
                case "並べるのをやめる": item.Visibility = room.IsPaired ? Visibility.Visible : Visibility.Collapsed; break;
            }
    }

    private void OnMenuClosed(object sender, RoutedEventArgs e)
    {
        _openMenus--;
        _box.GiveForegroundSoon();
    }

    /// <summary>ほかに開いている Loomo の窓（題は、そこで選んでいるワークスペース）。無ければ項目ごと出さない。</summary>
    private void FillOtherWindows(MenuItem menu, BoxRoom room)
    {
        menu.Items.Clear();
        foreach (var (process, title) in BoxNeighbours.All())
        {
            var item = new MenuItem { Header = new TextBlock { Text = title } };   // 文字列のままだと _ が飛び先の印として消える
            item.Click += (_, _) => _box.MoveToBox(room, process);
            menu.Items.Add(item);
        }
        menu.Visibility = menu.Items.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        menu.IsEnabled = _box.CanMoveOut(room);
    }

    private void OnTabTileLeft(object sender, RoutedEventArgs e) => Tile(sender, right: false);
    private void OnTabTileRight(object sender, RoutedEventArgs e) => Tile(sender, right: true);

    private void Tile(object sender, bool right)
    {
        if (RoomOf(sender) is { } room)
            _box.Tile(room, right);
    }

    private void OnTabMoveLeft(object sender, RoutedEventArgs e) => MoveTabBy(sender, -1);
    private void OnTabMoveRight(object sender, RoutedEventArgs e) => MoveTabBy(sender, 1);

    private void MoveTabBy(object sender, int step)
    {
        if (RoomOf(sender) is { } room)
            _box.MoveTabBy(room, step);
    }

    private void OnTabToNewWindow(object sender, RoutedEventArgs e)
    {
        if (RoomOf(sender) is { } room)
            _box.MoveToNewWindow(room);
    }

    private void OnTabUntile(object sender, RoutedEventArgs e) => _box.Untile();

    private void OnTabClose(object sender, RoutedEventArgs e)
    {
        if (RoomOf(sender) is { } room)
            _box.CloseRoom(room);
    }

    private void OnNewRoomClick(object sender, RoutedEventArgs e) => ToggleWorkspaces();

    void IBoxView.OpenNewRoomMenu()
    {
        Activate();
        ToggleWorkspaces();
    }

    private void ToggleWorkspaces()
    {
        if (_workspaces.Workspaces.Count == 0)
        {
            _workspaces.OpenFolderCommand.Execute(null);   // 初回：空の一覧を挟まない
            return;
        }
        PopupReopenGuard.Toggle(WorkspacePopup, () =>
        {
            WorkspacePopup.PlacementTarget = NewButton;
            WorkspaceSwitcher.PrepareForOpen();
        });
    }

    /// <summary>一覧からの削除。開いているワークスペースなら、部屋を閉じ終えてから消す。</summary>
    private async void OnRemoveWorkspace(object? sender, WorkspaceEntryViewModel entry)
    {
        if (Dialogs.Message(this, WorkspaceListViewModel.RemoveQuestion(entry.Label), "ワークスペースの削除",
                MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK)
            return;
        if (await _box.ReleaseForRemovalAsync(entry.Id))
            _workspaces.RemoveWorkspaceCommand.Execute(entry);
    }

    // ── 帯：窓のボタン

    /// <summary>選んでいる部屋を右に、もう 1 つを左に並べる。並べていれば、やめる。</summary>
    private void OnTileClick(object sender, RoutedEventArgs e) => _box.Command(BoxCommand.TileRoom);

    private void OnMinimizeClick(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void OnMaximizeClick(object sender, RoutedEventArgs e)
    {
        if (_spanRestore is not null)
            Unspan();
        else
            WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    }

    private void OnSpanClick(object sender, RoutedEventArgs e)
    {
        if (_spanRestore is not null)
            Unspan();
        else if (!Span())
            WindowState = WindowState.Maximized;
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();

    private void OnSlotSizeChanged(object sender, SizeChangedEventArgs e) => _box.Place();

    private void OnSplitterDragCompleted(object sender, DragCompletedEventArgs e)
    {
        var width = LeftColumn.ActualWidth + RightColumn.ActualWidth;
        if (width > 0)
            _box.SetRatio(LeftColumn.ActualWidth / width);
        _box.GiveForegroundSoon();
    }

    // ── 設定の窓

    private void OnSettingsClick(object sender, RoutedEventArgs e) => ShowSettings();

    private void OnKeyboardClick(object sender, RoutedEventArgs e) => ShowKeyboard();

    void IBoxView.OpenSettings(string page)
    {
        if (page == BoxOps.Keyboard || page.StartsWith(BoxOps.Keyboard + ":", StringComparison.Ordinal))
        {
            ShowKeyboard();
            if (page.Length > BoxOps.Keyboard.Length)
                _settings.Value.Keyboard.RevealCommand(page[(BoxOps.Keyboard.Length + 1)..]);
            return;
        }
        if (Enum.TryParse<SettingsCategory>(page, out var category))
            _settings.Value.Show(category);
        ShowSettings();
    }

    private void ShowSettings()
    {
        if (_settingsWindow is null)
        {
            _settings.Value.OpenKeyboard = ShowKeyboard;
            _settingsWindow = ShowTool(new SettingsWindow(new SettingsView(), "設定") { DataContext = _settings.Value });
            _settingsPoll.Start();
            _settingsWindow.Closed += (_, _) =>
            {
                _settingsWindow = null;
                _settingsPoll.Stop();
            };
        }
        else
            Front(_settingsWindow);
    }

    private void ShowKeyboard()
    {
        if (_keyboardWindow is null)
        {
            _keyboardWindow = ShowTool(new SettingsWindow(new KeybindingsView(), "キーボードショートカット") { DataContext = _settings.Value.Keyboard, Width = 880, Height = 680 });
            _keyboardWindow.Closed += (_, _) => _keyboardWindow = null;
        }
        else
            Front(_keyboardWindow);
    }

    private SettingsWindow ShowTool(SettingsWindow window)
    {
        window.Owner = this;
        window.Closed += (_, _) =>
        {
            _tools.Remove(window);
            _trim.Request();
            _box.GiveForegroundSoon();
        };
        _tools.Add(window);
        window.Show();
        Front(window);
        return window;
    }

    private static void Front(Window window)
    {
        if (window.WindowState == WindowState.Minimized)
            window.WindowState = WindowState.Normal;
        window.Activate();
        BoxNative.Raise(new WindowInteropHelper(window).Handle);
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool IsWindowEnabled(IntPtr window);
}
