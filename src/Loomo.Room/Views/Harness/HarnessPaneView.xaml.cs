using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.App.ViewModels;

namespace sk0ya.Loomo.App.Views;

/// <summary>
/// ハーネスの「分析」「構成」（Terminal ペインの右側、§37）。ロジックは <see cref="HarnessPaneViewModel"/> に集約し、
/// ここは焦点とキーの受け口と、幅に合わせた並べ方だけ。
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
        SizeChanged += (_, e) =>
        {
            if (e.WidthChanged)
                ApplyWidth(e.NewSize.Width);
        };
    }

    /// <summary>これより狭ければ、一覧と詳細を上下に積む（文字の大きさに合わせて伸びる）。</summary>
    private const double StackBelow = 560;
    private bool _stacked;

    private void ApplyWidth(double width)
    {
        var stacked = width < UiFontManager.Scaled(StackBelow);
        if (stacked == _stacked)
            return;
        _stacked = stacked;

        ConfigList.ItemTemplate = (DataTemplate)Resources[stacked ? "ConfigRowNarrow" : "ConfigRowWide"];
        ReviewGrid.ColumnDefinitions.Clear();
        ReviewGrid.RowDefinitions.Clear();
        if (stacked)
        {
            ReviewGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(2, GridUnitType.Star), MinHeight = 60 });
            ReviewGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            ReviewGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(3, GridUnitType.Star), MinHeight = 80 });
        }
        else
        {
            ReviewGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2, GridUnitType.Star), MinWidth = 180 });
            ReviewGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            ReviewGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3, GridUnitType.Star), MinWidth = 220 });
        }
        Place(ReviewSplitter, 1);
        Place(ReviewDetail, 2);
        ReviewSplitter.Width = stacked ? double.NaN : 5;
        ReviewSplitter.Height = stacked ? 5 : double.NaN;
        ReviewSplitter.ResizeDirection = stacked ? GridResizeDirection.Rows : GridResizeDirection.Columns;
        ReviewDetail.BorderThickness = stacked ? new Thickness(0, 1, 0, 0) : new Thickness(1, 0, 0, 0);

        void Place(UIElement element, int index)
        {
            Grid.SetColumn(element, stacked ? 0 : index);
            Grid.SetRow(element, stacked ? index : 0);
        }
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
