using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.App.ViewModels;

namespace sk0ya.Loomo.Tests;

public sealed class FilesColumnWidthPolicyTests
{
    private static Dictionary<FilesColumnKey, double> Widths(double name, double available) => FilesColumnWidthPolicy.ComputeAutoWidths(
        new Dictionary<FilesColumnKey, double>
        {
            [FilesColumnKey.Name] = name, [FilesColumnKey.Size] = 70, [FilesColumnKey.Modified] = 130, [FilesColumnKey.Type] = 180,
        },
        [
            new(FilesColumnKey.Name, "名前", 240, false), new(FilesColumnKey.Size, "サイズ", 86, true),
            new(FilesColumnKey.Modified, "更新日時", 124, true), new(FilesColumnKey.Type, "種類", 150, true),
        ], available);

    [Fact]
    public void 狭いときは名前より先に種類を詰める()
    {
        var widths = Widths(name: 400, available: 500);
        Assert.Equal(200, widths[FilesColumnKey.Name]);
        Assert.Equal(100, widths[FilesColumnKey.Type]);
        Assert.Equal(500, widths.Values.Sum());

        Assert.Equal(72, Widths(name: 400, available: 400)[FilesColumnKey.Type]);
    }

    [Theory]
    [InlineData(400, 1000)]   // 広い
    [InlineData(100, 500)]    // 名前が短い
    public void 名前が足りていれば種類はそのまま(double name, double available)
        => Assert.Equal(180, Widths(name, available)[FilesColumnKey.Type]);
}
