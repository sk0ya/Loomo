namespace sk0ya.Loomo.Core.Abstractions;

/// <summary>可視 WebView2 ペインのアクティブタブへの操作を抽象化。</summary>
public interface IBrowserService
{
    bool IsAvailable { get; }
    Task<BrowserPageInfo> NavigateAsync(string url, CancellationToken ct);
}

/// <summary>ブラウザの現在ページ情報。</summary>
public sealed record BrowserPageInfo(string Url, string Title);
