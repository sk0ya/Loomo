using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Threading;
using sk0ya.Loomo.App.Detach;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.App.Layout;

namespace sk0ya.Loomo.App.Views;

/// <summary>
/// 切り離した項目（<see cref="DetachedItem"/>）をタブとして表示するフローティングウィンドウ。
/// 中身は <see cref="PaneSplitView"/> が <c>ContentHost</c> に載せる——ふだんはアクティブな 1 枚、タイル表示
/// （§24.132・<c>DetachedPaneWindow.Tile.cs</c>）では並べたタブ。ほかは退避する。タブはウィンドウ間をドラッグ&ドロップで移動でき、ウィンドウ外へ
/// 落とすと新しいウィンドウへ分離する（調停は <see cref="DetachedWindowManager"/>）。
/// </summary>
public partial class DetachedPaneWindow : Window, IDetachedPaneWindow
{
    /// <summary>ウィンドウ間タブドラッグのデータ形式（ペイロード本体は <see cref="DetachedWindowManager"/> が保持）。</summary>
    internal const string DetachDragFormat = "Loomo.DetachedTab";

    private readonly DetachedWindowManager _manager;
    private readonly ObservableCollection<DetachedItem> _items = new();

    internal DetachedPaneWindow(DetachedWindowManager manager)
    {
        _manager = manager;
        InitializeComponent();
        ContentHost.Margin = TabTileHost.Margin = ContentInsetForResizeBorder(WindowChrome.GetWindowChrome(this));
        _views = CreateViews();
        SetResourceReference(FrameActiveBrushProperty, "Accent");
        SetResourceReference(FrameInactiveBrushProperty, "Border");
        Activated += (_, _) => ApplyFrameColor();
        Deactivated += (_, _) => ApplyFrameColor();
        TabStripItems.ItemsSource = _items;
        TabOverflowList.ItemsSource = _items;
        Closed += OnWindowClosed;
        StateChanged += (_, _) => UpdateMaxRestoreGlyph();
        LocationChanged += (_, _) => {
            _manager.UpdateWindowDragTarget(this);
            _manager.NotifyChanged();
        };
        SizeChanged += (_, _) => _manager.NotifyChanged();
        StateChanged += (_, _) => _manager.NotifyChanged();
        LocationChanged += (_, _) => RememberNormalBounds();
        SizeChanged += (_, _) => RememberNormalBounds();

        // アイコンはコード側で assembly 修飾の pack URI から設定する（App 実行時のみ解決可。テスト等の
        // Application 無し環境では例外になるため握りつぶす）。
        try
        {
            Icon = System.Windows.Media.Imaging.BitmapFrame.Create(
                new Uri("pack://application:,,,/sk0ya.Loomo.Room;component/Assets/Loomo.ico"));
        }
        catch { /* アイコン無しで続行 */ }
    }

    /// <summary>
    /// 中身をリサイズ枠の内側へ寄せる余白（上はタイトルバーが受けるので 0）。枠の上の押下は非クライアント
    /// （サイズ変更）として扱われ WPF へ届かないため、縁まで中身を敷くと縁のスクロールバーが掴めなくなる。
    /// 値は XAML の <c>ResizeBorderThickness</c> から取る（片方だけ変えてずれないように）。
    /// </summary>
    internal static Thickness ContentInsetForResizeBorder(WindowChrome? chrome)
        => chrome is null
            ? new Thickness(0)
            : new Thickness(chrome.ResizeBorderThickness.Left, 0,
                chrome.ResizeBorderThickness.Right, chrome.ResizeBorderThickness.Bottom);

    // ===== キャプションボタン（WindowChrome） =====

