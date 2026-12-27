using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.App.Views;

namespace sk0ya.Loomo.Tests;

/// <summary>画面の <c>{DynamicResource MonoFont}</c> が、名指しした等幅フォントに行き着く（<see cref="AppFonts"/>）。</summary>
[Collection(WpfViewTests.Name)]
public sealed class MonoFontResourceTests(WpfViewHost host)
{
    [Fact]
    public void 覗き窓は共通の等幅フォントを使う() => host.Run(() =>
    {
        Assert.Same(AppFonts.Mono, Application.Current.FindResource("MonoFont"));

        var screen = Assert.IsType<TextBox>(new TerminalPeekView().FindName("ScreenBox"));
        Assert.Equal(AppFonts.Mono.Source, screen.FontFamily.Source);
    });
}
