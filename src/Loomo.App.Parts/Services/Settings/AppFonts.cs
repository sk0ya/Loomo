using System.IO;
using System.Windows.Media;

namespace sk0ya.Loomo.App.Services;

/// <summary>
/// アプリ UI の等幅フォント。XAML は <c>{DynamicResource MonoFont}</c>（Typography.xaml）、コードは <see cref="Mono"/> を使い、
/// <c>Cascadia Mono</c> を<b>名前だけで指定しない</b>（<c>MonoFontUsageTests</c> が見張る）。
/// 名前で引くと、WPF は Windows のフォントより Windows Terminal のパッケージに入っているほうを選ぶ。そのフォルダー名には
/// 版番号が入るので、Loomo の起動中に Windows Terminal が更新されるとファイルごと消え、以後の描画が
/// FileNotFoundException を投げ続ける（2026-12-27）。Windows のフォントフォルダーのファイルを名指しすれば動かない。
/// </summary>
public static class AppFonts
{
    /// <summary>等幅フォント。Windows に Cascadia Mono が無ければ Consolas。</summary>
    public static FontFamily Mono { get; } =
        new(MonoSource(Environment.GetFolderPath(Environment.SpecialFolder.Fonts)));

    internal static string MonoSource(string fontsFolder)
    {
        var file = Path.Combine(fontsFolder, "CascadiaMono.ttf");
        return File.Exists(file) ? $"{new Uri(file).AbsoluteUri}#Cascadia Mono, Consolas" : "Consolas";
    }
}
