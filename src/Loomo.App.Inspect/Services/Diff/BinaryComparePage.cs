using System.Globalization;
using System.Net;
using System.Text;

namespace sk0ya.Loomo.App.Services;

/// <summary>テキストとして読めないが、見せ方のあるファイルの種類（§24.116）。</summary>
public enum BinaryPreviewKind
{
    None,
    Image,
    Pdf,
}

/// <summary>左右の片側。<paramref name="Url"/> が null なら出せない側で、<paramref name="Missing"/> がその理由。
/// <paramref name="Bytes"/> は見出しに添える大きさ（分からなければ null）。
/// <paramref name="Absent"/> はその版にファイルが<b>無い</b>（追加・削除）こと。大きすぎる・読めないとは分ける——
/// 無い側は並べずに、ある側だけを全幅で出す（§24.117）。</summary>
public sealed record BinaryCompareSide(
    string Title, string? Url, string? Missing = null, long? Bytes = null, bool Absent = false);

/// <summary>ページの色と文字の大きさ。WebView2 の中ではテーマの資源を引けないので、組み立てる側が今のテーマから写して渡す。</summary>
public sealed record BinaryComparePalette(string Background, string Foreground, string Dim, string Border, double FontPx);

/// <summary>
/// 画像・PDF の変更を、前の版と後の版で左右に並べるページ（§24.116・VS Code 1.149 の PDF の比較）。
/// Markdown の描画表示（§24.10）と同じ WebView2 の器に載せる。ファイルそのものは <c>preview.loomo</c> の
/// 仮想ホストから読む（組み立てる側が一時フォルダーへ写して対応づける）。
/// <para>画像は<b>両側を同じ倍率で</b>縮める（片方だけ大きく見えると、大きさが変わったのか表示の都合か見分けられない）。
/// 等倍より大きくはしない。PDF は WebView2 の PDF 表示を左右に 1 つずつ置き、ページ送り・拡大は各側で。</para>
/// </summary>
public static class BinaryComparePage
{
    /// <summary>1 つの側で扱う大きさの上限。超えたら並べずに理由を出す。</summary>
    public const long MaxBytes = 64L * 1024 * 1024;

    private static readonly string[] ImageExtensions = [".png", ".jpg", ".jpeg", ".gif", ".bmp", ".ico", ".webp"];

    public static BinaryPreviewKind KindOf(string? path)
    {
        var extension = System.IO.Path.GetExtension(path ?? "").ToLowerInvariant();
        if (extension == ".pdf") return BinaryPreviewKind.Pdf;
        return Array.IndexOf(ImageExtensions, extension) >= 0 ? BinaryPreviewKind.Image : BinaryPreviewKind.None;
    }

    public static string Build(BinaryPreviewKind kind, BinaryCompareSide left, BinaryCompareSide right, BinaryComparePalette palette)
    {
        var html = new StringBuilder();
        html.Append("<!DOCTYPE html><html lang=\"ja\"><head><meta charset=\"utf-8\"><style>")
            .Append("html,body{margin:0;height:100%;overflow:hidden;background:").Append(palette.Background)
            .Append(";color:").Append(palette.Foreground)
            .Append(";font-family:'Segoe UI','Yu Gothic UI','Meiryo UI',sans-serif;font-size:")
            .Append(palette.FontPx.ToString("0.#", CultureInfo.InvariantCulture)).Append("px}")
            .Append(".wrap{display:flex;height:100%}")
            .Append(".side{flex:1 1 0;min-width:0;display:flex;flex-direction:column;border-right:1px solid ").Append(palette.Border).Append('}')
            .Append(".side:last-child{border-right:none}")
            .Append(".head{padding:5px 10px;border-bottom:1px solid ").Append(palette.Border)
            .Append(";white-space:nowrap;overflow:hidden;text-overflow:ellipsis}")
            .Append(".title{font-weight:600}.meta{color:").Append(palette.Dim).Append(";margin-left:8px}")
            .Append(".body{flex:1 1 0;min-height:0;position:relative;display:flex;align-items:center;justify-content:center;overflow:hidden}")
            .Append(".body iframe{position:absolute;inset:0;width:100%;height:100%;border:0}")
            // 透明な画素が背景色に紛れないよう、市松模様の上に置く
            .Append(".body img{display:block;background-color:#fff;background-image:conic-gradient(#ccc 25%,#fff 0 50%,#ccc 0 75%,#fff 0);")
            .Append("background-size:16px 16px;outline:1px solid ").Append(palette.Border).Append('}')
            .Append(".missing{color:").Append(palette.Dim).Append(";padding:16px;text-align:center;line-height:1.6}")
            .Append("</style></head><body><div class=\"wrap\">");
        // 片方の版に無い（追加・削除）なら、空の半分を並べずにある側だけを全幅で出し、見出しにどちらなのかを書く（§24.117）。
        if (left.Absent && !right.Absent)
            AppendSide(html, kind, right, "r", "追加されたファイル（前の版はありません）");
        else if (right.Absent && !left.Absent)
            AppendSide(html, kind, left, "l", "削除されたファイル（後の版はありません）");
        else
        {
            AppendSide(html, kind, left, "l");
            AppendSide(html, kind, right, "r");
        }
        html.Append("</div>");
        if (kind == BinaryPreviewKind.Image)
            html.Append("<script>").Append(FitImagesScript).Append("</script>");
        html.Append("</body></html>");
        return html.ToString();
    }

