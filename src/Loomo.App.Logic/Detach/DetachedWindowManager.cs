using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using sk0ya.Loomo.App.Views;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.App.Layout;
using sk0ya.Loomo.Core.Settings;

namespace sk0ya.Loomo.App.Detach;

/// <summary>
/// 切り離しウィンドウ（<see cref="IDetachedPaneWindow"/>、実体は DetachedPaneWindow）群の管理と、タブドラッグの調停。
/// 2種類のドラッグを扱う：①既存の切り離しタブをウィンドウ間で移動、②メインペインのタブを引き出して
/// 別ウィンドウ化（外部ドラッグ。実体化は<b>ドロップ時</b>まで遅延し、途中キャンセルで元タブを消さない）。
/// <see cref="ShellWindow"/> が所有し、終了時に <see cref="CloseAll"/> で全ウィンドウ・全項目を破棄する。
/// </summary>
internal sealed class DetachedWindowManager
{
    private readonly Window _owner;
    private readonly Func<DetachedWindowManager, IDetachedPaneWindow> _createWindow;
    private readonly List<IDetachedPaneWindow> _windows = new();
    private readonly Action _changed;
    private bool _suppressChanged;

    // ===== ドラッグの一時状態（同時ドラッグは1つ） =====
    private DetachedItem? _dragItem;            // 既存項目（detached 窓由来）
    private IDetachedPaneWindow? _dragSource;    // 既存項目の元窓
    private bool _dropConsumed;
    private bool _dragCancelled;

    // タブドラッグ中にカーソルが乗っている切り離しウィンドウ（＝離せばそこのタブになる先）。
    // タブ帯（34px）だけでなく窓のどこでも受けるので、位置はタイマーで追う——中身が WebView2 や
    // ターミナルだと WPF のドラッグイベントが届かないことがあり、イベント頼みだと窓によって
    // 受けたり受けなかったりする。
    private TabDragGhost? _dragGhost;
    private IDetachedPaneWindow? _dragHover;
    private DispatcherTimer? _dragHoverTimer;

    /// <summary>前へ出た順（先頭が直近）。差分など「いまある窓へ足す」行き先の決定に使う。</summary>
    private readonly List<IDetachedPaneWindow> _activationOrder = new();

    // タイトルバーを使ったウィンドウ単位のドラッグ。Windows の標準移動ループ中は
    // WPF の Drop が発生しないため、移動開始時の位置と終了時のカーソル位置で結合を判定する。
    private IDetachedPaneWindow? _windowDragSource;
    private IDetachedPaneWindow? _windowDragTarget;
    private Point _windowDragStart;

    /// <param name="createWindow">新しい切り離しウィンドウ（DetachedPaneWindow）を作る。窓はこのマネージャーへ知らせを返す。</param>
    /// <param name="placementFile">窓の置き場所を覚えるファイル。省けば <c>%APPDATA%/Loomo/detached-window.json</c>
    /// （テストは人の置き場所を書き換えないよう別のファイルを渡す）。</param>
    public DetachedWindowManager(Window owner, Func<DetachedWindowManager, IDetachedPaneWindow> createWindow, Action? changed = null,
        string? placementFile = null)
    {
        _owner = owner;
        _createWindow = createWindow;
        _changed = changed ?? (() => { });
        _placementStore = new(placementFile ?? System.IO.Path.Combine(
            LoomoDataPaths.Roaming, "detached-window.json"));
    }

    internal bool IsDragging => _dragItem is not null;

    /// <summary>全ウィンドウの切り離し項目（ホスト側から種類で絞って一括操作するため）。</summary>
    internal IEnumerable<DetachedItem> AllItems => _windows.SelectMany(w => w.Items);

    /// <summary>開いている切り離しウィンドウ（本体の OwnedWindows には載らない——Owner を付けないため）。</summary>
    internal IReadOnlyList<IDetachedPaneWindow> Windows => _windows;