    private void OnMinimize(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void OnMaxRestore(object sender, RoutedEventArgs e)
        => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void OnCloseWindow(object sender, RoutedEventArgs e) => Close();

    private void OnToggleTopmost(object sender, RoutedEventArgs e)
    {
        SetTopmost(!Topmost);
        _manager.NotifyChanged();   // スナップショットに乗る（ワークスペースの復元で戻す）
    }

    /// <summary>常に手前（§24.36）の切り替えと、ボタンの見た目（オンはアクセント色）。</summary>
    internal void SetTopmost(bool topmost)
    {
        Topmost = topmost;
        TopmostGlyph.Foreground = (Brush)(TryFindResource(topmost ? "Accent" : "FgDim") ?? Brushes.Gray);
        TopmostButton.ToolTip = topmost ? "常に手前に表示を解除" : "常に手前に表示";
    }

    /// <summary>最大化ボタンのアイコンとツールチップを状態に合わせる（本体の <c>UpdateMaximizeGlyph</c> と同じ見せ方）。</summary>
    private void UpdateMaxRestoreGlyph()
    {
        var maximized = WindowState == WindowState.Maximized;
        MaxRestoreIcon.Data = maximized ? CaptionGlyphs.Restore : CaptionGlyphs.Maximize;
        MaxRestoreButton.ToolTip = maximized ? "元に戻す" : "最大化";
    }

    /// <summary>タイトルバーの空き領域ドラッグでウィンドウ移動（ダブルクリックで最大化トグル）。タブ・ボタン上は無視。</summary>
    private void OnCaptionMouseDown(object sender, MouseButtonEventArgs e)
    {
        // タブ一覧のポップアップは別 HWND だが、押下は論理的な親である TitleBar まで浮いてくる。
        // 行ボタンの外側（枠や 4px の余白）を押しただけでウィンドウが動き出さないよう、帯そのものの
        // 上で押されたときだけ受ける。
        if (!IsWithinTitleBar(e.OriginalSource))
            return;
        if (ResolveItem(e.OriginalSource) is not null || IsWithinButton(e.OriginalSource))
            return;
        if (e.ClickCount == 2)
        {
            OnMaxRestore(sender, e);
            return;
        }
        if (WindowState == WindowState.Maximized)
            RestoreForCaptionDrag(e);
        var hwnd = new WindowInteropHelper(this).Handle;
        ReleaseCapture();
        _manager.BeginWindowDrag(this);
        try
        {
            SendMessage(hwnd, WM_NCLBUTTONDOWN, (IntPtr)HTCAPTION, IntPtr.Zero);
        }
        finally
        {
            // 標準のタイトルバー移動は WPF の Drop を通らないため、戻ってきた時点で
            // 別の切り離し窓上に着地していれば、管理側で全タブを結合する。
            _manager.EndWindowDrag(this);
        }
    }

    /// <summary>
    /// 最大化中のタイトルバーを掴んだ位置の下へ復元する。カスタムタイトルバーは非クライアント領域の
    /// 標準処理を通らないため、Windows が通常行う restore-on-drag をここで補う。
    /// </summary>
    private void RestoreForCaptionDrag(MouseButtonEventArgs e)
    {
        var cursor = PointToScreen(e.GetPosition(this));
        if (PresentationSource.FromVisual(this)?.CompositionTarget is { } target)
            cursor = target.TransformFromDevice.Transform(cursor);

        var restoredBounds = RestoreBounds;
        var captionPoint = e.GetPosition(this);
        var maximizedWidth = Math.Max(ActualWidth, 1);

        WindowState = WindowState.Normal;
        var position = CalculateRestoredTopLeft(cursor, captionPoint, maximizedWidth, restoredBounds);
        Left = position.X;
        Top = position.Y;
    }

    internal static Point CalculateRestoredTopLeft(
        Point cursor, Point captionPoint, double maximizedWidth, Rect restoredBounds)
    {
        var horizontalRatio = Math.Clamp(captionPoint.X / Math.Max(maximizedWidth, 1), 0, 1);
        return new Point(
            cursor.X - restoredBounds.Width * horizontalRatio,
            cursor.Y - captionPoint.Y);
    }

    /// <summary>押された要素が帯そのもの（＝この窓の視覚ツリー）の中か。ポップアップの中身は別の
    /// 視覚ツリー（PopupRoot）に居るので、ここで弾かれる。</summary>
    private bool IsWithinTitleBar(object source)
    {
        for (var d = source as DependencyObject; d is not null; d = VisualTreeHelper.GetParent(d))
            if (ReferenceEquals(d, TitleBar))
                return true;
        return false;
    }

    private static bool IsWithinButton(object source)
    {
        for (var d = source as DependencyObject; d is not null; d = VisualTreeHelper.GetParent(d))
            if (d is ButtonBase)
                return true;
        return false;
    }

    /// <summary>WPF は WM_MOUSEHWHEEL を routed event にしないので、本体ウィンドウと同じくフックで拾う
    /// （切り離したブラウザ・エディタでもチルトホイールの横スクロールを効かせる）。</summary>
    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        if (PresentationSource.FromVisual(this) is HwndSource source)
            source.AddHook(WndProc);
        MaximizedWorkArea.Attach(this);   // 最大化でタスクバーの上まで覆わない
        LiveResizeFocusPark.Attach(this); // 縁を引きずる間はテキスト欄のキャレット点滅を止める（上辺・左辺のチカチカ）
        ApplyFrameColor();
        ApplyStartupPlacement();
    }

