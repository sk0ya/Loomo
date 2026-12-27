using System.Windows.Media;
using sk0ya.Loomo.App.Services;

namespace sk0ya.Loomo.Tests;

public sealed class EditorSyntaxColorsTests
{
    private static readonly Color Dracula = Color.FromRgb(0x28, 0x2A, 0x36);
    private static readonly Color LightSurface = Color.FromRgb(0xF3, 0xF3, 0xF3);
    private static readonly Color DarkSurface = Color.FromRgb(0x25, 0x25, 0x26);
    private static readonly Color Yellow = Color.FromRgb(0xF1, 0xFA, 0x8C);

    [Fact]
    public void 暗い配色の黄色は_明るい地の上では色相を保って暗くする()
    {
        var color = EditorSyntaxColors.Readable(Yellow, Dracula, LightSurface);

        Assert.True(ThemeManager.Contrast(color, LightSurface) >= 6.0);
        Assert.True(color.G >= color.R && color.R > color.B);
    }

    [Fact]
    public void 明るい配色の濃い青は_暗い地の上では明るくする()
    {
        var color = EditorSyntaxColors.Readable(Color.FromRgb(0, 0, 0xA0), Colors.White, DarkSurface);

        Assert.True(ThemeManager.Contrast(color, DarkSurface) >= 6.0);
        Assert.True(color.B > color.R);
    }

    [Fact]
    public void 明暗が同じなら_淡いコメントの色もエディタと同じまま()
    {
        var comment = Color.FromRgb(0x62, 0x72, 0xA4);
        Assert.Equal(comment, EditorSyntaxColors.Readable(comment, Dracula, DarkSurface));
    }
}