    /// <summary>
    /// 切り離しの<b>唯一の入口</b>。<b>いま開いている切り離しウィンドウ</b>（直近に前へ出たもの）が
    /// あれば、そこへ<b>タブとして</b>足して前へ出す。1つも無ければ新しいフローティングウィンドウを開く。
    /// 種類ごとに窓を分けたりはしない——「いま開いている別ウィンドウ」がタブの行き先、という一本の
    /// 約束にする。同じ用途の物で窓が増え続けると画面が埋まるし、並べて見比べたくなったらタブを掴んで
    /// 外へ落とせば別窓にできる（切り離しウィンドウの既存の作法）ので、まとめるのを既定にしても
    /// 分ける自由は残る。
    /// <para><paramref name="activate"/> が false なら、窓は見える所（最前面）へ出すがキーボードの焦点は奪わない
    /// ——Claude が MCP で差分を置くとき（§43.6 D：人の手元から焦点を取らない）。</para>
    /// </summary>
    public void Detach(DetachedItem item, bool activate = true)
    {
        if (RecentWindow() is { } window)
        {
            window.AddItem(item);             // AddItem がそのままアクティブタブにする
            if (window.Window.WindowState == WindowState.Minimized)
                window.Window.WindowState = WindowState.Normal;
            BringForward(window, activate);
        }
        else
        {
            var win = NewWindow();
            // 閉じた別ウィンドウを開き直したら前回の位置・大きさで（外したモニタの上に残った位置は使わない）。
            var monitors = MonitorWorkAreas();
            if (_placementStore.Load(ShellWindowPlacementPolicy.MonitorKey(monitors)) is { } placement
                && ShellWindowPlacementPolicy.IsReachable(placement.Bounds, monitors))
                win.PlaceAtStartup(placement);
            win.AddItem(item);
            win.Window.ShowActivated = activate;
            if (!activate)
                win.HoldActivationUntilTouched();
            win.Window.Show();
            if (activate)
                win.Window.Activate();
        }
        NotifyChanged();
    }

    /// <summary>前へ出す。<paramref name="activate"/> が false なら最前面へ上げるだけ（アクティブにしない）。</summary>
    private static void BringForward(IDetachedPaneWindow window, bool activate)
    {
        if (activate)
        {
            try { window.Window.Activate(); }
            catch (InvalidOperationException) { /* 閉じかけの窓。前へ出すのは諦める。 */ }
            return;
        }
        if (!window.Window.IsActive)
            window.HoldActivationUntilTouched();
        var handle = new System.Windows.Interop.WindowInteropHelper(window.Window).Handle;
        if (handle != IntPtr.Zero)
            SetWindowPos(handle, IntPtr.Zero /* HWND_TOP */, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010 /* NOSIZE|NOMOVE|NOACTIVATE */);
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr insertAfter, int x, int y, int cx, int cy, uint flags);

    /// <summary>
    /// <paramref name="previous"/> がまだどこかの窓に居れば、その窓で <paramref name="item"/> に差し替えて前へ出す
    /// （同じ用途のタブを1枚に保つため）。居なければ <see cref="Detach"/> と同じ。新しいタブを先に足してから
    /// 古いタブを外す——逆にすると、それが窓の最後の1枚だったとき窓ごと閉じて位置が失われる。
    /// </summary>
    public void Replace(DetachedItem? previous, DetachedItem item, bool activate = true)
    {
        if (previous is null || _windows.FirstOrDefault(w => w.Contains(previous)) is not { } window)
        {
            Detach(item, activate);
            return;
        }
        window.AddItem(item);
        window.RemoveItem(previous, dispose: true);
        if (window.Window.WindowState == WindowState.Minimized)
            window.Window.WindowState = WindowState.Normal;
        BringForward(window, activate);
        NotifyChanged();
    }

    /// <summary>直近に前へ出た窓（一度も Activated が来ていなければ最後に作った窓）。まだ出ていない（Show 前・
    /// 閉じた後の）窓は選ばない——前へ出せない（2026-12-07 に BringForward が例外を出した）。</summary>
    private IDetachedPaneWindow? RecentWindow()
        => _activationOrder.FirstOrDefault(w => _windows.Contains(w) && w.Window.IsVisible)
           ?? _windows.LastOrDefault(w => w.Window.IsVisible);

    private void NoteActivated(IDetachedPaneWindow window)
    {
        _activationOrder.Remove(window);
        _activationOrder.Insert(0, window);
    }

    /// <summary>別ウィンドウの置き場所。モニタの組み合わせごとに覚える（ワークスペースごとではない）。</summary>
    private readonly ShellWindowPlacementStore _placementStore;

    /// <summary>窓が閉じるときに置き場所を書く（最後に閉じた窓の位置が次の新しい窓の位置になる）。</summary>
    internal void RememberPlacement(IDetachedPaneWindow window)
    {
        if (window.CapturePlacement() is { } placement)
            _placementStore.Save(placement, ShellWindowPlacementPolicy.MonitorKey(MonitorWorkAreas()));
    }

