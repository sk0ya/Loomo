using System.Windows.Shell;

namespace sk0ya.Loomo.App.Views;

/// <summary>ShellWindow: 箱（Loomo.App の窓）の中で開いているときの形。上の帯・設定・窓のボタンは箱が持つので、部屋は枠も
/// タイトルバーも持たない面になり、置き場所は箱が決める。やり取りは <see cref="BoxedRoomFeature"/>。箱が落ちたら
/// 自分のタイトルバーを出して、ふつうの窓として続ける。</summary>
public partial class ShellWindow : IBoxedRoomView {
    private BoxedRoomFeature? _boxed;
    private RoomPlace? _boxPlace;
    private Size _ownMinSize;
    private bool IsBoxed => _boxed is not null;

    /// <summary>箱の中の窓にする（Show の前に呼ぶ）。</summary>
    internal BoxedRoomFeature EnterBox(BoxLink link, InstanceRelayServer relay, RoomPlace place) {
        var box = _boxed = new BoxedRoomFeature(link, relay, this, _vm, _lspWorkspace, _terminal, _workspace) {
            Blocker = StableSwitchBlocker,
        };
        box.RemoveWorkspaceRequested += RemoveWorkspaceWithConfirm;
        _boxPlace = place;
        _startupShape = ShellWindowShape.Normal;
        _startupBounds = new ScreenRect(place.Left, place.Top, place.Left + place.Width, place.Top + place.Height);
        WindowStartupLocation = WindowStartupLocation.Manual;
        ShowActivated = place.Shown;
        ShowBoxedChrome(true);
        ContentRendered += (_, _) => box.QueueReport();
        // 左右に並べて狭くなった部屋では、サイドバーが広いままだとペインと右端の帯が押し出される。決めた幅は変えず、上限だけ掛ける。
        MainArea.SizeChanged += (_, _) =>
            SidebarColumn.MaxWidth = MainArea.ActualWidth < 1100 ? Math.Max(120, MainArea.ActualWidth * 0.35) : double.PositiveInfinity;
        return box;
    }

    private void ShowBoxedChrome(bool boxed) {
        TitleBar.Visibility = SettingsButtons.Visibility = boxed ? Visibility.Collapsed : Visibility.Visible;
        MainAreaFrame.Margin = boxed ? new Thickness(4, 0, 0, 6) : new Thickness(4, 0, 4, 6);   // 右の余白は箱が持つ
        if (_ownMinSize == default)
            _ownMinSize = new Size(MinWidth, MinHeight);
        (MinWidth, MinHeight) = boxed ? (0, 0) : (_ownMinSize.Width, _ownMinSize.Height);   // 区画より大きいままだと、隣の部屋や箱の外へはみ出す
        ResizeMode = boxed ? ResizeMode.NoResize : ResizeMode.CanResize;
        WindowChrome.SetWindowChrome(this, new WindowChrome {
            CaptionHeight = boxed ? 0 : 36, ResizeBorderThickness = new Thickness(boxed ? 0 : 6),
            CornerRadius = default, GlassFrameThickness = default, UseAeroCaptionButtons = false,
        });
    }

    /// <summary>タスクバーと Alt+Tab に出るのは箱だけにする。角も丸めない（箱の面の続きに見せる）。</summary>
    private void ApplyBoxedStyle(IntPtr hwnd) {
        if (!IsBoxed)
            return;
        SetTaskbarPresence(hwnd, shown: false);
        var square = DwmDoNotRound;
        _ = DwmSetWindowAttribute(hwnd, DwmCornerPreference, ref square, sizeof(int));
    }

    private static void SetTaskbarPresence(IntPtr hwnd, bool shown) {
        var style = GetWindowLongPtr(hwnd, GwlExStyle).ToInt64();
        style = shown ? style & ~WsExToolWindow | WsExAppWindow : style & ~WsExAppWindow | WsExToolWindow;
        SetWindowLongPtr(hwnd, GwlExStyle, new IntPtr(style));
    }

