using sk0ya.Loomo.Core.Settings;
namespace sk0ya.Loomo.App.Services;

/// <summary>ブラウザペイン・EditorSupport・切り離しウィンドウが<b>共有する</b> WebView2 プロファイルの置き場所。
/// UserDataFolder が1つ＝ログインも拡張機能も全ペインで1つ、という設計（§21.5.1／§21.5.2）の一次情報はここ。
/// パスを二重に綴らないよう、この下にぶら下がるもの（プレビューページ、CDP ポートの控え）も併せて持つ。</summary>
internal static class WebViewProfile
{
    /// <summary>共有 UserDataFolder。</summary>
    public static string UserDataFolder { get; } = Path.Combine(
        LoomoDataPaths.Roaming, "WebView2");

    /// <summary>
    /// 生成プロパティを渡さずに作る WebView2（Diff の描画・Viewer・切り離しの複製プレビューなど）の UserDataFolder。
    /// 共有プロファイルとは別のフォルダーで、ブラウザ引数も付けない——引数の食い違いで作れなくなることが無いように
    /// （<see cref="WebViewEnvironment"/> の「同一引数」の縛りの外に置く）。
    /// 以前は WebView2 の既定どおり exe の隣（<c>sk0ya.Loomo.App.exe.WebView2\</c>）に書かれ、安定版のアプリのフォルダーに
    /// キャッシュが 10MB ほど溜まっていた。中身はキャッシュだけなので、マシンごとの置き場へ置く。
    /// </summary>
    public static string PlainUserDataFolder { get; } = Path.Combine(LoomoDataPaths.Local, "WebView2-plain");

    /// <summary>EditorSupport の一時ページを置くフォルダー（仮想ホストで公開する）。</summary>
    public static string PreviewPageFolder { get; } = Path.Combine(UserDataFolder, "preview-page");

    /// <summary>先行インスタンスが選んだ CDP ポートの控え（<see cref="WebViewDebugPort"/>）。
    /// プロファイルと寿命を揃えたいので UserDataFolder の隣に置く。</summary>
    public static string DebugPortRecord { get; } = Path.Combine(UserDataFolder, "debug-port");
}
