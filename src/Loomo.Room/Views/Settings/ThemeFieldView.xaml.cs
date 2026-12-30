using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using sk0ya.Loomo.App.ViewModels;

namespace sk0ya.Loomo.App.Views;

/// <summary>設定「外観」のテーマ欄 1 つ。DataContext は <see cref="ThemeFieldViewModel"/>（試着・決定・取り消しはそちら）。</summary>
public partial class ThemeFieldView : UserControl
{
    private const int Columns = 3;

    public ThemeFieldView() => InitializeComponent();

    private ThemeFieldViewModel? Vm => DataContext as ThemeFieldViewModel;

    private void OnCreate(object sender, RoutedEventArgs e)
    {
        if (Vm is { } vm) UserThemeEditorView.Open(Window.GetWindow(this), vm.Appearance, vm.Kind);
    }

    /// <summary>閉じた行での ↓ と Enter でも開く（コンボボックスと同じ手つき。Space はボタンの標準の動き）。</summary>
    private void OnRowKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Down or Key.Enter) || Vm is not { IsOpen: false } vm) return;
        vm.IsOpen = true;
        e.Handled = true;
    }

    private void OnOpened(object? sender, EventArgs e)
    {
        Row.IsHitTestVisible = false;
        Dispatcher.BeginInvoke(() =>
        {
            FilterBox.Focus();
            if (TileList.SelectedItem is { } item) TileList.ScrollIntoView(item);
        }, DispatcherPriority.Loaded);
    }

    /// <summary>開いている行を押すと「外を押した」として閉じ、同じ押下が行に届いてまた開いてしまう。
    /// その押下を捌き終わるまで行を押せないままにして、閉じるだけにする。</summary>
    private void OnClosed(object? sender, EventArgs e) =>
        Dispatcher.BeginInvoke(() => Row.IsHitTestVisible = true, DispatcherPriority.Background);

    private void OnTilesKeyDown(object sender, KeyEventArgs e)
    {
        if (Vm is not { } vm) return;
        switch (e.Key)
        {
            case Key.Escape: vm.IsOpen = false; Row.Focus(); break;
            case Key.Enter: vm.Commit(vm.Highlighted); if (!vm.IsOpen) Row.Focus(); break;
            // 矢印は絞り込み欄に焦点があるときだけタイルへ送る（明暗の切り替えの上では、そちらの矢印を残す）。
            case Key.Up when FilterBox.IsKeyboardFocused: vm.Move(-Columns); break;
            case Key.Down when FilterBox.IsKeyboardFocused: vm.Move(Columns); break;
            case Key.Left when FilterBox.IsKeyboardFocused: vm.Move(-1); break;
            case Key.Right when FilterBox.IsKeyboardFocused: vm.Move(1); break;
            default: return;
        }
        e.Handled = true;
    }

    private void OnTileClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is not ListBoxItem { DataContext: AppearanceViewModel.PresetSwatch choice }) return;
        Vm?.Commit(choice);
        Row.Focus();
        e.Handled = true;
    }

    private void OnHighlightMoved(object sender, SelectionChangedEventArgs e)
    {
        if (TileList.SelectedItem is { } item) TileList.ScrollIntoView(item);
    }

    /// <summary>開いたまま設定の窓が閉じた：決めていないので元へ戻す。</summary>
    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (Vm is { } vm) vm.IsOpen = false;
    }
}
