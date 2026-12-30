using System.Windows.Input;
using System.Windows.Threading;
using sk0ya.Loomo.App.ViewModels;

namespace sk0ya.Loomo.App.Views;

/// <summary>箱のタイトルバーの「動いているもの」（§24.54）の中身。出し入れは箱の窓が持つ。</summary>
public partial class RunningBoardView : UserControl
{
    /// <summary>行に載せてから画面を映すまで。右の画面へカーソルを運ぶ途中で通った行には切り替えない。</summary>
    private readonly DispatcherTimer _hover = new() { Interval = TimeSpan.FromMilliseconds(120) };
    private RunningItemViewModel? _hovered;

    public RunningBoardView()
    {
        InitializeComponent();
        PeekView.Explanation.Text = "";   // 隣の一覧で選んだ行が見えているので、説明は要らない
        _hover.Tick += (_, _) =>
        {
            _hover.Stop();
            if (_hovered is { } item && Vm is { } vm && vm.Rows.Contains(item))
                vm.Selected = item;
        };
        List.MouseLeave += (_, _) => _hover.Stop();
        List.SelectionChanged += (_, _) =>
        {
            if (List.IsKeyboardFocusWithin && List.SelectedItem is { } item)
                List.ScrollIntoView(item);
        };
        ((ITerminalPeekView)PeekView).CloseRequested += (_, _) => CloseRequested?.Invoke(this, EventArgs.Empty);
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape)
                return;
            e.Handled = true;
            CloseRequested?.Invoke(this, EventArgs.Empty);
        };
    }

    /// <summary>閉じてほしい（Esc・行を選んで移った）。</summary>
    public event EventHandler? CloseRequested;

    private RunningBoardViewModel? Vm => DataContext as RunningBoardViewModel;

    /// <summary>矢印キーで選べるよう、選んでいる行へフォーカスを置く。</summary>
    public void FocusList()
        => Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            if (List.SelectedItem is { } item && List.ItemContainerGenerator.ContainerFromItem(item) is ListBoxItem row)
                row.Focus();
            else
                List.Focus();
        });

    private void OnRowMouseEnter(object sender, MouseEventArgs e)
    {
        _hover.Stop();
        _hovered = (sender as FrameworkElement)?.DataContext as RunningItemViewModel;
        if (_hovered is not null)
            _hover.Start();
    }

    private void OnRowMouseUp(object sender, MouseButtonEventArgs e) => Go(sender);

    private void OnGoClick(object sender, RoutedEventArgs e) => Go(sender);

    private void Go(object sender)
    {
        if ((sender as FrameworkElement)?.DataContext is not RunningItemViewModel item || Vm is not { } vm)
            return;
        CloseRequested?.Invoke(this, EventArgs.Empty);
        vm.Go(item);
    }

    private void OnStopClick(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is RunningItemViewModel item)
            Vm?.Stop(item);
    }

    private void OnSnoozeClick(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is RunningItemViewModel item)
            Vm?.Snooze(item);
    }

    private void OnListKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || List.SelectedItem is not RunningItemViewModel item || Vm is not { } vm)
            return;
        e.Handled = true;
        CloseRequested?.Invoke(this, EventArgs.Empty);
        vm.Go(item);
    }
}
