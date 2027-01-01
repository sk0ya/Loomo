using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.App.ViewModels;

namespace sk0ya.Loomo.App.Views;

public partial class TabsView : UserControl
{
    public TabsView()
    {
        InitializeComponent();
        // 設定ボタン（⚙）とポップアップを同じ旗へ TwoWay で結んでいるので、何もしないと
        // 自分のボタンでは閉じられない（閉じた直後に開き直す）。理由は PopupReopenGuard に。
        PopupReopenGuard.Track(TabsSettingsPopup);
        TabsScroll.ContextMenu = NewTabMenu;   // ＋ と同じメニュー
        DataContextChanged += (_, e) =>
        {
            if (e.OldValue is TabsViewModel old) old.PropertyChanged -= OnVmPropertyChanged;
            if (e.NewValue is TabsViewModel now) now.PropertyChanged += OnVmPropertyChanged;
        };
    }

    // ===== 切り替えずに覗く（§24.108） =====

    private readonly TerminalPeekPopup _peek = new(new TerminalPeekView());
    private UIElement? _peekAnchor;

    private void OnPeekMenuClick(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem { DataContext: TabEntryViewModel tab, Parent: ContextMenu { PlacementTarget: UIElement row } }
            || DataContext is not TabsViewModel vm)
            return;
        _peekAnchor = row;
        _peek.RememberFocus();
        vm.RequestTerminalPeek(tab);
    }

    private void OnVmPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(TabsViewModel.Peek) || sender is not TabsViewModel vm) return;
        if (vm.Peek is { } peek)
            _peek.Show(_peekAnchor ?? this, peek, vm.ClosePeek);
        else
            _peek.Close();
    }

    private void OnSettingsToggle(object sender, MouseButtonEventArgs e)
        => PopupReopenGuard.SuppressReopen(sender, e, TabsSettingsPopup);

    // ＋ は左クリックで種別メニューを開く（右クリック専用にすると押しても何も起きないボタンになる）。
    private void OnNewTabButtonClick(object sender, RoutedEventArgs e)
    {
        FillNewTabMenu(null);
        NewTabMenu.PlacementTarget = TabsNewButton;
        NewTabMenu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        NewTabMenu.IsOpen = true;
    }

    // 一覧の右クリック（タブの行は自分のメニューが出る）：空いている所は全部、グループの見出しはその種別だけ。
    // 棚の行は「新しく作る」相手ではないので出さない。
    private void OnListContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        var at = (e.OriginalSource as FrameworkElement)?.DataContext;
        if (at is ShelvedTabEntryViewModel)
        {
            e.Handled = true;
            return;
        }
        FillNewTabMenu(at switch
        {
            TabKindRowViewModel group => group.Kind,
            TabDomainGroupViewModel => TabEntryKind.Browser,
            _ => null,
        });
    }

    /// <summary>「新しい…」のメニューの中身を入れる。種別を指定しなければ種別ごとの 4 つ（エディタ ▸・ブラウザ ▸・ターミナル ▸・Viewer）、
    /// 指定すればその種別の中身だけを直接並べる。</summary>
    internal void FillNewTabMenu(TabEntryKind? kind)
    {
        NewTabMenu.Items.Clear();
        if (DataContext is not TabsViewModel vm) return;
        if (kind is { } only)
        {
            foreach (var item in NewItems(vm, only)) NewTabMenu.Items.Add(item);
            return;
        }
        foreach (var group in vm.Kinds)
        {
            var items = NewItems(vm, group.Kind);
            if (group.Kind == TabEntryKind.Viewer)
            {
                foreach (var item in items) NewTabMenu.Items.Add(item);
                continue;
            }
            var parent = new MenuItem { Header = group.Label };
            foreach (var item in items) parent.Items.Add(item);
            NewTabMenu.Items.Add(parent);
        }
    }

    private static MenuItem[] NewItems(TabsViewModel vm, TabEntryKind kind)
    {
        var tab = new MenuItem { Header = "新しいタブ", Command = vm.NewTabCommand, CommandParameter = kind };
        switch (kind)
        {
            case TabEntryKind.Editor:
                // 名前（拡張子）を決めて、ディスクに作ってから開く。作る場所は前に出ているエディタのファイルの隣。
                return [tab, new MenuItem { Header = "新しいファイル…（名前を決めて作る）", Command = vm.NewEditorFileCommand }];
            case TabEntryKind.Terminal:
                return [tab, new MenuItem
                {
                    Header = "新しいタブで Claude Code を起動", Command = vm.NewClaudeCommand,
                    ToolTip = "前に出ているターミナルと同じフォルダーで起動します",
                }];
            case TabEntryKind.Viewer:
                // パスを渡すと Loomo が見せ方を決める（§44.2）。押すと Viewer ペインに入力のカードが出る。
                tab.Header = "新しい Viewer…（パスを指定して開く）";
                return [tab];
            default:
                return [tab];
        }
    }

    /// <summary>問い合わせ中の仮置き（XAML の最初の子が読む）。</summary>
    public const string OtherRoomSearchingHeader = TabDestinationMenus.SearchingHeader;

    // 子の SubmenuOpened も上がってくるので、どれも自分の分だけ扱う。
    private void OnColorSubmenuOpened(object sender, RoutedEventArgs e)
    {
        if (!ReferenceEquals(e.OriginalSource, sender)
            || sender is not MenuItem { DataContext: TabEntryViewModel tab } menu
            || DataContext is not TabsViewModel vm)
            return;
        TerminalTabColors.FillMenu(menu, tab.ColorKey, key => vm.SetTerminalTabColor(tab, key));
    }

    private void OnOtherRoomSubmenuOpened(object sender, RoutedEventArgs e)
    {
        if (ReferenceEquals(e.OriginalSource, sender) && sender is MenuItem { DataContext: TabEntryViewModel tab } menu)
            _ = TabDestinationMenus.FillOtherRoomsAsync(menu, tab);
    }

    private void OnWorktreeSubmenuOpened(object sender, RoutedEventArgs e)
    {
        if (ReferenceEquals(e.OriginalSource, sender) && sender is MenuItem { DataContext: TabEntryViewModel tab } menu
            && DataContext is TabsViewModel vm)
            _ = TabDestinationMenus.FillWorktreesAsync(menu, tab, vm);
    }

    // ===== 複数選択（§24.130）：Ctrl＋クリックで足し引き・Shift＋クリックで範囲・ふつうに押すか Esc で外す =====

    private void OnTabRowMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: TabEntryViewModel tab } row || DataContext is not TabsViewModel vm)
            return;
        switch (Keyboard.Modifiers)
        {
            case ModifierKeys.Control: vm.ToggleSelection(tab); break;
            case ModifierKeys.Shift: vm.SelectRange(tab); break;
            default: return;
        }
        e.Handled = true;   // 切り替え（行のボタン）へは渡さない
        FocusRow(row);      // 続けて Esc・Ctrl+Space が効くように
    }

    // 選んでいない行の右クリックは、その行だけを相手にする（選択の外を押したのに選んだ分が閉じないように）。
    private void OnTabRowRightMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: TabEntryViewModel { IsSelected: false } tab } && DataContext is TabsViewModel vm)
            vm.ClearSelection(tab);
    }

    private void OnTabRowMouseEnter(object sender, MouseEventArgs e)
        => (DataContext as TabsViewModel)?.LightTileOf((sender as FrameworkElement)?.DataContext as TabEntryViewModel);
    private void OnTabRowMouseLeave(object sender, MouseEventArgs e) => (DataContext as TabsViewModel)?.LightTileOf(null);

    /// <summary>「タイル表示をやめる」を出すかは、開くときに部屋へ聞く（§24.131）。</summary>
    private void OnTabContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: TabEntryViewModel tab } && DataContext is TabsViewModel vm)
            tab.IsTiled = vm.TiledProbe?.Invoke(tab) == true;
    }

    private void OnTabRowKeyDown(object sender, KeyEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: TabEntryViewModel tab } || DataContext is not TabsViewModel vm)
            return;
        switch (e.Key, Keyboard.Modifiers)
        {
            case (Key.Space, ModifierKeys.Control): vm.ToggleSelection(tab); e.Handled = true; break;
            case (Key.Space, ModifierKeys.Shift): vm.SelectRange(tab); e.Handled = true; break;
            case (Key.Escape, ModifierKeys.None): e.Handled = vm.ClearSelection(); break;
        }
    }

    private static void FocusRow(DependencyObject row)
        => (row as UIElement)?.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));

    // タブ行を中ボタンクリックで閉じる
    private void OnTabMiddleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Middle
            || sender is not FrameworkElement { DataContext: TabEntryViewModel tab }
            || DataContext is not TabsViewModel vm)
            return;

        e.Handled = true;
        if (vm.CloseTabCommand.CanExecute(tab))
            vm.CloseTabCommand.Execute(tab);
    }
}
