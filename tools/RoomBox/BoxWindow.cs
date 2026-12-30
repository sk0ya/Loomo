using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Threading;

namespace RoomBox;

/// <summary>
/// 箱。自分では中身を持たず、部屋（別プロセスの窓）を自分の区画へ合わせ続ける。
/// <para>重なり順の決まり：<b>箱は前面に居座らない</b>。帯を押し終えたら前面を部屋へ渡し、前面の部屋を基準に箱と他の部屋を
/// 「その下」へ並べる——Windows は前面の窓より上へよその窓を並べ替えさせないが、下へなら置ける。最前面（topmost）は帯を押している間だけ。</para>
/// </summary>
internal sealed class BoxWindow : Window
{
    private readonly Fit _fit;
    private readonly bool _poll;
    private readonly List<Room> _rooms;
    private readonly StackPanel _tabs = new() { Orientation = Orientation.Horizontal };
    private readonly Border[] _slots = [new(), new()];
    private readonly Room?[] _inSlot = new Room?[2];
    private readonly ColumnDefinition _rightColumn = new() { Width = new GridLength(0) };
    private readonly ColumnDefinition _gapColumn = new() { Width = new GridLength(0) };
    private readonly Native.WinEventProc _onForeground;
    private readonly DispatcherTimer _pollTimer;
    private bool IsChild => _fit is Fit.Child or Fit.Detached;
    private Room? _active;
    private IntPtr _handle;
    private bool _split, _sizing, _closing, _giving, _raised;
    private int _focusedSlot;
    private Meter? _meter;

