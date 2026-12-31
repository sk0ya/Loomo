using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using sk0ya.Loomo.App.Services.Infrastructure;
using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.Services;

namespace sk0ya.Loomo.App.Services;

/// <summary>ブランチツリーの行操作、メニュー対象、操作可否をまとめて管理する。</summary>
internal sealed class GitBranchTreeMenuController
{
    private readonly TreeView _tree;
    private readonly bool _deferSingleClick;
    private readonly ContextMenu _menu = new();
    private readonly Func<BranchTreeNode, IEnumerable<MenuRow?>> _rows;
    private DispatcherTimer? _menuTimer;
    private TreeViewItem? _pendingItem;
    private int _downClickCount;
    private (long Tick, POINT Point)? _menuDismissClick;

    [DllImport("user32.dll")]
    private static extern uint GetDoubleClickTime();

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT point);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);

    private const int SmCxDoubleClk = 36;
    private const int SmCyDoubleClk = 37;

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    internal GitBranchTreeMenuController(
        TreeView tree,
        Func<BranchTreeNode, IEnumerable<MenuRow?>> rows,
        bool deferSingleClick = false)
    {
        _tree = tree;
        _rows = rows;
        _deferSingleClick = deferSingleClick;
        _tree.ContextMenu = _menu;

        _tree.PreviewMouseLeftButtonDown += OnTreeLeftButtonDown;
        _tree.PreviewMouseLeftButtonUp += OnTreeLeftButtonUp;
        _tree.ContextMenuOpening += OnContextMenuOpening;
        _tree.PreviewMouseRightButtonDown += OnTreeRightButtonDown;
        if (_deferSingleClick)
            _menu.AddHandler(Mouse.PreviewMouseDownOutsideCapturedElementEvent,
                new MouseButtonEventHandler(OnMenuDownOutside), handledEventsToo: true);
    }

    /// <summary>
    /// メニューを閉じたクリックに続けて押した2回目（WPF には単クリックとして届く）。引数は押下の
    /// <c>OriginalSource</c>。持ち主はダブルクリックと同じ処理をする
    /// （<see cref="GitBranchTreeClickPolicy.IsDoubleClickAfterMenuDismiss"/>）。
    /// </summary>
    internal event Action<object?>? DoubleClickAfterMenuDismiss;

    internal void CancelPendingMenu()
    {
        if (_menuTimer is { } timer)
        {
            timer.Stop();
            timer.Tick -= OnMenuTimerTick;
        }
        _menuTimer = null;
        _pendingItem = null;
    }

    /// <summary>
    /// 押した時点のクリック回数を覚えておく。WPF の MouseUp の <c>ClickCount</c> はダブルクリックの
    /// 2回目でも 1 で届くため、離した側で数えると2回目が「単クリック」に化けてメニューを予約し直し、
    /// ダブルクリック（＝コミット一覧）の後にブランチ操作メニューまで出てしまう。
    /// </summary>
    private void OnTreeLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _downClickCount = e.ClickCount;
        if (_deferSingleClick && e.ClickCount == 1 && ConsumeMenuDismissClick()
            && FindRow(e.OriginalSource) is { DataContext: BranchTreeNode { IsFolder: false } })
        {
            // 1回目はメニューを閉じるのに使われて WPF に届いていない。これが2回目なので、
            // 離したときに単クリック扱い（メニューの予約し直し）にしない。
            _downClickCount = 2;
            CancelPendingMenu();
            DoubleClickAfterMenuDismiss?.Invoke(e.OriginalSource);
            return;
        }
        if (_deferSingleClick && e.ClickCount > 1)
            CancelPendingMenu();
    }

    /// <summary>
    /// メニューを開いている間（マウスをキャプチャしている間）に外を左で押した＝メニューを閉じるクリック。
    /// その時刻と位置を覚えておく（キーボード・項目の選択で閉じたときは来ない）。
    /// </summary>
    private void OnMenuDownOutside(object sender, MouseButtonEventArgs e)
    {
        _menuDismissClick = e.ChangedButton == MouseButton.Left && GetCursorPos(out var point)
            ? (Environment.TickCount64, point)
            : null;
    }

    private bool ConsumeMenuDismissClick()
    {
        if (_menuDismissClick is not { } dismiss)
            return false;
        _menuDismissClick = null;
        return GetCursorPos(out var point)
            && GitBranchTreeClickPolicy.IsDoubleClickAfterMenuDismiss(
                Environment.TickCount64 - dismiss.Tick,
                point.X - dismiss.Point.X, point.Y - dismiss.Point.Y,
                GetDoubleClickTime(), GetSystemMetrics(SmCxDoubleClk), GetSystemMetrics(SmCyDoubleClk));
    }

    private void OnTreeLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        var source = e.OriginalSource as DependencyObject;
        if (_deferSingleClick)
        {
            var item = WpfTreeTraversal.FindAncestor<TreeViewItem>(source);
            var clickedNode = item?.DataContext as BranchTreeNode;
            switch (GitBranchTreeClickPolicy.Resolve(
                Math.Max(e.ClickCount, _downClickCount),
                WpfTreeTraversal.FindAncestor<ToggleButton>(source) is not null,
                clickedNode is not null,
                clickedNode?.IsFolder == true))
            {
                case GitBranchTreeClickAction.CancelPendingMenu:
                    CancelPendingMenu();
                    break;
                case GitBranchTreeClickAction.ToggleFolder when item is not null:
                    item.IsExpanded = !item.IsExpanded;
                    break;
                case GitBranchTreeClickAction.SelectBranch when item is not null:
                    item.IsSelected = true;
                    ScheduleMenu(item);
                    e.Handled = true;
                    break;
            }
            return;
        }

        var rowOrToggle = WpfTreeTraversal.FindAncestor<DependencyObject>(
            source, candidate => candidate is ToggleButton or TreeViewItem);
        if (rowOrToggle is ToggleButton || rowOrToggle is not TreeViewItem row
            || row.DataContext is not BranchTreeNode node)
            return;

        if (node.IsFolder)
        {
            row.IsExpanded = !row.IsExpanded;
            return;
        }

        row.IsSelected = true;
        OpenMenu(row);
        e.Handled = true;
    }

    private void OnTreeRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (FindRow(e.OriginalSource) is { } item)
            item.IsSelected = true;
    }

    private void OnContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        var item = FindRow(e.OriginalSource);
        if (!FillMenu(item?.DataContext as BranchTreeNode ?? _tree.SelectedItem as BranchTreeNode))
            e.Handled = true;
        else if (item is not null)
            PlaceMenu(item);
    }

    private static TreeViewItem? FindRow(object? source)
    {
        var rowOrToggle = WpfTreeTraversal.FindAncestor<DependencyObject>(
            source as DependencyObject, candidate => candidate is ToggleButton or TreeViewItem);
        return rowOrToggle is ToggleButton ? null : rowOrToggle as TreeViewItem;
    }

    private void ScheduleMenu(TreeViewItem item)
    {
        CancelPendingMenu();
        _pendingItem = item;
        _menuTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(Math.Max(GetDoubleClickTime(), 1u))
        };
        _menuTimer.Tick += OnMenuTimerTick;
        _menuTimer.Start();
    }

    private void OnMenuTimerTick(object? sender, EventArgs e)
    {
        if (sender is DispatcherTimer timer)
        {
            timer.Stop();
            timer.Tick -= OnMenuTimerTick;
        }

        var item = _pendingItem;
        _pendingItem = null;
        _menuTimer = null;
        if (item is { IsLoaded: true, DataContext: BranchTreeNode { IsFolder: false } })
            OpenMenu(item);
    }

    private void OpenMenu(TreeViewItem item)
    {
        if (item is not { IsLoaded: true, DataContext: BranchTreeNode node })
            return;
        _menu.IsOpen = false;
        if (!FillMenu(node))
            return;
        PlaceMenu(item);
        _menu.IsOpen = true;
    }

    private void PlaceMenu(TreeViewItem item)
    {
        _menu.PlacementTarget = item;
        _menu.Placement = PlacementMode.Right;
        _menu.HorizontalOffset = 4;
        _menu.StaysOpen = false;
    }

    /// <summary>メニューを対象の行の並びにする。フォルダー・見出しなら出さない。</summary>
    private bool FillMenu(BranchTreeNode? node)
        => node is { IsFolder: false } && MenuRow.Fill(_menu, _rows(node));
}
