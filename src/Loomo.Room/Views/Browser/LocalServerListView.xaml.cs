using System.Windows;
using System.Windows.Controls;
using sk0ya.Loomo.App.ViewModels;

namespace sk0ya.Loomo.App.Views;

/// <summary>新しいタブに並べる、動いているローカルのサーバー（§41.15）。DataContext は <see cref="ViewModels.LocalServerListViewModel"/>。</summary>
public partial class LocalServerListView : UserControl
{
    public LocalServerListView(LocalServerListViewModel model)
    {
        InitializeComponent();
        DataContext = model;
        model.SelectionMoved += row => (List.ItemContainerGenerator.ContainerFromItem(row) as FrameworkElement)?.BringIntoView();
    }
}
