namespace sk0ya.Loomo.App.Services;

/// <summary>部屋のブラウザペイン（窓口）。実体は ShellWindow。</summary>
internal interface IRoomBrowser
{
    /// <summary>ブラウザペインで開く（ペインを見えるようにする）。<paramref name="title"/> はタブの仮の見出し。</summary>
    Task OpenUrlAsync(string url, string? title = null);

    /// <summary>ブラウザペインの新しいタブで開いて前に出す。</summary>
    Task OpenInNewTabAsync(string url);

    /// <summary>ブラウザペインの新しいタブで開く。前に出ているページはそのまま（人が見ているページを置き換えない）。</summary>
    Task OpenInBackgroundTabAsync(string url);

    /// <summary>いまのワークスペースのタブ（並び順）。</summary>
    IReadOnlyList<BrowserTab> Tabs { get; }

    /// <summary>そのタブを閉じる。</summary>
    Task CloseAsync(Guid tabId);

    /// <summary>ブラウザのプロファイル（Cookie・拡張機能の置き場）。タブが無ければ null。必要ならタブを実体化して待つ。</summary>
    Task<Microsoft.Web.WebView2.Core.CoreWebView2Profile?> EnsureProfileAsync();

    /// <summary>前に出ているタブ（無ければ null）。</summary>
    BrowserTab? ActiveTab { get; }

    /// <summary>前に出ているタブのページ（まだ無ければ null）。</summary>
    Microsoft.Web.WebView2.Core.CoreWebView2? ActivePage { get; }
}