    public BoxWindow(Fit fit, bool poll, List<Room> rooms)
    {
        (_fit, _poll, _rooms) = (fit, poll, rooms);
        Title = "箱";
        Width = 960; Height = 600; MinWidth = 400; MinHeight = 300;
        Left = 20; Top = 20;
        WindowStyle = WindowStyle.None;
        Background = new SolidColorBrush(Color.FromRgb(24, 24, 28));
        WindowChrome.SetWindowChrome(this, new WindowChrome
        {
            CaptionHeight = 36, ResizeBorderThickness = new Thickness(6), GlassFrameThickness = new Thickness(0, 0, 0, 1), UseAeroCaptionButtons = false,
        });

        var bar = new DockPanel { Height = 36, LastChildFill = false };
        void Add(string text, Action click, Dock dock)
        {
            var button = BarButton(text, click);
            DockPanel.SetDock(button, dock);
            bar.Children.Add(button);
        }
        bar.Children.Add(_tabs);
        Add("閉じる", Close, Dock.Right);
        Add("最小化", () => WindowState = WindowState.Minimized, Dock.Right);
        Add("2つ並べる", ToggleSplit, Dock.Right);

        var body = new Grid { Margin = new Thickness(6, 0, 6, 6) };
        body.ColumnDefinitions.Add(new ColumnDefinition());
        body.ColumnDefinitions.Add(_gapColumn);
        body.ColumnDefinitions.Add(_rightColumn);
        Grid.SetColumn(_slots[1], 2);
        var splitter = new GridSplitter { HorizontalAlignment = HorizontalAlignment.Stretch, Background = Brushes.DimGray, ResizeBehavior = GridResizeBehavior.PreviousAndNext };
        Grid.SetColumn(splitter, 1);
        body.Children.Add(_slots[0]); body.Children.Add(splitter); body.Children.Add(_slots[1]);
        foreach (var slot in _slots)
            slot.SizeChanged += (_, _) => Follow();

        var root = new DockPanel();
        DockPanel.SetDock(bar, Dock.Top);
        root.Children.Add(bar); root.Children.Add(body);
        Content = root;

        _onForeground = (_, _, hwnd, _, _, _, _) => OnForeground(hwnd);
        _pollTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(100) };
        _pollTimer.Tick += (_, _) => Place();
        SourceInitialized += (_, _) =>
        {
            _handle = new WindowInteropHelper(this).Handle;
            HwndSource.FromHwnd(_handle)!.AddHook(WndProc);
            Native.SetWinEventHook(3, 3, IntPtr.Zero, _onForeground, 0, 0, 0);
            _meter = new Meter(_handle, Dispatcher);
        };
        Loaded += async (_, _) =>
        {
            if (_poll) _pollTimer.Start();
            foreach (var room in _rooms) await StartRoomAsync(room);   // 並びを毎回同じにする
            Log.Write("ready", new { fit = _fit.ToString(), poll = _poll });
        };
        StateChanged += (_, _) => { Place(); if (WindowState != WindowState.Minimized) GiveForegroundSoon(); };
        Closing += OnClosing;
    }

    // ── 部屋の起動・終了 ─────────────────────────────

    private async Task StartRoomAsync(Room room)
    {
        BuildTabs();
        room.Start();
        var process = room.Process!;
        process.EnableRaisingEvents = true;
        process.Exited += (_, _) => Dispatcher.BeginInvoke(() => OnRoomExited(room));
        IntPtr window;
        while ((window = room.FindWindow()) == IntPtr.Zero)
        {
            if (process.HasExited) return;
            await Task.Delay(50);
        }
        Adopt(room, window);
        if (_inSlot[0] is null) Show(room, 0);
        else if (_inSlot[0] != room && _inSlot[1] != room) { Native.ShowWindowAsync(window, 0); room.Shown = false; }
        BuildTabs();
    }

    private void Adopt(Room room, IntPtr window)
    {
        Native.ShowWindowAsync(window, 0);
        // 枠を外し、タスクバーと Alt+Tab から外す（1 つのアプリに見せる）。
        var style = Native.GetLong(window, Native.GwlStyle).ToInt64() & ~(Native.WsCaption | Native.WsThickFrame);
        var ex = Native.GetLong(window, Native.GwlExStyle).ToInt64() & ~Native.WsExAppWindow | Native.WsExToolWindow;
        if (IsChild)
            style = style & ~Native.WsPopup | Native.WsChild;
        Native.SetLong(window, Native.GwlStyle, new IntPtr(style));
        Native.SetLong(window, Native.GwlExStyle, new IntPtr(ex));
        if (_fit == Fit.Owner) Native.SetLong(window, Native.GwlOwner, _handle);
        if (IsChild) Native.SetParent(window, _handle);
        if (_fit == Fit.Detached)
        {
            var ok = Native.AttachThreadInput(Native.GetCurrentThreadId(), Native.GetWindowThreadProcessId(window, out _), false);
            Log.Write("detach", new { room = room.Name, ok, error = ok ? 0 : System.Runtime.InteropServices.Marshal.GetLastWin32Error() });
        }
        room.Window = window;
        Log.Write("adopted", new { room = room.Name });
    }

    private void OnRoomExited(Room room)
    {
        Log.Write("exited", new { room = room.Name });
        room.Window = IntPtr.Zero;
        room.Shown = false;
        if (_active == room) _active = null;
        if (_closing)
        {
            if (_rooms.All(r => !r.Alive)) Close();
            return;
        }
        for (var i = 0; i < 2; i++)
            if (_inSlot[i] == room)
                _slots[i].Child = BarButton($"{room.Name} は終わりました。開き直す", () => _ = Reopen(room));
        Place();
        BuildTabs();
    }

    private async Task Reopen(Room room)
    {
        await StartRoomAsync(room);
        for (var i = 0; i < 2; i++)
            if (_inSlot[i] == room) Show(room, i);
    }

    private void OnClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        var alive = _rooms.Where(r => r.Alive).ToList();
        if (alive.Count == 0) return;
        // 保存の確認は部屋に任せ、全部が終わってから箱も閉じる。
        e.Cancel = true;
        _closing = true;
        foreach (var room in alive) Native.PostMessage(room.Window, Native.WmClose, IntPtr.Zero, IntPtr.Zero);
    }

    // ── 見せる ───────────────────────────────────────

    private void Show(Room room, int slot)
    {
        if (!room.Alive) return;
        _focusedSlot = slot;
        var other = 1 - slot;
        if (_inSlot[other] == room) _inSlot[other] = _inSlot[slot];
        _inSlot[slot] = room;
        _slots[slot].Child = null;
        _active = room;
        Place();   // 新しい部屋を出してから、
        Native.SetForegroundWindow(room.Window);
        foreach (var hidden in _rooms.Where(r => r.Shown && !Visible(r)))   // 前の部屋を隠す（逆だと箱の地が一瞬見える）
        {
            Native.ShowWindowAsync(hidden.Window, 0);
            hidden.Shown = false;
        }
        Order();
        BuildTabs();
    }

    private bool Visible(Room room) => _inSlot[0] == room || _split && _inSlot[1] == room;

    private void ToggleSplit()
    {
        _split = !_split;
        _rightColumn.Width = _split ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        _gapColumn.Width = new GridLength(_split ? 6 : 0);
        UpdateLayout();
        if (_split)
        {
            var next = _inSlot[1] ?? _rooms.FirstOrDefault(r => r.Alive && r != _inSlot[0]);
            if (next is not null) Show(next, 1);
        }
        else if (_inSlot[0] is { } first) Show(first, 0);
    }

    private void Follow() { if (!_poll) Place(); }

    /// <summary>見えている部屋を区画へ合わせる。頼むだけで待たない（固まった部屋に箱が付き合わない）。</summary>
    private void Place()
    {
        if (_handle == IntPtr.Zero) return;
        var minimized = WindowState == WindowState.Minimized;
        for (var i = 0; i < 2; i++)
        {
            if (_inSlot[i] is not { Alive: true } room || i == 1 && !_split) continue;
            if (minimized)
            {
                if (room.Shown) { Native.ShowWindowAsync(room.Window, 0); room.Shown = false; }
                continue;
            }
            var slot = _slots[i];
            if (slot.ActualWidth < 4 || PresentationSource.FromVisual(slot) is null) continue;
            var a = slot.PointToScreen(new Point());
            var b = slot.PointToScreen(new Point(slot.ActualWidth, slot.ActualHeight));
            int x = (int)Math.Round(a.X), y = (int)Math.Round(a.Y), w = (int)Math.Round(b.X) - x, h = (int)Math.Round(b.Y) - y;
            if (IsChild)
            {
                var p = new System.Drawing.Point(x, y);
                Native.ScreenToClient(_handle, ref p);
                (x, y) = (p.X, p.Y);
            }
            Native.SetWindowPos(room.Window, IntPtr.Zero, x, y, w, h,
                Native.NoZOrder | Native.NoActivate | Native.Async | (room.Shown ? 0 : Native.ShowWindowFlag | Native.FrameChanged));
            room.Shown = true;
        }
        _meter?.Track(_inSlot.Take(_split ? 2 : 1).Where(r => r is { Shown: true }).Select(r => r!.Window).ToArray());
    }

    /// <summary>前面の部屋のすぐ下へ、他の部屋・箱の順に並べる。</summary>
    private void Order()
    {
        if (IsChild || _active is not { Shown: true } active) return;
        const uint flags = Native.NoMove | Native.NoSize | Native.NoActivate | Native.Async;
        if (_fit == Fit.Overlay) Native.SetWindowPos(_handle, active.Window, 0, 0, 0, 0, flags);
        foreach (var room in _rooms.Where(r => r != active && r.Shown && Visible(r)))
            Native.SetWindowPos(room.Window, active.Window, 0, 0, 0, 0, flags);
    }

    /// <summary>帯を押している間だけ部屋を最前面に上げる（箱が前面になる＝部屋を覆うため）。離したら <see cref="Lower"/>。
    /// 先に応答を確かめ、返事の無い部屋には頼むだけにする（固まった部屋に箱が付き合わない）。</summary>
    private void Raise()
    {
        if (_fit != Fit.Overlay || _raised) return;
        _raised = true;
        foreach (var room in _rooms.Where(r => r.Shown && Visible(r)))
        {
            var answers = Native.SendMessageTimeout(room.Window, 0, IntPtr.Zero, IntPtr.Zero, 2, 50, out _) != IntPtr.Zero;
            Native.SetWindowPos(room.Window, new IntPtr(-1), 0, 0, 0, 0, Native.NoMove | Native.NoSize | Native.NoActivate | (answers ? 0 : Native.Async));
        }
    }

    private void Lower()
    {
        if (!_raised) return;
        _raised = false;
        foreach (var room in _rooms.Where(r => r.Alive))
            Native.SetWindowPos(room.Window, new IntPtr(-2), 0, 0, 0, 0, Native.NoMove | Native.NoSize | Native.NoActivate | Native.Async);
    }

    private void OnForeground(IntPtr hwnd)
    {
        var root = Native.GetAncestor(hwnd, 3);   // 部屋が出したダイアログも、その部屋として数える
        Native.GetWindowThreadProcessId(root, out var pid);
        var room = _rooms.FirstOrDefault(r => r.Alive && (r.Window == root || r.Process!.Id == pid));
        Log.Write("foreground", new { who = hwnd == _handle ? "箱" : room?.Name ?? "他のアプリ" });
        if (room is null || !Visible(room)) return;
        _active = room;
        _focusedSlot = _split && _inSlot[1] == room ? 1 : 0;
        Order();
        BuildTabs();
    }

    /// <summary>帯を押し終えたら前面を部屋へ渡す。押している間に渡すと、Windows の「窓を動かす」処理が途中で壊れて
    /// 箱が動かない・前面に居座る（実測）。</summary>
    private async void GiveForegroundSoon()
    {
        if (_giving) return;
        _giving = true;
        while (_sizing || Native.GetAsyncKeyState(1) < 0) await Task.Delay(15);
        await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);   // 帯のボタンが押下を処理し終えてから（先に渡すと取り消される）
        _giving = false;
        Lower();
        if (Native.GetForegroundWindow() == _handle) GiveForeground();
        else Order();
        await Task.Delay(150);   // 出し入れ・重なりは部屋の側で済むので、落ち着いてからもう一度並べる
        if (!_raised && Native.GetForegroundWindow() is var front && _rooms.Any(r => r.Alive && r.Window == front)) Order();
    }

    private void GiveForeground()
    {
        if (WindowState == WindowState.Minimized) return;
        if ((_active ?? _inSlot[_focusedSlot] ?? _inSlot[0]) is not { Shown: true } room) return;
        _active = room;
        var ok = Native.SetForegroundWindow(room.Window);
        Order();
        Log.Write("give", new { room = room.Name, ok });
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr w, IntPtr l, ref bool handled)
    {
        switch (msg)
        {
            case Native.WmMouseActivate:
                Raise();   // 箱が前面になる前に上げておく（後からだと一瞬覆う）
                GiveForegroundSoon();
                break;
            case Native.WmActivate when !IsChild && (w.ToInt64() & 0xFFFF) != 0:
                Raise();
                GiveForegroundSoon();
                break;
            case Native.WmWindowPosChanged:
                Follow();
                break;
            case Native.WmEnterSizeMove:
                _sizing = true;
                _meter?.Begin();
                break;
            case Native.WmExitSizeMove:
                _sizing = false;
                _meter?.End(_fit, _poll);
                if (!IsChild) GiveForegroundSoon();
                break;
        }
        return IntPtr.Zero;
    }

    // ── 帯 ───────────────────────────────────────────

    private void BuildTabs()
    {
        _tabs.Children.Clear();
        foreach (var room in _rooms)
        {
            var button = BarButton(room.Name, () => Show(room, _split && _inSlot[1] == room ? 1 : _inSlot[0] == room ? 0 : _focusedSlot));
            button.FontWeight = room == _active ? FontWeights.Bold : FontWeights.Normal;
            button.Background = room == _active ? Brushes.SteelBlue : Visible(room) ? Brushes.DimGray : Brushes.Transparent;
            button.Opacity = room.Alive ? 1 : 0.5;
            _tabs.Children.Add(button);
        }
    }

    private static Button BarButton(string text, Action click)
    {
        var button = new Button { Content = text, Padding = new Thickness(12, 2, 12, 2), Margin = new Thickness(2, 5, 2, 5), Foreground = Brushes.White, Background = Brushes.Transparent, Focusable = false };
        WindowChrome.SetIsHitTestVisibleInChrome(button, true);
        button.Click += (_, _) => { Log.Write("bar", new { text }); click(); };
        return button;
    }
}