    private static void AppendSide(
        StringBuilder html, BinaryPreviewKind kind, BinaryCompareSide side, string id, string? onlyNote = null)
    {
        var tooltip = onlyNote is null ? side.Title : $"{onlyNote}・{side.Title}";
        html.Append("<section class=\"side\"><div class=\"head\" title=\"").Append(Encode(tooltip)).Append("\">");
        if (onlyNote is not null)
            html.Append("<span class=\"title\">").Append(Encode(onlyNote)).Append("</span><span class=\"meta\">");
        else
            html.Append("<span class=\"title\">");
        html.Append(Encode(side.Title)).Append("</span>")
            .Append("<span class=\"meta\" id=\"meta-").Append(id).Append("\">");
        if (side.Bytes is { } bytes) html.Append(Encode(FormatBytes(bytes)));
        html.Append("</span><span class=\"meta\" id=\"scale-").Append(id).Append("\"></span></div><div class=\"body\">");
        if (side.Url is not { } url)
            html.Append("<div class=\"missing\">").Append(Encode(side.Missing ?? "この版にはありません")).Append("</div>");
        else if (kind == BinaryPreviewKind.Pdf)
            html.Append("<iframe src=\"").Append(Encode(url)).Append("\" title=\"").Append(Encode(side.Title)).Append("\"></iframe>");
        else
            html.Append("<img src=\"").Append(Encode(url)).Append("\" alt=\"").Append(Encode(side.Title))
                .Append("\" data-side=\"").Append(id).Append("\">");
        html.Append("</div></section>");
    }

    /// <summary>読み込めた画像の大きさを見出しに足し、両側に同じ倍率（収まる最大・等倍まで）を当てる。窓の大きさが変われば当て直す。
    /// 読めなかった画像は理由の文に置き換える（黙って壊れた絵の印を出さない）。</summary>
    private const string FitImagesScript = """
        (function () {
          const images = Array.from(document.querySelectorAll('img[data-side]'));
          function fit() {
            const ready = images.filter(i => i.naturalWidth > 0);
            let scale = 1;
            for (const i of ready) {
              const box = i.parentElement;
              scale = Math.min(scale, (box.clientWidth - 16) / i.naturalWidth, (box.clientHeight - 16) / i.naturalHeight);
            }
            scale = Math.max(scale, 0.01);
            for (const i of ready) {
              i.style.width = Math.max(1, Math.round(i.naturalWidth * scale)) + 'px';
              i.style.height = Math.max(1, Math.round(i.naturalHeight * scale)) + 'px';
              document.getElementById('scale-' + i.dataset.side).textContent = scale < 1 ? Math.round(scale * 100) + '%' : '';
            }
          }
          for (const i of images) {
            const done = () => {
              const meta = document.getElementById('meta-' + i.dataset.side);
              meta.textContent = (meta.textContent ? meta.textContent + '・' : '') + i.naturalWidth + '×' + i.naturalHeight;
              fit();
            };
            if (i.complete && i.naturalWidth > 0) done(); else i.addEventListener('load', done);
            i.addEventListener('error', () => {
              const note = document.createElement('div');
              note.className = 'missing';
              note.textContent = '画像として読めませんでした（壊れているか、この形式を表示できません）';
              i.replaceWith(note);
              fit();
            });
          }
          window.addEventListener('resize', fit);
        })();
        """;

    internal static string FormatBytes(long bytes) => bytes switch
    {
        < 1024 => $"{bytes} B",
        < 1024 * 1024 => $"{bytes / 1024.0:0.#} KB",
        _ => $"{bytes / (1024.0 * 1024):0.#} MB",
    };

    private static string Encode(string text) => WebUtility.HtmlEncode(text);
}
