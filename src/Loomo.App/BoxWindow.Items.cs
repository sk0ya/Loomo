using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.App.ViewModels;

namespace sk0ya.Loomo.App.Views;

/// <summary>箱の帯に出し入れできる項目（§21.6.3）：並び・右クリックのメニューと、「動いているもの」（§24.54）・Work Items（§24.140）の
/// 一覧の出し入れ（<see cref="BarPopup"/>）。</summary>
internal sealed partial class BoxWindow
{
    private readonly DispatcherTimer _runningTick = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly TitleBarViewModel _titleBar;
    private readonly WorkItemsViewModel _workItems;
    private readonly Lazy<FilesBoardViewModel> _files;
    private BarPopup _running = null!, _work = null!;
    private BarWindow _filesWindow = null!, _grabbleWindow = null!;

    private void InitializeItems()
    {
        RunningButton.DataContext = RunningBoard.DataContext = _box.Running;
        WorkItemsBoard.DataContext = _workItems;
        bool CanHover() => _box.IsInFront && !((IBoxView)this).HoldsForeground;
        _running = new BarPopup(this, RunningButton, RunningPopup, RunningBoard, CanHover) { Fallback = MenuButton, Focus = RunningBoard.FocusList };
        _work = new BarPopup(this, WorkItemsButton, WorkItemsPopup, WorkItemsBoard, CanHover) { Fallback = MenuButton, Focus = WorkItemsBoard.FocusFilter };

        _runningTick.Tick += (_, _) => _box.Running.Tick();
        InitializeFiles(CanHover);
        InitializeGrabble(CanHover);
        _running.Opening += () =>
        {
            _work.Close();
            _filesWindow.Dismiss();
            _grabbleWindow.Dismiss();
            _box.Running.Open();
            _runningTick.Start();
        };
        _running.Closed += pinned =>
        {
            _runningTick.Stop();
            _box.Running.Close();
            GiveBack(pinned);
        };
        RunningBoard.CloseRequested += (_, _) => _running.Close();

        _work.Opening += () =>
        {
            _running.Close();
            _filesWindow.Dismiss();
            _grabbleWindow.Dismiss();
            _workItems.IsShown = true;
        };
        _work.Closed += pinned =>
        {
            _workItems.IsShown = false;
            GiveBack(pinned);
        };
        WorkItemsBoard.CloseRequested += (_, _) => _work.Close();
        _workItems.OpenRequested += (url, title) => OpenWorkItem(new WorkItemOrder(url, title));
        _workItems.WorkStartRequested += ticket => OpenWorkItem(new WorkItemOrder(Start: ticket));
        _workItems.PullRequestActionsRequested += pull => OpenWorkItem(new WorkItemOrder(Pull: pull));

        LeftItems.SizeChanged += (_, _) => FitTabs();
        _titleBar.Changed += ArrangeItems;
        ArrangeItems();
    }

    private void GiveBack(bool pinned)
    {
        if (pinned)
            _box.GiveForegroundSoon();
    }

    /// <summary>選んでいる部屋で開く。届いてから閉じる（閉じると前面が部屋へ移り、開いたものがそのまま使える）。</summary>
    private async void OpenWorkItem(WorkItemOrder order)
    {
        if (await _box.OpenWorkItemAsync(order))
            _work.Close();
        else
            ((IBoxView)this).ShowError("ワークスペースが応答しないため、開けませんでした。少し待ってからもう一度お試しください。");
    }

    private void OnRunningClick(object sender, RoutedEventArgs e) => _running.Toggle();
    private void OnWorkItemsClick(object sender, RoutedEventArgs e) => _work.Toggle();

    void IBoxView.ToggleRunning() => ToggleFromKey(_running);
    void IBoxView.ToggleWorkItems() => ToggleFromKey(_work);

    private void ToggleFromKey(BarPopup popup)
    {
        if (!popup.IsOpen)
            Activate();
        popup.Toggle();
    }

    // ── 並びと出し入れ

    private FrameworkElement ItemOf(string id) => id switch
    {
        TitleBarViewModel.Running => RunningButton,
        TitleBarViewModel.WorkItems => WorkItemsButton,
        TitleBarViewModel.Files => FilesButton,
        TitleBarViewModel.Grabble => GrabbleButton,
        TitleBarViewModel.Search => SearchItem,
        _ => TileButton,
    };

    private bool IsItemVisible(string id) => ItemOf(id).IsVisible;

    /// <summary>設定の並びへ置き直す。</summary>
    private void ArrangeItems()
    {
        LeaveSearch();
        LeftItems.Children.Clear();
        RightItems.Children.Clear();
        foreach (var id in _titleBar.Left)
            LeftItems.Children.Add(ItemOf(id));
        foreach (var id in _titleBar.Right)
            RightItems.Children.Add(ItemOf(id));
        ShowItems();
        UpdateLayout();
        FitTabs();
    }

    private void ShowItems()
    {
        foreach (var item in _titleBar.Items)
            ItemOf(item.Id).Visibility = item.IsShown && !_box.AtStart && (item.Id != TitleBarViewModel.Tile || _box.Rooms.Count > 1)
                ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>帯の空きの右クリックは窓の枠への操作として届くので、こちらから開く（窓の操作のメニューは Alt+Space で出せる）。</summary>
    private void OpenBarMenu()
    {
        if (_box.AtStart)
            return;
        FillBarMenu(null);
        BarMenu.PlacementTarget = Bar;
        BarMenu.Placement = PlacementMode.MousePoint;
        BarMenu.IsOpen = true;
    }

    private void OnBarMenuOpening(object sender, ContextMenuEventArgs e)
    {
        if (_box.AtStart)
        {
            e.Handled = true;
            return;
        }
        var source = e.OriginalSource as DependencyObject;
        FillBarMenu(_titleBar.Items.FirstOrDefault(i => source is not null && (ItemOf(i.Id) == source || ItemOf(i.Id).IsAncestorOf(source)))?.Id);
    }

    private void FillBarMenu(string? item)
    {
        _running.CancelHover();
        _work.CancelHover();
        _filesWindow.CancelHover();
        _grabbleWindow.CancelHover();
        BarMenu.Items.Clear();
        if (item is not null)
        {
            Move("左へ動かす", -1);
            Move("右へ動かす", 1);
            BarMenu.Items.Add(new Separator());
        }
        foreach (var entry in _titleBar.Items)
        {
            var check = new MenuItem { Header = entry.Label, IsCheckable = true, IsChecked = entry.IsShown };
            check.Click += (_, _) => entry.IsShown = check.IsChecked;
            BarMenu.Items.Add(check);
        }
        BarMenu.Items.Add(new Separator());
        var settings = new MenuItem { Header = "タイトルバーの設定…" };
        settings.Click += (_, _) => ((IBoxView)this).OpenSettings(nameof(SettingsCategory.TitleBar));
        BarMenu.Items.Add(settings);

        void Move(string header, int step)
        {
            var move = new MenuItem { Header = header, IsEnabled = _titleBar.CanMove(item!, step, IsItemVisible) };
            move.Click += (_, _) => _titleBar.Move(item!, step, IsItemVisible);
            BarMenu.Items.Add(move);
        }
    }
}
