using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Threading;
using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;

namespace sk0ya.Loomo.Services.Search;

/// <summary>PDF のページごとのテキストを取り出す（PdfPig）。本文を持たないページは OCR に回せる。</summary>
public static class PdfTextExtractor
{
    /// <summary>1つの PDF で OCR に回すページ数の上限（スキャンの大冊で検索が終わらなくならないように）。</summary>
    public const int MaxOcrPages = 200;

    /// <summary>
    /// ページごとのテキスト。読めない PDF（壊れている・暗号化）は空。ページ単位の失敗はそのページを空にして続ける。
    /// </summary>
    public static IReadOnlyList<string> ExtractPages(string path, CancellationToken ct)
    {
        try
        {
            using var document = PdfDocument.Open(path, new ParsingOptions
            {
                UseLenientParsing = true,
                SkipMissingFonts = true,
            });
            var pages = new List<string>(document.NumberOfPages);
            for (var number = 1; number <= document.NumberOfPages; number++)
            {
                ct.ThrowIfCancellationRequested();
                string text;
                try { text = ContentOrderTextExtractor.GetText(document.GetPage(number)); }
                catch (OperationCanceledException) { throw; }
                catch { text = ""; }
                pages.Add(Normalize(text));
            }
            return pages;
        }
        catch (OperationCanceledException) { throw; }
        catch { return Array.Empty<string>(); }
    }

    /// <summary>
    /// 検索用の行。本文を持たないページ（スキャンした画像だけのページ）は <paramref name="ocr"/> があれば読み取り、
    /// 位置に「(OCR)」を付ける——読み取りは誤ることがあるので、本文由来と見分けられるようにする。
    /// </summary>
    public static IReadOnlyList<DocumentLine> ExtractLines(string path, IPdfPageOcr? ocr, CancellationToken ct)
    {
        var pages = ExtractPages(path, ct);
        var lines = new List<DocumentLine>();
        var ocrPages = 0;
        for (var i = 0; i < pages.Count; i++)
        {
            var number = i + 1;
            var text = pages[i];
            var location = "p." + number.ToString(CultureInfo.InvariantCulture);
            if (string.IsNullOrWhiteSpace(text) && ocr is not null && ocrPages < MaxOcrPages)
            {
                ct.ThrowIfCancellationRequested();
                ocrPages++;
                try { text = Normalize(ocr.Recognize(path, number, ct)); }
                catch (OperationCanceledException) { throw; }
                catch { text = ""; }
                location += " (OCR)";
            }
            foreach (var line in text.Split('\n'))
            {
                var one = DocumentTextCache.OneLine(line);
                if (one.Length > 0)
                    lines.Add(new DocumentLine(number, location, one));
            }
        }
        return lines;
    }

    /// <summary>
    /// 検索しやすい形に整える。PDF は文字を座標で置いているだけなので、取り出すと和文の文字の間に
    /// 空白が挟まることがある（「検 索」）——<b>非 ASCII の文字どうしに挟まれた空白だけ</b>を詰める
    /// （英単語の間の空白は残す）。改行は \n にそろえ、\f は取り除く。OCR の結果も同じ癖があるので通す。
    /// </summary>
    internal static string Normalize(string text)
    {
        if (text.Length == 0)
            return text;
        var source = text.Replace("\r\n", "\n").Replace('\r', '\n').Replace("\f", "");
        var sb = new StringBuilder(source.Length);
        for (var i = 0; i < source.Length; i++)
        {
            var c = source[i];
            if (c == ' ' && sb.Length > 0 && sb[^1] > 0x7F)
            {
                var next = i + 1;
                while (next < source.Length && source[next] == ' ')
                    next++;
                if (next < source.Length && source[next] > 0x7F)
                {
                    i = next - 1;
                    continue;
                }
            }
            sb.Append(c);
        }
        return sb.ToString();
    }
}