    private static List<ScreenRect> MonitorWorkAreas()
    {
        var works = new List<ScreenRect>();
        WindowNative.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr hMon, IntPtr _, ref WindowNative.NativeRect _, IntPtr _) =>
        {
            var info = new WindowNative.MonitorInfo { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<WindowNative.MonitorInfo>() };
            if (WindowNative.GetMonitorInfo(hMon, ref info))
                works.Add(new ScreenRect(info.rcWork.Left, info.rcWork.Top, info.rcWork.Right, info.rcWork.Bottom));
            return true;
        }, IntPtr.Zero);
        return works;
    }

    private IDetachedPaneWindow NewWindow(double? left = null, double? top = null)
    {
        // Owner は付けない。付けると本体より常に手前に居座り、本体へ渡した操作（差分の札から「Git 一覧で表示」
        // など）の行き先が窓の下に隠れて、押しても何も起きないように見えた。普通の窓どうしとして重なり順を
        // 譲り合い、手前に置き続けたいときはタイトルバーのピン（Topmost・§24.36）を使う。本体を閉じたときは
        // ShellWindow.OnClosed の CloseAll が一緒に閉じる（Owner による巻き添えには頼らない）。
        var win = _createWindow(this);
        win.Window.Activated += (_, _) => NoteActivated(win);
        if (left is { } l && top is { } t)
        {
            win.Window.WindowStartupLocation = WindowStartupLocation.Manual;
            win.Window.Left = l;
            win.Window.Top = t;
        }
        _windows.Add(win);
        return win;
    }

    /// <summary>ウィンドウが閉じられたら管理から外す（窓の Closed から呼ばれる）。</summary>
    internal void OnWindowClosed(IDetachedPaneWindow window)
    {
        _windows.Remove(window);
        _activationOrder.Remove(window);
        NotifyChanged();
    }

    internal void NotifyChanged()
    {
        if (!_suppressChanged) _changed();
    }

    /// <summary>切り離しウィンドウそのもののタイトルバー移動を開始する。</summary>
    internal void BeginWindowDrag(IDetachedPaneWindow source)
    {
        ClearWindowDragFeedback();
        _windowDragSource = source;
        _windowDragStart = new Point(source.Window.Left, source.Window.Top);
    }

    /// <summary>タイトルバー移動中のカーソル位置に応じて、結合可能な窓の案内を更新する。</summary>
    internal void UpdateWindowDragTarget(IDetachedPaneWindow source)
    {
        if (!ReferenceEquals(_windowDragSource, source))
            return;

        if (!HasMoved(source) || !WindowNative.GetCursorPos(out var cursor))
        {
            ClearWindowDragFeedback();
            return;
        }

        var target = FindWindowAt(cursor, source);
        if (ReferenceEquals(target, _windowDragTarget))
            return;

        _windowDragTarget?.SetMergeTarget(false);
        _windowDragTarget = target;
        _windowDragTarget?.SetMergeTarget(true);
        source.SetMergeSourceHint(target is not null);
    }

    /// <summary>
    /// タイトルバー移動が終わったとき、カーソルが別の切り離しウィンドウ上にあれば結合する。
    /// 標準の <c>WM_NCLBUTTONDOWN/HTCAPTION</c> 移動はアプリ内の DragDrop にならないため、
    /// ドロップイベントではなくここで後処理する。
    /// </summary>
    internal void EndWindowDrag(IDetachedPaneWindow source)
    {
        if (!ReferenceEquals(_windowDragSource, source))
            return;

        try
        {
            // クリックだけでは結合しない。タイトルバー上で別窓が背後に重なっている場合でも、
            // クリックしただけで窓が消えるのは避ける。
            if (!HasMoved(source) || !WindowNative.GetCursorPos(out var cursor))
                return;

            UpdateWindowDragTarget(source);
            var target = _windowDragTarget ?? FindWindowAt(cursor, source);
            if (target is not null)
                MergeWindows(source, target);
        }
        finally
        {
            ClearWindowDragFeedback();
            _windowDragSource = null;
        }
    }

    private void ClearWindowDragFeedback()
    {
        _windowDragTarget?.SetMergeTarget(false);
        _windowDragTarget = null;
        _windowDragSource?.SetMergeSourceHint(false);
    }

    private bool HasMoved(IDetachedPaneWindow source)
        => Math.Abs(source.Window.Left - _windowDragStart.X) > 2
           || Math.Abs(source.Window.Top - _windowDragStart.Y) > 2;

    private IDetachedPaneWindow? FindWindowAt(WindowNative.NativePoint point, IDetachedPaneWindow? source)
    {
        var candidates = new Dictionary<IntPtr, IDetachedPaneWindow>();
        foreach (var window in _windows)
        {
            if (ReferenceEquals(window, source)
                || !window.Window.IsVisible
                || window.Window.WindowState == WindowState.Minimized)
                continue;

            var hwnd = new WindowInteropHelper(window.Window).Handle;
            if (hwnd == IntPtr.Zero || !WindowNative.GetWindowRect(hwnd, out var bounds))
                continue;

            if (point.X >= bounds.Left && point.X < bounds.Right
                && point.Y >= bounds.Top && point.Y < bounds.Bottom)
                candidates[hwnd] = window;
        }

        if (candidates.Count == 0)
            return null;

        // _windows は生成順であり、Activate 後の見た目の前後関係を表さない。
        // デスクトップのトップレベル HWND を実際の Z 順（先頭が最前面）で走査し、
        // 重なった候補のうち画面上で最前面にある窓を結合先にする。
        var seen = new HashSet<IntPtr>();
        for (var hwnd = WindowNative.GetTopWindow(IntPtr.Zero);
             hwnd != IntPtr.Zero && seen.Add(hwnd);
             hwnd = WindowNative.GetWindow(hwnd, WindowNative.GwHwndNext))
        {
            if (candidates.TryGetValue(hwnd, out var target))
                return target;
        }

        // 列挙に失敗した場合も、当たり判定自体は捨てず最初の候補へ戻す。
        return candidates.Values.First();
    }

    /// <summary>ウィンドウ単位のドラッグで、元窓の全タブを相手窓へ移す。</summary>
    private void MergeWindows(IDetachedPaneWindow source, IDetachedPaneWindow target)
    {
        if (ReferenceEquals(source, target))
            return;

        var items = source.Items.ToList();
        if (items.Count == 0)
            return;
        var active = items.FirstOrDefault(item => item.IsActive);

        _suppressChanged = true;
        try
        {
            // RemoveItem は最後の項目を外した時点で元窓を閉じる。コンテンツは破棄せず、
            // target.AddItem が同じ実体を新しい ContentHost へ再ペアレントする。
            foreach (var item in items)
            {
                source.RemoveItem(item, dispose: false);
                target.AddItem(item);
            }

            if (active is not null && target.Contains(active))
                target.SetActive(active);
            target.Window.Activate();
        }
        finally
        {
            _suppressChanged = false;
        }

        NotifyChanged();
    }

    public List<DetachedWindowSnapshot> Capture(Func<DetachedItem, DetachedItemSnapshot?> captureItem)
        => _windows.Where(w => w.Window.IsLoaded).Select(w => w.Capture(captureItem)).ToList();

    public void Restore(IEnumerable<DetachedWindowSnapshot> snapshots, Func<DetachedItemSnapshot, DetachedItem?> createItem)
    {
        _suppressChanged = true;
        try
        {
            CloseAll();
            foreach (var snapshot in snapshots)
            {
                var items = new List<DetachedItem>();
                foreach (var saved in snapshot.Items)
                {
                    if (createItem(saved) is not { } item)
                        continue;
                    if (saved.Id != Guid.Empty)
                        item.Id = saved.Id;
                    items.Add(item);
                }
                if (items.Count == 0) continue;
                var win = NewWindow(snapshot.Left, snapshot.Top);
                win.Window.Width = Math.Max(win.Window.MinWidth, snapshot.Width);
                win.Window.Height = Math.Max(win.Window.MinHeight, snapshot.Height);
                foreach (var item in items) win.AddItem(item);
                // 映すタブと並びは窓を出す前に決める。出した後だと、ターミナルが隠れたまま仮の大きさでシェルへ繋がり、
                // 直後の大きさの変更で画面が空になる。
                win.RestoreActiveIndex(snapshot.ActiveItemIndex);
                win.RestoreTiles(snapshot.TileLayout);
                win.Window.Show();
                if (snapshot.IsMaximized) win.Window.WindowState = WindowState.Maximized;
                if (snapshot.IsTopmost) win.SetTopmost(true);
            }
        }
        finally { _suppressChanged = false; }
    }

    // ===== ドラッグ調停 =====

    /// <summary>既存の切り離しタブをウィンドウ間で移動するドラッグの開始。</summary>
    internal void BeginDrag(DetachedItem item, IDetachedPaneWindow source, TabDragGhost? ghost = null)
    {
        _dragItem = item;
        _dragSource = source;
        _dropConsumed = false;
        _dragCancelled = false;
        StartHoverTracking(ghost);
    }

    /// <summary>いま運んでいるのが「メインへ戻せるタブ」ならその戻し方（メイン窓のペインヘッダーが受けるかの判定に使う）。</summary>
    internal DetachReturn? DraggingReturn => _dragItem?.Return;

    /// <summary>運んでいるタブをメイン窓のペインへ戻す（受け口の判定はメイン窓側）。
    /// 窓から外してから <see cref="DetachReturn.Apply"/> を呼ぶ——コントロールは親を1つしか持てないので、
    /// 先にメインへ載せると切り離し窓の後片付けが<b>載せ替えた先から</b>外してしまう。</summary>
    internal void ReturnDraggedToMain()
    {
        if (_dragCancelled || _dragItem is not { Return: not null } item || _dragSource is not { } source)
            return;
        _dropConsumed = true;
        ReturnToMain(source, item);
    }

    /// <summary>タブをメイン窓へ戻す（タブの右クリック・ペインのヘッダーへのドロップ）。</summary>
    internal void ReturnToMain(IDetachedPaneWindow source, DetachedItem item)
    {
        if (item.Return is not { } ret || !source.Contains(item))
            return;
        source.RemoveItem(item, dispose: false);   // 実体はメインで生き続ける（Apply が要否を決める）
        ret.Apply();
        if (_owner.WindowState == WindowState.Minimized)
            _owner.WindowState = WindowState.Normal;
        _owner.Activate();   // 戻した先を見せる（切り離し窓が前面のままだと戻り先が見えない）
    }

    /// <summary>その項目の窓を前へ出し、タブを選ぶ。もう窓に居なければ false。</summary>
    internal bool Reveal(DetachedItem item)
    {
        if (WindowOf(item) is not { } window)
            return false;
        window.SetActive(item);
        if (window.Window.WindowState == WindowState.Minimized)
            window.Window.WindowState = WindowState.Normal;
        BringForward(window, activate: true);
        return true;
    }

    internal IDetachedPaneWindow? WindowOf(DetachedItem item) => _windows.FirstOrDefault(w => w.Contains(item));

    /// <summary>いま運んでいるタブの出どころがこの窓か（自分の窓の中身の上で離したときは受けない
    /// ＝従来どおり新しい窓へ分かれる）。</summary>
    internal bool IsDragSource(IDetachedPaneWindow window) => ReferenceEquals(_dragSource, window);

    // ===== 「窓のどこへ落としても受ける」ための追従 =====

    /// <summary>ドラッグ中、カーソルの下の切り離しウィンドウを追い続ける（結合先の案内も更新する）。</summary>
    private void StartHoverTracking(TabDragGhost? ghost)
    {
        _dragGhost = ghost;
        _dragHover = null;
        _dragHoverTimer ??= new DispatcherTimer(
            TimeSpan.FromMilliseconds(50), DispatcherPriority.Normal,
            (_, _) => UpdateDragHover(), _owner.Dispatcher);
        _dragHoverTimer.Start();
        UpdateDragHover();
    }

    private void UpdateDragHover()
    {
        var target = !IsDragging || _dragCancelled ? null : WindowUnderCursor();
        if (!ReferenceEquals(target, _dragHover))
        {
            _dragHover?.SetMergeTarget(false);
            _dragHover = target;
            _dragHover?.SetMergeTarget(true);
        }
        _dragGhost?.SetOverMergeTarget(target is not null);
    }

    /// <summary>
    /// カーソルの<b>直下に実際に見えている</b>切り離しウィンドウ（無ければ null）。窓単位のドラッグが使う
    /// <see cref="FindWindowAt"/> と違い、矩形に入っているだけの窓は採らない——タブのドラッグでは
    /// 「見えている窓へ落とす」が約束なので、手前の窓（他アプリの窓・引き出し元の窓自身）に隠れた窓へ
    /// 吸い込まれてはいけない。<c>WindowFromPoint</c> はカーソル直下の窓を Z 順で返し、素通し指定
    /// （<c>WS_EX_TRANSPARENT</c>）のタブ片は無視する。
    /// </summary>
    private IDetachedPaneWindow? WindowUnderCursor()
    {
        if (!WindowNative.GetCursorPos(out var cursor))
            return null;
        var hwnd = WindowNative.WindowFromPoint(cursor);
        if (hwnd == IntPtr.Zero)
            return null;
        var root = WindowNative.GetAncestor(hwnd, WindowNative.GaRoot);   // 子コントロールからトップレベルへ
        if (root == IntPtr.Zero)
            root = hwnd;
        foreach (var window in _windows)
        {
            if (ReferenceEquals(window, _dragSource)   // 引き出し元の上で離したら分離（結合ではない）
                || !window.Window.IsVisible
                || window.Window.WindowState == WindowState.Minimized)
                continue;
            if (new WindowInteropHelper(window.Window).Handle == root)
                return window;
        }
        return null;
    }

    private void StopHoverTracking()
    {
        _dragHoverTimer?.Stop();
        _dragHover?.SetMergeTarget(false);
        _dragHover = null;
        _dragGhost = null;
    }

    /// <summary>Esc 等でドラッグがキャンセルされた（元タブを消さない／新窓も作らない）。</summary>
    internal void CancelDrag() => _dragCancelled = true;

    /// <summary>いずれかのウィンドウのタブストリップへドロップされた：その項目を移送／実体化する。</summary>
    internal void DropOnto(IDetachedPaneWindow target)
    {
        if (_dragCancelled)
            return;

        if (_dragItem is not { } item || _dragSource is null)
            return;
        _dropConsumed = true;
        if (ReferenceEquals(_dragSource, target))
            return; // 同一ウィンドウ内ドロップは何もしない（帯の中の並べ替えは
                    // DetachedPaneWindow.TabDrag の自前追従が済ませている）

        _dragSource.RemoveItem(item, dispose: false);
        target.AddItem(item);
        target.Window.Activate();
    }

    /// <summary>DoDragDrop 完了後の後処理：ドロップ先が無ければ新窓へ分離する。</summary>
    internal void EndDrag(DragDropEffects result)
    {
        if (_dropConsumed || _dragCancelled)
            return;

        // 離した瞬間の位置で結合先を取り直す（タイマーの最後の値は最大 50ms 古い）。
        // ドロップイベントに頼らないのがここの肝——切り離し窓の中身が WebView2 やターミナルだと
        // WPF のドラッグイベントが届かないことがあり、窓の上で離したのに新しい窓が増えてしまう。
        // ただし<b>誰かが受け取った（result != None）ドラッグは横取りしない</b>——この救済は
        // 「どこも受けなかった」ときのためのもので、受け手が居るなら二重に処理することになる。
        UpdateDragHover();
        var hover = result == DragDropEffects.None ? _dragHover : null;

        if (_dragItem is not { } item || _dragSource is not { } src)
            return;

        // 別の切り離し窓の上で離した：その窓のタブにする（帯の上でなくてもよい）。
        if (hover is not null && !ReferenceEquals(hover, src))
        {
            src.RemoveItem(item, dispose: false);
            hover.AddItem(item);
            hover.Window.Activate();
            return;
        }

        // 既存タブの窓間ドラッグ：どのストリップにも受け取られなかった（ウィンドウ外）なら新窓へ分離。
        if (result != DragDropEffects.None || src.ItemCount <= 1)
            return;

        src.RemoveItem(item, dispose: false);
        SpawnAtCursor(item);
    }

    internal void ClearDrag()
    {
        StopHoverTracking();
        _dragItem = null;
        _dragSource = null;
        _dropConsumed = false;
        _dragCancelled = false;
    }

    private void SpawnAtCursor(DetachedItem item)
    {
        var (left, top) = CursorPositionDiu();
        var win = NewWindow(left - 40, top - 10);
        win.AddItem(item);
        win.Window.Show();
        win.Window.Activate();
    }

    /// <summary>アプリ終了・ワークスペースの切り替え：全フローティングウィンドウを閉じ、全項目を手放す（<see cref="DetachedItem.Release"/>）。</summary>
    public void CloseAll()
    {
        StopHoverTracking();
        ClearWindowDragFeedback();
        _windowDragSource = null;
        _suppressChanged = true;
        foreach (var win in _windows.ToList())
            win.CloseAndDisposeItems();
        _windows.Clear();
        _suppressChanged = false;
    }

    // ===== カーソル位置ユーティリティ =====

    /// <summary>スクリーン座標のカーソル位置を DIU（WPF 論理座標）へ変換して返す（新窓の配置用）。</summary>
    private (double Left, double Top) CursorPositionDiu()
    {
        if (!WindowNative.GetCursorPos(out var p))
            return (200, 200);
        var dpi = VisualTreeHelper.GetDpi(_owner);
        return (p.X / dpi.DpiScaleX, p.Y / dpi.DpiScaleY);
    }

}
