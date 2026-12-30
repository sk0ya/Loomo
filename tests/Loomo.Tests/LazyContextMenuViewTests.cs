using System.Collections;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.App.Views;

namespace sk0ya.Loomo.Tests;

/// <summary>
/// 開くまで作らないメニュー（<see cref="LazyContextMenu"/>）を持つ画面で、作ったメニューの項目が本当に効くか。
/// 置き場所によっては XAML の <c>Click</c> が黙って結線されず、開くのに押しても何も起きないメニューになる。
/// 行のメニューはデータが無くても、行テンプレートを展開すれば確かめられる。
/// </summary>
[Collection(WpfViewTests.Name)]
public sealed class LazyContextMenuViewTests
{
    private readonly WpfViewHost _host;

    public LazyContextMenuViewTests(WpfViewHost host) => _host = host;

    [Theory]
    [InlineData(typeof(FolderTreeView), 2)]
    [InlineData(typeof(FilesColumnView), 1)]
    [InlineData(typeof(TabsView), 1)]
    [InlineData(typeof(DiffSessionView), 1)]
    [InlineData(typeof(WorkItemsView), 1)]
    [InlineData(typeof(GitPanelView), 1)]
    [InlineData(typeof(WorkspaceSwitcherView), 2)]
    public void 項目には押したときの動きが結線されている(Type viewType, int menus)
    {
        _host.Run(() =>
        {
            var view = (FrameworkElement)Activator.CreateInstance(viewType)!;
            var owners = new List<FrameworkElement>();
            Collect(view, owners, new HashSet<object>());

            Assert.Equal(menus, owners.Count);
            foreach (var owner in owners)
            {
                Assert.Null(owner.ContextMenu);
                var leaves = Leaves(LazyContextMenu.Of(owner)!).ToList();
                Assert.NotEmpty(leaves);
                Assert.Empty(leaves.Where(item => !HasClick(item) && !HasCommand(item) && !IsFilledOnOpen(item)).Select(item => item.Header));
            }
        });
    }

    /// <summary>画面と、その中の行テンプレートを展開したものから、メニューを持つ要素を集める。</summary>
    private static void Collect(DependencyObject node, List<FrameworkElement> owners, HashSet<object> seen)
    {
        if (!seen.Add(node)) return;
        if (node is FrameworkElement element)
        {
            if (LazyContextMenu.GetMenu(element) is not null) owners.Add(element);
            foreach (DictionaryEntry entry in element.Resources)
                Expand(entry.Value as DataTemplate);
        }
        if (node is ItemsControl items) Expand(items.ItemTemplate);
        foreach (var child in LogicalTreeHelper.GetChildren(node).OfType<DependencyObject>())
            Collect(child, owners, seen);
        if (node is Visual)
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
                Collect(VisualTreeHelper.GetChild(node, i), owners, seen);

        void Expand(DataTemplate? template)
        {
            if (template is not null && seen.Add(template) && template.LoadContent() is { } content)
                Collect(content, owners, seen);
        }
    }

    private static IEnumerable<MenuItem> Leaves(ItemsControl menu)
        => menu.Items.OfType<MenuItem>().SelectMany(item => item.Items.Count == 0 ? [item] : Leaves(item));

    /// <summary>開いたときに中身を詰める下位メニュー：押せない仮の項目（「探しています…」）か、詰める場所の印だけの項目。</summary>
    private static bool IsFilledOnOpen(MenuItem item)
        => item.ReadLocalValue(UIElement.IsEnabledProperty) is false || item.Tag is "RootSwitchMenu";

    private static bool HasCommand(MenuItem item)
        => item.Command is not null || BindingOperations.IsDataBound(item, MenuItem.CommandProperty);

    private static bool HasClick(MenuItem item)
    {
        var store = typeof(UIElement).GetProperty("EventHandlersStore", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(item);
        return store?.GetType().GetMethod("GetRoutedEventHandlers", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!
            .Invoke(store, [MenuItem.ClickEvent]) is RoutedEventHandlerInfo[] { Length: > 0 };
    }
}
