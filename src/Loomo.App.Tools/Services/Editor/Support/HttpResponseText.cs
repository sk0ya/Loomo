using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.Core.Http;

namespace sk0ya.Loomo.App.Services;

/// <summary>.http の応答の文と、前の応答との比べ方（純関数・§24.30）。</summary>
public static class HttpResponseText
{
    /// <summary>応答の添え書き（「123 ms · 4.2 KB · HTTP/1.1 · 14:03:21」）。</summary>
    public static string Meta(HttpExchangeResult r)
        => string.Join(" · ", new[]
        {
            $"{r.Elapsed.TotalMilliseconds:0} ms",
            r.StatusCode is null ? null : HttpRequestRunner.FormatSize(r.BodyBytes),
            r.HttpVersion,
            // 前回の起動から戻した応答（§24.30.2）は日付まで出す——いつの答えかが一目で分かるように。
            r.StartedAt.ToLocalTime().Date == DateTime.Today ? r.StartedAt.ToString("HH:mm:ss") : r.StartedAt.ToString("M/d HH:mm:ss"),
        }.Where(p => !string.IsNullOrEmpty(p)));

    /// <summary>比べる左右（純粋）。題は「前 14:03 200 OK」「最後 14:10 500 Internal Server Error」。</summary>
    public static DiffComparison Comparison(HttpExchangeResult previous, HttpExchangeResult latest)
        => new(SideTitle("前", previous), CompareText(previous), SideTitle("最後", latest), CompareText(latest))
        {
            Label = $"{latest.Request.Method} {latest.Request.Url}",
        };

    private static string SideTitle(string label, HttpExchangeResult result)
        => $"{label} {result.StartedAt.ToLocalTime():M/d HH:mm:ss} {result.StatusLine}";

    private static string CompareText(HttpExchangeResult result)
        => $"{result.StatusLine}\n\n{Formatted(result)}";

    /// <summary>出典の1行（「GET https://api/x → 200 OK · 10/18 14:03」）。</summary>
    public static string MaterialTitle(HttpExchangeResult result)
        => $"{result.Request.Method} {result.Request.Url} → {result.StatusLine} · {result.StartedAt:M/d HH:mm}";

    /// <summary>整形した本文の全文（表示は切り詰めることがあるので、こちらは整形し直す）。</summary>
    public static string Formatted(HttpExchangeResult result)
        => result.IsBinary ? result.DisplayBody : HttpRequestRunner.Pretty(result.BodyText, result.ContentType);

    public static string HeadersText(HttpExchangeResult result)
        => string.Join("\n", result.Headers.Select(h => $"{h.Key}: {h.Value}"));
}
