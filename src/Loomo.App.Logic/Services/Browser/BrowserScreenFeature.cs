using Microsoft.Web.WebView2.Core;
using System.IO;
using System.Windows.Media.Imaging;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.App.ViewModels;

namespace sk0ya.Loomo.App.Services;

/// <summary>
/// ブラウザの画面を Claude Code へ（§24.110）。写して印を描き込み、手元の一時ファイルとして渡す。
/// </summary>
internal sealed partial class BrowserScreenFeature
{
    private readonly ClaudeInputSender ClaudeInput;
    private readonly BrowserSupportViewModel _browserSupport;
    private readonly IRoomWindow window;

    private readonly Action<BitmapSource, Func<byte[], Task<string?>>> showMarkup;
    private readonly IRoomBrowser browser;

    /// <param name="showMarkup">撮った画面に印を描き込む窓を出す（描き終えたら PNG を渡す）。</param>
    public BrowserScreenFeature(Action<BitmapSource, Func<byte[], Task<string?>>> showMarkup, IRoomBrowser browser, ClaudeInputSender claudeInput, BrowserSupportViewModel browsersupport, IRoomWindow window)
    {
        this.showMarkup = showMarkup;
        this.browser = browser;
        ClaudeInput = claudeInput;
        _browserSupport = browsersupport;
        this.window = window;
    }


    /// <summary>ブラウザペインに見えている画面を撮り、印を付けて Claude Code へ渡す（§24.110 の 1）。
    /// 渡し方は §24.3.1 と同じ「一時ファイル＋@参照」（送信はしない）。入口はページの右クリック ▸ Loomo とパレット。</summary>
    /// <summary>右クリックに「この画面を Claude Code へ渡す…」を出すか。Claude Code が動いているタブがあるときだけ。</summary>
    public Action? BrowserScreenToClaudeAction()
        => ClaudeInput.ClaudeTab() is null ? null : () => _ = HandBrowserScreenToClaudeAsync();

    public async Task HandBrowserScreenToClaudeAsync() {
        if (ClaudeInput.ClaudeTab() is null) {
            ReportBrowserScreenProblem("Claude Code が動いているターミナルがありません。ターミナルで claude を起動してください。");
            return;
        }
        if (browser.ActivePage is not { } core) {
            ReportBrowserScreenProblem("画面を撮れませんでした（ブラウザのページがまだ開いていません）。");
            return;
        }
        BitmapSource screen;
        try {
            screen = await CaptureBrowserScreenAsync(core);
        }
        catch (Exception ex) {
            ReportBrowserScreenProblem($"画面を撮れませんでした: {ex.Message}");
            return;
        }
        showMarkup(screen, png => ClaudeInput.HandFileAsync("browser-screen.png", path => File.WriteAllBytesAsync(path, png)));
    }

    /// <summary>撮る前に止まった理由。パレットから呼ぶとブラウザサポートの欄が見えていないことがあるので、トーストにも出す。</summary>
    private void ReportBrowserScreenProblem(string message) {
        _browserSupport.ReportStatus(message);
        ToastService.Error(message);
    }

    /// <summary>見えている範囲を PNG で撮って、画素の大きさのまま読み込む（ストリームを閉じても使えるよう OnLoad で）。</summary>
    private static async Task<BitmapSource> CaptureBrowserScreenAsync(CoreWebView2 core) {
        using var stream = new MemoryStream();
        await core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, stream);
        stream.Position = 0;
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.StreamSource = stream;
        image.EndInit();
        image.Freeze();
        return image;
    }
}
