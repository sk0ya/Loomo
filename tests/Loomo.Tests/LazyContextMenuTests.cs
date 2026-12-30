using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using sk0ya.Loomo.App.Services;

namespace sk0ya.Loomo.Tests;

/// <summary>右クリックメニューを開くまで作らない仕組み（<see cref="LazyContextMenu"/>、§31.22）。</summary>
[Collection(WpfViewTests.Name)]
public sealed class LazyContextMenuTests
{
    private readonly WpfViewHost _host;

    public LazyContextMenuTests(WpfViewHost host) => _host = host;

    /// <summary>WPF が「どの要素のメニューを開くか」を決めるより先に作れていること。順番が逆だと右クリックが無反応になる。</summary>
    [Fact]
    public void 開く直前に作ったメニューを標準の流れがその要素のものとして拾う()
    {
        _host.Run(() =>
        {
            var row = Row();
            LazyContextMenu.SetMenu(row, Template());
            Assert.True(LazyContextMenu.Has(row));
            Assert.Null(row.ContextMenu);

            Assert.Same(row, RaiseOpening(row));

            Assert.Equal("開く", Assert.IsType<MenuItem>(Assert.Single(row.ContextMenu!.Items)).Header);
        });
    }

    [Fact]
    public void 作るのは一度だけで行ごとに別の実体になる()
    {
        _host.Run(() =>
        {
            var template = Template();
            Border first = Row(), second = Row();
            LazyContextMenu.SetMenu(first, template);
            LazyContextMenu.SetMenu(second, template);

            var menu = LazyContextMenu.Of(first);
            RaiseOpening(first);

            Assert.Same(menu, first.ContextMenu);
            Assert.NotSame(menu, LazyContextMenu.Of(second));
        });
    }

    [Fact]
    public void メニューを持たない要素には何も付けない()
    {
        _host.Run(() =>
        {
            var row = Row();
            Assert.False(LazyContextMenu.Has(row));
            Assert.Null(RaiseOpening(row));
            Assert.Null(LazyContextMenu.Of(row));
        });
    }

    private static Border Row() => new();

    private static DataTemplate Template() => (DataTemplate)XamlReader.Parse(
        """
        <DataTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
            <ContextMenu><MenuItem Header="開く" /></ContextMenu>
        </DataTemplate>
        """);

    /// <summary>右クリックと同じイベントを流し、WPF がメニューを開く相手に選んだ要素を返す（公開の入口が無いので内部を使う）。</summary>
    private static object? RaiseOpening(UIElement row)
    {
        // イベントを受けて相手を決めるクラスハンドラーは PopupControlService の生成時に登録される。
        _ = typeof(FrameworkElement).GetProperty("PopupControlService", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null);
        const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        var args = (ContextMenuEventArgs)Activator.CreateInstance(
            typeof(ContextMenuEventArgs), Any, null, [row, true, 0d, 0d], null)!;
        row.RaiseEvent(args);
        return typeof(ContextMenuEventArgs).GetProperty("TargetElement", Any)!.GetValue(args);
    }
}
