using System.Windows.Controls;
using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.App.Views;

namespace sk0ya.Loomo.Tests;

/// <summary>TABS の「＋」・空いている所・グループの見出しで出す「新しい…」のメニュー（§26.2.2）。</summary>
[Collection(WpfViewTests.Name)]
public sealed class TabsNewMenuTests(WpfViewHost host)
{
    [Fact]
    public void 種別を決めずに開くと第一階層は4つ()
        => host.Run(() =>
        {
            var menu = Menu(null);

            Assert.Equal(["エディタ", "ブラウザ", "ターミナル", "新しい Viewer…（パスを指定して開く）"], Headers(menu));
            Assert.Equal([2, 1, 2, 0], menu.Items.OfType<MenuItem>().Select(item => item.Items.Count));
        });

    [Theory]
    [InlineData(TabEntryKind.Editor, 2)]
    [InlineData(TabEntryKind.Browser, 1)]
    [InlineData(TabEntryKind.Terminal, 2)]
    [InlineData(TabEntryKind.Viewer, 1)]
    public void 見出しから開くとその種別の中身を直接並べる(TabEntryKind kind, int count)
        => host.Run(() =>
        {
            var items = Menu(kind).Items.OfType<MenuItem>().ToList();

            Assert.Equal(count, items.Count);
            Assert.All(items, item => Assert.NotNull(item.Command));
            Assert.Equal(kind, items[0].CommandParameter);
        });

    private static ContextMenu Menu(TabEntryKind? kind)
    {
        var view = new TabsView { DataContext = new TabsViewModel() };
        view.FillNewTabMenu(kind);
        return view.NewTabMenu;
    }

    private static IEnumerable<string?> Headers(ItemsControl menu) => menu.Items.OfType<MenuItem>().Select(item => item.Header as string);
}
