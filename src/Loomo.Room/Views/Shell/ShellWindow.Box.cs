using System.Windows.Shell;

namespace sk0ya.Loomo.App.Views;

/// <summary>ShellWindow: 箱（Loomo.App の窓）の中で開いているときの形。上の帯・設定・窓のボタンは箱が持つので、部屋は枠も
/// タイトルバーも持たない面になり、置き場所は箱が決める。やり取りは <see cref="BoxedRoomFeature"/>。箱が落ちたら
/// 部屋も閉じ、箱を起こし直してそこへ戻る（<see cref="BoxRevival"/>）。</summary>
public partial class ShellWindow : IBoxedRoomView {
    private BoxedRoomFeature? _boxed;
    private RoomPlace? _boxPlace;

    /// <summary>箱の中の窓にする（Show の前に呼ぶ）。</summary>
    internal BoxedRoomFeature EnterBox(BoxLink link, InstanceRelayServer relay, RoomPlace place) {
        var box = _boxed = new BoxedRoomFeature(link, relay, this, _vm, _lspWorkspace, _terminal, _workspace) {
            Blocker = StableSwitchBlocker,
            Running = () => Running,
        };
        _boxPlace = place;
        ShowActivated = place.Shown;
        ContentRendered += (_, _) => box.QueueReport();
        // 左右に並べて狭くなった部屋では、サイドバーが広いままだとペインと右端の帯が押し出される。決めた幅は変えず、上限だけ掛ける。
        MainArea.SizeChanged += (_, _) =>
            SidebarColumn.MaxWidth = MainArea.ActualWidth < 1100 ? Math.Max(120, MainArea.ActualWidth * 0.35) : double.PositiveInfinity;
        return box;
    }