    /// <summary>窓そのものへの操作（Alt+F4・Win+↓ など）は、部屋の窓でなく箱の窓へ。</summary>
    private bool ForwardToBox(int systemCommand) {
        if (_boxed is not { } box)
            return false;
        var command = systemCommand switch {
            0xF060 => BoxCommand.CloseBox,         // SC_CLOSE
            0xF020 => BoxCommand.Minimize,         // SC_MINIMIZE
            SC_MAXIMIZE => BoxCommand.ToggleMaximize,
            _ => null,
        };
        if (command is null)
            return false;
        box.Command(command);
        return true;
    }

    private void AddTaskbarRecent(WorkspaceSnapshot workspace) {
        if (!IsBoxed)   // 箱の中では箱が載せる（タスクバーのボタンは箱のもの）
            _taskbarWorkspaceRecent.AddRecent(workspace);
    }

    // ── 箱から見える部屋（IBoxedRoomView）

    RoomReport IBoxedRoomView.Describe(RoomReport report) => report with {
        Window = new WindowInteropHelper(this).Handle.ToInt64(),
        Mode = DisplayModeLabel.Text,
        ModeDetail = MainPaneLabel.Visibility == Visibility.Visible ? MainPaneLabel.Text : "",
        ModeToolTip = MainPaneButton.ToolTip as string ?? "",
        ModeIcon = MainPaneIcon.Data?.ToString(System.Globalization.CultureInfo.InvariantCulture),
        Progress = (TaskbarItemInfo?.ProgressState ?? TaskbarItemProgressState.None).ToString(),
        ProgressValue = TaskbarItemInfo?.ProgressValue ?? 0,
    };

    void IBoxedRoomView.OpenMenu(RoomMenu menu) {
        if (PopupReopenGuard.ClosedSince(PaneTogglePopup, menu.PressedAt))
            return;   // 開いているメニューのボタンを押した＝閉じるだけ
        var at = PointFromScreen(new Point(menu.X, menu.Y));
        PaneTogglePopup.Placement = PlacementMode.RelativePoint;
        PaneTogglePopup.PlacementTarget = this;
        PaneTogglePopup.VerticalOffset = at.Y;
        PaneTogglePopup.HorizontalOffset = at.X - PaneTogglePopupRoot.Width;   // 右端の近くにあるので、右端をボタンにそろえる
        OnMainPaneClick(this, new RoutedEventArgs());
    }

    void IBoxedRoomView.ApplySpan(bool on) {
        if (on == _isSpanMaximized)
            return;
        if (!on) {
            ExitSpanState();
            return;
        }
        _isSpanMaximized = true;
        // 箱が窓を広げ終えてから、ペインをモニタごとの列へ分ける。
        _ = Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(() => {
            if (_isSpanMaximized)
                ReapplySpanPaneLayout();
        }));
    }

    void IBoxedRoomView.LeaveBox() {
        _boxed = null;
        if (_isSpanMaximized)
            ExitSpanState();
        ShowBoxedChrome(false);
        _fullscreenTitleBarHeight = GridLength.Auto;
        PaneTogglePopup.PlacementTarget = MainPaneButton;
        (PaneTogglePopup.Placement, PaneTogglePopup.HorizontalOffset, PaneTogglePopup.VerticalOffset) = (PlacementMode.Bottom, 0, 0);
        var hwnd = new WindowInteropHelper(this).Handle;
        ShowWindow(hwnd, 0);   // タスクバーへの出し入れは、隠してから変えて出し直すと効く
        SetTaskbarPresence(hwnd, shown: true);
        if (_boxPlace is { Shown: false } && Left < SystemParameters.VirtualScreenLeft)
            (Left, Top) = (SystemParameters.VirtualScreenLeft + 40, SystemParameters.VirtualScreenTop + 40);
        ShowWindow(hwnd, 5);
        UpdateSpanButtonVisibility();
    }

    private const int GwlExStyle = -20, DwmCornerPreference = 33, DwmDoNotRound = 1;
    private const long WsExToolWindow = 0x80, WsExAppWindow = 0x40000;

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern IntPtr SetWindowLongPtr(IntPtr hwnd, int index, IntPtr value);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
}
