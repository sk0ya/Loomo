using System.IO;
using System.Text.RegularExpressions;
using System.Windows.Media;
using sk0ya.Loomo.App.Services;

namespace sk0ya.Loomo.Tests;

/// <summary>等幅フォントを名前だけで指定しない（Windows Terminal の更新で消えるファイルを掴むため。<see cref="AppFonts"/>）。</summary>
public sealed class MonoFontUsageTests
{
    [Fact]
    public void WPFの画面はCascadiaを名前で指定しない()
    {
        var src = Path.Combine(RepositoryRoot(), "src");
        var byName = new Regex(@"FontFamily(=|\(|""\s+Value=)\s*""[^""]*Cascadia|<FontFamily[^>]*>[^<]*Cascadia|Typeface\(""[^""]*Cascadia");
        var found = Directory.EnumerateFiles(src, "*.*", SearchOption.AllDirectories)
            .Where(f => f.EndsWith(".xaml", StringComparison.Ordinal) || f.EndsWith(".cs", StringComparison.Ordinal))
            .Where(f => !f.Contains(@"\obj\") && !f.Contains(@"\bin\"))
            .SelectMany(f => File.ReadLines(f).Select((line, i) => (f, line, n: i + 1)))
            .Where(x => byName.IsMatch(x.line))
            .Select(x => $"{Path.GetRelativePath(src, x.f)}:{x.n}")
            .ToList();

        Assert.True(found.Count == 0, "MonoFont / AppFonts.Mono を使う：" + string.Join(", ", found));
    }

    [Fact]
    public void 等幅フォントはWindowsのフォントフォルダーのファイルを使う()
    {
        Assert.True(new Typeface(AppFonts.Mono, System.Windows.FontStyles.Normal, System.Windows.FontWeights.Normal,
            System.Windows.FontStretches.Normal).TryGetGlyphTypeface(out var glyphs));

        var fonts = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
        Assert.StartsWith(fonts, glyphs.FontUri.LocalPath, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Windowsに無ければConsolasにする()
        => Assert.Equal("Consolas", AppFonts.MonoSource(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"))));

    private static string RepositoryRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "sk0ya.Loomo.sln")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException("sk0ya.Loomo.sln");
    }
}