    /// <summary>箱が決めた場所へ置く（Show の前）。タスクバーと Alt+Tab に出るのは箱だけにする。角も丸めない（箱の面の続きに見せる）。</summary>
    private void ApplyBoxedStyle(IntPtr hwnd) {
        if (_boxPlace is not { } at)
            return;
        // 拡大率の違うモニタへ移すと 1 回目は大きさが変わるので、同じモニタの上でもう 1 回置く。
        for (var i = 0; i < 2; i++)
            SetWindowPos(hwnd, IntPtr.Zero, at.Left, at.Top, at.Width, at.Height, SWP_NOZORDER | SWP_NOACTIVATE);
        var style = GetWindowLongPtr(hwnd, GwlExStyle).ToInt64();
        SetWindowLongPtr(hwnd, GwlExStyle, new IntPtr(style & ~WsExAppWindow | WsExToolWindow));
        var square = DwmDoNotRound;
        _ = DwmSetWindowAttribute(hwnd, DwmCornerPreference, ref square, sizeof(int));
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

    // ── 箱から見える部屋（IBoxedRoomView）

    RoomReport IBoxedRoomView.Describe(RoomReport report) => report with {
        Window = new WindowInteropHelper(this).Handle.ToInt64(),
        Progress = (TaskbarItemInfo?.ProgressState ?? TaskbarItemProgressState.None).ToString(),
        ProgressValue = TaskbarItemInfo?.ProgressValue ?? 0,
    };

    void IBoxedRoomView.ApplyVeil(bool on) {
        var value = on ? 1 : 0;
        var hwnd = new WindowInteropHelper(this).Handle;
        _ = DwmSetWindowAttribute(hwnd, DwmCloak, ref value, sizeof(int));
        if (on)
            BoxNative.YieldForeground(hwnd);   // 見えない部屋へ打たせない
    }

    async Task<RoomDrawn> IBoxedRoomView.WhenDrawnAsync() {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var hwnd = new WindowInteropHelper(this).Handle;
        // 「出て」と「描けたら教えて」は別の道で届くので、先に着くことがある。
        while (!BoxNative.IsWindowVisible(hwnd) && clock.ElapsedMilliseconds < 2000)
            await Task.Delay(5);
        var shown = clock.ElapsedMilliseconds;
        // 窓が出ると WPF は全部を描き直す。そのコマが画面に載るまで待つ（2 コマ待っても見た目は変わらず、切り替えが 20ms ほど遅れるだけだった）。
        await NextFrameAsync();
        await Task.Run(BoxNative.WaitComposed);
        return new RoomDrawn(shown, clock.ElapsedMilliseconds);
    }

    private static Task NextFrameAsync() {
        var done = new TaskCompletionSource();
        void OnFrame(object? sender, EventArgs e) {
            CompositionTarget.Rendering -= OnFrame;
            done.TrySetResult();
        }
        CompositionTarget.Rendering += OnFrame;
        return done.Task;
    }

    void IBoxedRoomView.OpenWorkItem(WorkItemOrder order) {
        if (order.Start is { } ticket)
            _ = WorkStart.StartWorkOnTicketAsync(ticket);
        else if (order.Pull is { } pull)
            AzurePullRequests.OpenActions(pull);
        else if (Uri.TryCreate(order.Url, UriKind.Absolute, out var url) && url.Scheme is "http" or "https")
            _ = OpenUrlInBrowserAsync(order.Url!, order.Title);
    }

    void IBoxedRoomView.DoFiles(FilesOrder order) {
        switch (order.Kind) {
            case FilesOrderKind.Browser: _ = OpenFileInBrowserAsync(order.Path); break;
            case FilesOrderKind.Terminal: OnSetInTerminalRequested(this, new TerminalSetRequest(order.Path, order.IsDirectory)); break;
            case FilesOrderKind.Viewer: OpenPathInViewer(order.Path); break;
            case FilesOrderKind.Compare: SelectionActions.CompareFilesInDiff(new FileCompareRequest(order.Path, order.Other)); break;
            case FilesOrderKind.Search: SearchInFolder(order.Path); break;
            case FilesOrderKind.Blame: _ = ShowGitBlameAsync(order.Path); break;
            case FilesOrderKind.History: _ = SelectionActions.ShowGitHistoryAsync(order.Path); break;
            case FilesOrderKind.SwitchBranch: OnRepositoryActionRequested(this, new(order.Path, RepositoryActionKind.SwitchBranch)); break;
            case FilesOrderKind.OpenChanges: OnRepositoryActionRequested(this, new(order.Path, RepositoryActionKind.OpenChanges)); break;
            case FilesOrderKind.OpenLog: OnRepositoryActionRequested(this, new(order.Path, RepositoryActionKind.OpenLog)); break;
            case FilesOrderKind.Visited: _vm.Recent.RecordFolder(order.Path); break;
            case FilesOrderKind.Moved when order.Other is { } to: OnFolderTreeEntryRenamed(new EntryRenamedEventArgs(order.Path, to, order.IsDirectory)); break;
            case FilesOrderKind.Deleted: OnFolderTreeEntryDeleted(order.Path); break;
        }
    }

    Task<int> IBoxedRoomView.MoveFileAsync(FileMoveOrder order) => _fileMoves?.HandleAsync(order) ?? Task.FromResult(0);

    private async Task ShowGitBlameAsync(string fullPath) {
        fullPath = Path.GetFullPath(fullPath);
        await OpenFileInNewEditorTabAsync(fullPath);
        FocusPane(PaneKind.Editor);
        _editorTabs.FirstOrDefault(t => string.Equals(t.PeekFilePath, fullPath, StringComparison.OrdinalIgnoreCase))?.Control.ExecuteCommand("Gblame");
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

    private const int GwlExStyle = -20, DwmCloak = 13, DwmCornerPreference = 33, DwmDoNotRound = 1;
    private const long WsExToolWindow = 0x80, WsExAppWindow = 0x40000;

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern IntPtr SetWindowLongPtr(IntPtr hwnd, int index, IntPtr value);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
}
