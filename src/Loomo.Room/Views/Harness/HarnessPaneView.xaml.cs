using System.Windows.Controls;
using System.Windows.Input;
using sk0ya.Loomo.App.ViewModels;

namespace sk0ya.Loomo.App.Views;

/// <summary>
/// ハーネスペイン（§37）。ロジックは <see cref="HarnessPaneViewModel"/> に集約し、ここは焦点とキーの受け口だけ。
/// </summary>
public partial class HarnessPaneView : UserControl
{
    public HarnessPaneView()
    {
        InitializeComponent();
        IsVisibleChanged += (_, e) =>
        {
            if (e.NewValue is true && DataContext is HarnessPaneViewModel vm)
                vm.EnsureLoaded();
        };
    }

    /// <summary>ペインへフォーカスを移したとき（キーボードで送れるように、見えているタブの中身へ落とす）。</summary>
    public void FocusList()
    {
        if (ReviewList.IsVisible)
            FocusSelected(ReviewList);
        else if (ConfigList.IsVisible)
            FocusSelected(ConfigList);
        else if (NoteBox.IsVisible)
            NoteBox.Focus();
        else
            Focus();
    }

    /// <summary>一覧の選択行へ（ListBox 自身に焦点を置くと、最初の矢印キーが先頭の行へ飛ぶ）。</summary>
    private static void FocusSelected(ListBox list)
    {
        if (list.SelectedItem is not null && list.ItemContainerGenerator.ContainerFromItem(list.SelectedItem) is ListBoxItem item)
            item.Focus();
        else
            list.Focus();
    }

    /// <summary>「気になること」を打って Enter で始める。</summary>
    private void OnNoteKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && DataContext is HarnessPaneViewModel vm && vm.AnalyzeCommand.CanExecute(null))
        {
            vm.AnalyzeCommand.Execute(null);
            e.Handled = true;
        }
    }

    private void OnConfigDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is HarnessPaneViewModel vm && vm.SelectedConfig is { } row)
            vm.OpenConfigCommand.Execute(row);
    }

    private void OnConfigKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && DataContext is HarnessPaneViewModel vm && vm.SelectedConfig is { } row)
        {
            vm.OpenConfigCommand.Execute(row);
            e.Handled = true;
        }
    }
}