    // ===== 閉じて開き直したときの置き場所（%APPDATA%/Loomo/detached-window.json・アプリ全体で 1 つ） =====

    /// <summary>「元に戻す」で戻る通常時の矩形（物理ピクセル）。最大化・最小化の間は更新しない。</summary>
    private WindowNative.NativeRect? _normalBounds;
    private ShellWindowPlacement? _startupPlacement;
    /// <summary>最大化で覚えていたのに元の大きさで開いたときの矩形。人が動かさずに閉じたら「最大化」のまま保存する。</summary>
    private WindowNative.NativeRect? _unappliedMaximize;

    /// <summary>Show の前に呼ぶ。HWND ができたところで物理ピクセルのまま置く（DPI の違うモニタでも大きさを保つ）。</summary>
    internal void PlaceAtStartup(ShellWindowPlacement placement)
    {
        _startupPlacement = placement;
        WindowStartupLocation = WindowStartupLocation.Manual;
    }

    private void ApplyStartupPlacement()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (_startupPlacement is { } p && hwnd != IntPtr.Zero)
        {
            var b = p.Bounds;
            // DPI の違うモニタへ移すと 1 回目は WM_DPICHANGED で拡縮されるので、同じモニタの上でもう 1 回置き直す。
            for (var i = 0; i < 2; i++)
                WindowNative.SetWindowPos(hwnd, IntPtr.Zero, b.Left, b.Top, b.Right - b.Left, b.Bottom - b.Top,
                    0x0004 | 0x0010 /* NOZORDER|NOACTIVATE */);
            _normalBounds = new WindowNative.NativeRect { Left = b.Left, Top = b.Top, Right = b.Right, Bottom = b.Bottom };
            // 焦点を奪わずに出す窓（ShowActivated=false：Claude が差分を置くとき）は最大化できない——WPF の Show が例外で断る。
            // 元の大きさで開き、「最大化」だったことは閉じるときまで覚えておく（CapturePlacement）。
            if (p.Shape == ShellWindowShape.Maximized)
            {
                if (ShowActivated) WindowState = WindowState.Maximized;
                else _unappliedMaximize = _normalBounds;
            }
        }
        else
        {
            RememberNormalBounds();
        }
        _startupPlacement = null;
    }

    private void RememberNormalBounds()
    {
        if (WindowState != WindowState.Normal) return;
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero && WindowNative.GetWindowRect(hwnd, out var r) && r.Right > r.Left && r.Bottom > r.Top)
            _normalBounds = r;
    }

    /// <summary>閉じる直前の置き場所。一度も通常の矩形を掴めていなければ null（前回の保存を残す）。</summary>
    internal ShellWindowPlacement? CapturePlacement()
        => _normalBounds is { } b
            ? new ShellWindowPlacement(new ScreenRect(b.Left, b.Top, b.Right, b.Bottom),
                WindowState == WindowState.Maximized || Equals(_unappliedMaximize, _normalBounds)
                    ? ShellWindowShape.Maximized : ShellWindowShape.Normal)
            : null;

    // ===== 本体の上に重ねたときの境界（縁の色） =====
    // 自前のタイトルバーで本体と同じ色なので、重なると境目が消える。DWM の影と縁（GlassFrameThickness）を戻したうえで、
    // Win11 では縁をテーマの色に塗る：前面のときは Accent・裏のときは Border。Win10 では属性が無視され、影だけが付く。

    private static readonly DependencyProperty FrameActiveBrushProperty = DependencyProperty.Register(
        nameof(FrameActiveBrushProperty), typeof(Brush), typeof(DetachedPaneWindow),
        new PropertyMetadata(null, (d, _) => ((DetachedPaneWindow)d).ApplyFrameColor()));

    private static readonly DependencyProperty FrameInactiveBrushProperty = DependencyProperty.Register(
        nameof(FrameInactiveBrushProperty), typeof(Brush), typeof(DetachedPaneWindow),
        new PropertyMetadata(null, (d, _) => ((DetachedPaneWindow)d).ApplyFrameColor()));

    private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    private const int DWMWA_BORDER_COLOR = 34;
    private const int DWMWCP_ROUND = 2;

    private void ApplyFrameColor()
    {
        var handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero) return;
        var corner = DWMWCP_ROUND;
        DwmSetWindowAttribute(handle, DWMWA_WINDOW_CORNER_PREFERENCE, ref corner, sizeof(int));
        var brush = (IsActive ? GetValue(FrameActiveBrushProperty) : GetValue(FrameInactiveBrushProperty)) as SolidColorBrush;
        if (brush is null) return;
        var c = brush.Color;
        var colorref = c.R | (c.G << 8) | (c.B << 16);   // COLORREF = 0x00BBGGRR
        DwmSetWindowAttribute(handle, DWMWA_BORDER_COLOR, ref colorref, sizeof(int));
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        // 人が窓を押した：アクティブにしない印を外してから、ふつうに押されたとおりに扱う（既定の処理でアクティブになる）。
        if (msg == WM_MOUSEACTIVATE && _holdingActivation)
            ReleaseActivationHold();
        if (msg == WM_MOVE)
            _manager.UpdateWindowDragTarget(this);
        if (msg == HorizontalWheelScroll.WM_MOUSEHWHEEL && HorizontalWheelScroll.Handle(wParam))
        {
            handled = true;
            return new IntPtr(1);
        }
        return IntPtr.Zero;
    }

    // ===== 人が触るまでアクティブにしない（Claude が MCP で差分を置くとき・§43.6 D） =====

    private bool _holdingActivation;
    private const int WM_MOUSEACTIVATE = 0x0021;
    private const int GWL_EXSTYLE = -20;
    private const long WS_EX_NOACTIVATE = 0x08000000L;

    /// <summary>
    /// 人がこの窓を押す（またはタスクの切り替えでアクティブにする）までアクティブにならないようにする。
    /// 中の部品（差分のエディタなど）が読み込みのあとに自分で焦点を取ると、Win32 の SetFocus が窓ごとアクティブにして
    /// 人の手元（Claude と話しているターミナル）から焦点を奪う——WS_EX_NOACTIVATE を付けている間はそれが起きない。
    /// </summary>
    internal void HoldActivationUntilTouched()
    {
        var handle = new WindowInteropHelper(this).EnsureHandle();
        SetWindowLongPtr(handle, GWL_EXSTYLE, new IntPtr(GetWindowLongPtr(handle, GWL_EXSTYLE).ToInt64() | WS_EX_NOACTIVATE));
        _holdingActivation = true;
        Activated -= OnActivatedReleaseHold;
        Activated += OnActivatedReleaseHold;
        // 窓がアクティブにならなくても、WPF のキーボードの焦点は中の部品へ移せてしまい、そうなると人の打つ文字が
        // どこにも届かない（2026-11-28 実測）。止めている間は、中の部品が焦点を取ること自体を打ち消す。
        PreviewGotKeyboardFocus -= OnPreviewGotKeyboardFocusWhileHeld;
        PreviewGotKeyboardFocus += OnPreviewGotKeyboardFocusWhileHeld;
    }

    private void OnPreviewGotKeyboardFocusWhileHeld(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (_holdingActivation)
            e.Handled = true;
    }

    private void OnActivatedReleaseHold(object? sender, EventArgs e) => ReleaseActivationHold();

    private void ReleaseActivationHold()
    {
        if (!_holdingActivation) return;
        _holdingActivation = false;
        Activated -= OnActivatedReleaseHold;
        PreviewGotKeyboardFocus -= OnPreviewGotKeyboardFocusWhileHeld;
        var handle = new WindowInteropHelper(this).Handle;
        if (handle != IntPtr.Zero)
            SetWindowLongPtr(handle, GWL_EXSTYLE, new IntPtr(GetWindowLongPtr(handle, GWL_EXSTYLE).ToInt64() & ~WS_EX_NOACTIVATE));
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int index, IntPtr value);

    private const int WM_NCLBUTTONDOWN = 0x00A1;
    private const int HTCAPTION = 0x0002;
    private const int WM_MOVE = 0x0003;

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ReleaseCapture();

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

    internal int ItemCount => _items.Count;
    internal bool Contains(DetachedItem item) => _items.Contains(item);

    /// <summary>別窓を重ねたときの結合先案内を表示する。</summary>
    internal void SetMergeTarget(bool enabled)
        => MergeTargetFrame.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>ドラッグ元に「離すと結合」を表示する。</summary>
    internal void SetMergeSourceHint(bool enabled)
        => MergeSourceHint.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>このウィンドウが抱える項目（ホスト側からの一括操作用。順序は表示順）。</summary>
    internal IEnumerable<DetachedItem> Items => _items;

    /// <summary>項目をこのウィンドウへ追加してアクティブ表示する（実コントロールを再ペアレントする）。</summary>
    internal void AddItem(DetachedItem item)
    {
        _items.Add(item);
        ViewportTree.Detach(item.Content);
        SetActive(item);
        _manager.NotifyChanged();
    }

    /// <summary>項目をこのウィンドウから外す。<paramref name="dispose"/> が真なら破棄も行う
    /// （ウィンドウ間移動では false＝再ペアレントのため）。空になったらウィンドウを閉じる。</summary>
    internal void RemoveItem(DetachedItem item, bool dispose)
    {
        if (!_items.Remove(item))
            return;

        var wasShown = _views.IsShown(item.Id);
        item.IsSelected = false;
        _views.RemoveTab(item.Id);   // 並べていたなら、その区画を畳む
        ViewportTree.Detach(item.Content);
        if (dispose)
            item.Dispose();

        if (_items.Count == 0)
        {
            Close();
            return;
        }
        if (wasShown)
            SetActive(_items.FirstOrDefault(it => it.Id == _views.FocusedTabId) ?? _items[^1]);
    }

    /// <summary>指定項目をアクティブにする。並べた組のタブなら組ごと映し、組に入っていないタブならそのタブだけを映す（§24.132）。</summary>
    internal void SetActive(DetachedItem item)
    {
        _views.Activate(item.Id, focusControl: false);
        MarkActive(item);
    }

    private void MarkActive(DetachedItem item)
    {
        foreach (var it in _items)
            it.IsActive = ReferenceEquals(it, item);
        Title = $"{item.Title} — Loomo";
        QueueActiveTabIntoView();
        _manager.NotifyChanged();
    }

    internal DetachedWindowSnapshot Capture(Func<DetachedItem, DetachedItemSnapshot?> captureItem)
    {
        var bounds = WindowState == WindowState.Normal ? new Rect(Left, Top, Width, Height) : RestoreBounds;
        return new DetachedWindowSnapshot
        {
            Left = bounds.Left, Top = bounds.Top, Width = bounds.Width, Height = bounds.Height,
            IsMaximized = WindowState == WindowState.Maximized,
            IsTopmost = Topmost,
            ActiveItemIndex = Math.Max(0, _items.ToList().FindIndex(i => i.IsActive)),
            Items = _items.Select(CaptureItem).Where(i => i is not null).Cast<DetachedItemSnapshot>().ToList(),
            TileLayout = _views.HasTiles ? _views.Capture() : null
        };

        DetachedItemSnapshot? CaptureItem(DetachedItem item)
        {
            var saved = captureItem(item);
            if (saved is not null)
                saved.Id = item.Id;
            return saved;
        }
    }

    internal void RestoreActiveIndex(int index)
    {
        if (_items.Count > 0) SetActive(_items[Math.Clamp(index, 0, _items.Count - 1)]);
    }

    /// <summary>ウィンドウを閉じ、残っている全項目を手放す（アプリ終了・ワークスペースの切り替え）。</summary>
    internal void CloseAndDisposeItems()
    {
        foreach (var item in _items.ToList())
        {
            ViewportTree.Detach(item.Content);
            item.Release();
        }
        _items.Clear();
        Close();
    }

    // DetachedWindowManager（Loomo.App.Logic）が見る契約。上の internal メンバーへそのまま渡す。
    Window IDetachedPaneWindow.Window => this;
    IEnumerable<DetachedItem> IDetachedPaneWindow.Items => Items;
    int IDetachedPaneWindow.ItemCount => ItemCount;
    bool IDetachedPaneWindow.Contains(DetachedItem item) => Contains(item);
    void IDetachedPaneWindow.AddItem(DetachedItem item) => AddItem(item);
    void IDetachedPaneWindow.RemoveItem(DetachedItem item, bool dispose) => RemoveItem(item, dispose);
    void IDetachedPaneWindow.SetActive(DetachedItem item) => SetActive(item);
    void IDetachedPaneWindow.RestoreActiveIndex(int index) => RestoreActiveIndex(index);
    void IDetachedPaneWindow.RestoreTiles(ViewportNodeSnapshot? layout) => RestoreTiles(layout);
    void IDetachedPaneWindow.SetTopmost(bool topmost) => SetTopmost(topmost);
    void IDetachedPaneWindow.SetMergeTarget(bool enabled) => SetMergeTarget(enabled);
    void IDetachedPaneWindow.SetMergeSourceHint(bool enabled) => SetMergeSourceHint(enabled);
    void IDetachedPaneWindow.HoldActivationUntilTouched() => HoldActivationUntilTouched();
    void IDetachedPaneWindow.PlaceAtStartup(ShellWindowPlacement placement) => PlaceAtStartup(placement);
    ShellWindowPlacement? IDetachedPaneWindow.CapturePlacement() => CapturePlacement();
    DetachedWindowSnapshot IDetachedPaneWindow.Capture(Func<DetachedItem, DetachedItemSnapshot?> captureItem) => Capture(captureItem);
    void IDetachedPaneWindow.CloseAndDisposeItems() => CloseAndDisposeItems();

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        _manager.RememberPlacement(this);
        // ユーザーが × で閉じたときも残項目を破棄する（CloseAndDisposeItems 経由なら既に空）。
        foreach (var item in _items.ToList())
        {
            ViewportTree.Detach(item.Content);
            item.Dispose();
        }
        _items.Clear();
        _manager.OnWindowClosed(this);
    }

    // ===== タブ操作 =====

    private void OnTabClick(object sender, MouseButtonEventArgs e)
    {
        // 閉じるボタン経由で既に外れた項目は無視する（全項目が退避＝空表示になるのを防ぐ）。
        if (ResolveItem(e.OriginalSource) is not { } item || !_items.Contains(item))
            return;
        ClearSelection();
        SetActive(item);
        if (_views.LeafCount > 1)
            _views.FocusFocused();   // 枠の付いた区画と、打った字の行き先を揃える
    }

    /// <summary>タブの右クリック（§21.4.1）。</summary>
    private void OnTabRightClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: DetachedItem item } target || !_items.Contains(item))
            return;
        e.Handled = true;
        if (!item.IsSelected)
            ClearSelection();   // 選択の外を押したら、そのタブだけを相手にする
        var menu = BuildTabMenu(item);
        menu.PlacementTarget = target;
        menu.IsOpen = true;
    }

    internal ContextMenu BuildTabMenu(DetachedItem item)
    {
        var menu = new ContextMenu();
        // 差分やプレビューの複製は、メインウィンドウに戻る場所が無いので出さない。
        if (item.Return is not null)
        {
            Add("メインウィンドウへ戻す", () => _manager.ReturnToMain(this, item));
            menu.Items.Add(new Separator());
        }
        if (_items.Count > 1)
        {
            Add(TileMenuHeader, StartTabTile, TileTargets.Count is >= TabTilePlan.MinTabs and <= TabTilePlan.MaxTabs);
            if (IsTiled(item))
                Add("タイル表示をやめる", () => Untile(item));
            menu.Items.Add(new Separator());
        }
        Add("閉じる", () => RemoveItem(item, dispose: true));
        return menu;

        void Add(string header, Action run, bool enabled = true)
        {
            var entry = new MenuItem { Header = header, IsEnabled = enabled };
            entry.Click += (_, _) => run();
            menu.Items.Add(entry);
        }
    }

    private void OnTabCloseClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: DetachedItem item })
        {
            e.Handled = true;
            RemoveItem(item, dispose: true);
        }
    }

    /// <summary>「▾」：あふれて見えなくなったタブも含む全件を一覧表示し、クリックで直接アクティブ化する
    /// （本体のタブ帯の <c>OnTabOverflowClick</c> と同じ導線。一覧は <c>_items</c> をそのまま映す）。</summary>
    private void OnTabOverflowClick(object sender, RoutedEventArgs e)
    {
        TabOverflowPopup.PlacementTarget = TabOverflowButton;
        TabOverflowPopup.IsOpen = _items.Count > 0;
    }

    private void OnTabOverflowItemClick(object sender, RoutedEventArgs e)
    {
        TabOverflowPopup.IsOpen = false;
        if (sender is FrameworkElement { DataContext: DetachedItem item } && _items.Contains(item))
            SetActive(item);
    }

    // ===== タブ帯のスクロール =====

    /// <summary>帯からあふれたタブはホイールで送る（Editor ペインの帯と同じ流儀＝横スクロールバーは出さない）。</summary>
    private void OnTabStripMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (sender is not ScrollViewer viewer || viewer.ScrollableWidth <= 0)
            return;
        viewer.ScrollToHorizontalOffset(
            Math.Clamp(viewer.HorizontalOffset - e.Delta, 0, viewer.ScrollableWidth));
        e.Handled = true;
    }

    /// <summary>アクティブなタブを帯の見える範囲へ寄せる（あふれた先のタブを選んでも隠れたままにしない）。
    /// レイアウト後でないと位置が定まらないので <see cref="DispatcherPriority.Loaded"/> で後追いする。</summary>
    private void QueueActiveTabIntoView()
        => Dispatcher.BeginInvoke(new Action(ScrollActiveTabIntoView), DispatcherPriority.Loaded);

    private void ScrollActiveTabIntoView()
    {
        // 並べ替え中は寄せない。掴んだタブは追従の <c>TranslateTransform</c> の分だけ右にずれて見えるので、
        // その位置で寄せると帯がドラッグの下で動き、掴んだタブがカーソルから離れて見える。
        if (_reorderItem is not null || TabStripScrollViewer.ViewportWidth <= 0)
            return;
        TabStripItems.UpdateLayout();
        if (_items.FirstOrDefault(i => i.IsActive) is not { } active
            || ContainerFor(active) is not { IsVisible: true } container)
            return;

        var bounds = container.TransformToAncestor(TabStripScrollViewer)
            .TransformBounds(new Rect(0, 0, container.ActualWidth, container.ActualHeight));
        if (bounds.Left < 0)
            TabStripScrollViewer.ScrollToHorizontalOffset(
                Math.Max(0, TabStripScrollViewer.HorizontalOffset + bounds.Left));
        else if (bounds.Right > TabStripScrollViewer.ViewportWidth)
            TabStripScrollViewer.ScrollToHorizontalOffset(
                TabStripScrollViewer.HorizontalOffset + bounds.Right - TabStripScrollViewer.ViewportWidth);
    }

    /// <summary>イベントの発生元要素から、それが属するタブの <see cref="DetachedItem"/> を辿る。</summary>
    private static DetachedItem? ResolveItem(object originalSource)
    {
        for (var d = originalSource as DependencyObject; d is not null; d = VisualTreeHelper.GetParent(d))
            if (d is FrameworkElement { DataContext: DetachedItem item })
                return item;
        return null;
    }
}
