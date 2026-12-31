using System.Windows;
using System.Windows.Controls;
using sk0ya.Loomo.App.Services;

namespace sk0ya.Loomo.Tests;

public sealed class MenuRowTests
{
    [Fact]
    public void 中身の無い下位メニューと余る区切り線は出さない() => TestDispatcher.Run(() =>
    {
        var menu = new ContextMenu();
        MenuRow row = new("押せる", () => { });

        Assert.False(MenuRow.Fill(menu, [MenuRow.Separator, MenuRow.Group("空"), MenuRow.Group("空", null, MenuRow.Separator), null]));
        Assert.True(MenuRow.Fill(menu, [MenuRow.Separator, row, MenuRow.Separator, MenuRow.Group("空"), MenuRow.Separator, row, MenuRow.Separator]));

        Assert.Equal(3, menu.Items.Count);
        Assert.IsType<Separator>(menu.Items[1]);
        return Task.CompletedTask;
    });

    [Fact]
    public void 後から分かる項目は_見つかるまで親ごと隠しておく() => TestDispatcher.Run(async () =>
    {
        var found = new TaskCompletionSource<MenuRow?[]>();
        var menu = new ContextMenu();
        MenuRow.Fill(menu, [MenuRow.Group("ピン留め", MenuRow.Later(() => found.Task))]);
        var group = Assert.IsType<MenuItem>(Assert.Single(menu.Items));
        Assert.Equal(Visibility.Collapsed, group.Visibility);

        found.SetResult([null, new("クイックアクセスにピン留め", () => { })]);
        await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);

        Assert.Equal(Visibility.Visible, group.Visibility);
        Assert.Equal("クイックアクセスにピン留め", ((MenuItem)group.Items[1]).Header);
    });
}
