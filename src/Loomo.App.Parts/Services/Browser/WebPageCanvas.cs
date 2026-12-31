namespace sk0ya.Loomo.App.Services;

/// <summary>背景色を書いていないページの下に見える地の色。普通のブラウザと同じ白にする——ページの文字は既定で黒なので、
/// 暗い地のままだと黒地に黒い文字になる。Loomo が作るページは自分で背景を塗るので、読み込みの間に白く光らない暗い地のままにする。</summary>
public static class WebPageCanvas
{
    public static readonly System.Drawing.Color Dark = System.Drawing.Color.FromArgb(0x1E, 0x1E, 0x1E);

    public static System.Drawing.Color For(string? source)
        => IsOutsidePage(source) ? System.Drawing.Color.White : Dark;

    private static bool IsOutsidePage(string? source)
    {
        // about:（空のタブ・NavigateToString）と data: は Loomo が中身を書いている。
        if (!Uri.TryCreate(source, UriKind.Absolute, out var uri) || uri.Scheme is "about" or "data")
            return false;
        return !(uri.Host is MarkdownRenderer.PreviewVirtualHost or MarkdownRenderer.AssetsVirtualHost or MarkdownRenderer.PageVirtualHost
                 || uri.Host.EndsWith(sk0ya.Loomo.Core.Viewers.ViewerUrl.HostSuffix, StringComparison.OrdinalIgnoreCase));
    }
}
