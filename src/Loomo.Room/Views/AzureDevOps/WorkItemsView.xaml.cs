using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using sk0ya.Loomo.App.ViewModels;

namespace sk0ya.Loomo.App.Views;

/// <summary>自分の Work Items（§24.140）：左に一覧、右に選んだ課題・PR の中身。箱の帯の 📋 の直下に開く（出し入れは箱の窓が持つ）。</summary>
public partial class WorkItemsView : UserControl
{
    /// <summary>1回目のクリックからメニューを出すまでの待ち（この間に2回目が来たらダブルクリック）。</summary>
    private DispatcherTimer? _menuTimer;
    private Button? _pendingRow;

    /// <summary>行に載せてから中身を出すまで。右側へカーソルを運ぶ途中で通った行には切り替えない。</summary>
    private readonly DispatcherTimer _hover = new() { Interval = TimeSpan.FromMilliseconds(150) };
    private WorkItemListRowViewModel? _hovered;
    /// <summary>行にキーボードの焦点がある。一覧が作り直されても、選んでいる行へ戻す。</summary>
    private bool _inRows;

    public WorkItemsView()
    {
        InitializeComponent();
        _hover.Tick += (_, _) =>
        {
            _hover.Stop();
            if (_hovered is { } row && Vm is { } vm && vm.Items.Contains(row))
                vm.Selected = row;
        };
        Rows.MouseLeave += (_, _) => _hover.Stop();
        DataContextChanged += (_, e) =>
        {
            if (e.OldValue is WorkItemsViewModel old) old.PropertyChanged -= OnVmChanged;
            if (e.NewValue is WorkItemsViewModel vm) vm.PropertyChanged += OnVmChanged;
        };
        KeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape)
                return;
            e.Handled = true;
            if (Vm is { } vm && (vm.IsStateFilterOpen || vm.IsTypeFilterOpen))
                vm.IsStateFilterOpen = vm.IsTypeFilterOpen = false;
            else
                CloseRequested?.Invoke(this, EventArgs.Empty);
        };
    }

    /// <summary>閉じてほしい（Esc）。</summary>
    public event EventHandler? CloseRequested;

    private WorkItemsViewModel? Vm => DataContext as WorkItemsViewModel;

    private void OnVmChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(WorkItemsViewModel.Detail))
            DetailScroll.ScrollToTop();
        else if (e.PropertyName == nameof(WorkItemsViewModel.Selected) && _inRows && !Rows.IsKeyboardFocusWithin)
            FocusSelectedRow();
    }

    private void FocusSelectedRow() => Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
    {
        if (Vm?.Selected is not { } row || Rows.ItemContainerGenerator.ContainerFromItem(row) is not ContentPresenter presenter)
            return;
        presenter.ApplyTemplate();
        (presenter.ContentTemplate?.FindName("RowButton", presenter) as Button)?.Focus();
    });

    private void OnRowMouseEnter(object sender, MouseEventArgs e)
    {
        _hover.Stop();
        _hovered = RowOf(sender);
        _hover.Start();
    }

    private static WorkItemListRowViewModel? RowOf(object sender) => (sender as FrameworkElement)?.DataContext as WorkItemListRowViewModel;

    private void OnRowFocused(object sender, KeyboardFocusChangedEventArgs e)
    {
        _inRows = true;
        if (Vm is { } vm && RowOf(sender) is { } row)
            vm.Selected = row;
    }

    /// <summary>← で畳み、→ で開く。</summary>
    private void OnRowsKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Left or Key.Right) || Vm is not { Selected: { } row } vm)
            return;
        e.Handled = true;
        if (row.HasChildren && row.IsCollapsed == (e.Key == Key.Right))
            vm.ToggleCollapseCommand.Execute(row);
    }

    /// <summary>開いたらすぐ打ち込めるように絞り込み欄へ。</summary>
    public void FocusFilter()
    {
        _inRows = false;
        FilterBox.Focus();
        Keyboard.Focus(FilterBox);
        FilterBox.SelectAll();
    }

    /// <summary>Esc：文字があれば消す（無ければ閉じる）。↓：一覧へ。Enter：選んでいる行を開く。</summary>
    private void OnFilterKeyDown(object sender, KeyEventArgs e)
    {
        if (DataContext is not WorkItemsViewModel vm) return;
        if (e.Key == Key.Escape)
        {
            if (vm.FilterText.Length == 0) return;
            e.Handled = true;
            vm.FilterText = "";
        }
        else if (e.Key == Key.Down)
        {
            e.Handled = true;
            FocusSelectedRow();
        }
        else if (e.Key == Key.Enter && vm.Selected is { } first)
        {
            e.Handled = true;
            vm.OpenCommand.Execute(first);
        }
    }

    /// <summary>
    /// 行のクリック：1回ならメニュー（開く・コピー）、ダブルクリックならブラウザペインで開く。
    /// 1回目ですぐメニューを出すと2回目がメニューに当たってしまうので、ダブルクリック時間だけ待ってから出す
    /// （ブランチツリーの GitBranchTreeMenuController と同じ）。
    /// </summary>
    private void OnRowClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button row) return;
        if (_menuTimer is not null && ReferenceEquals(_pendingRow, row))
        {
            CancelPendingMenu();
            if (DataContext is WorkItemsViewModel vm && row.DataContext is WorkItemListRowViewModel item)
                vm.OpenCommand.Execute(item);
            return;
        }
        CancelPendingMenu();
        if (!row.IsMouseOver)
        {
            OpenMenu(row, PlacementMode.Bottom);   // キーで押した
            return;
        }
        _pendingRow = row;
        _menuTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(Math.Max(WindowNative.GetDoubleClickTime(), 1u)),
        };
        _menuTimer.Tick += OnMenuTimerTick;
        _menuTimer.Start();
    }

    private void OnMenuTimerTick(object? sender, EventArgs e)
    {
        var row = _pendingRow;
        CancelPendingMenu();
        if (row is { IsLoaded: true, IsVisible: true })
            OpenMenu(row, PlacementMode.MousePoint);
    }

    private static void OpenMenu(Button row, PlacementMode placement)
    {
        if (LazyContextMenu.Of(row) is not { } menu) return;
        menu.PlacementTarget = row;
        menu.Placement = placement;
        menu.IsOpen = true;
    }

    private void CancelPendingMenu()
    {
        if (_menuTimer is { } timer)
        {
            timer.Stop();
            timer.Tick -= OnMenuTimerTick;
        }
        _menuTimer = null;
        _pendingRow = null;
    }
}
