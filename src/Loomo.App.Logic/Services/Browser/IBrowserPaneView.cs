namespace sk0ya.Loomo.App.Services;

/// <summary>ブラウザペインの部屋の側（実体は ShellWindow）。軌跡と切り離した窓だけ。</summary>
internal interface IBrowserPaneView
{
    /// <summary>見ているページを軌跡（§27）へ残す。</summary>
    /// <param name="redirectFrom">転送されて来たときの元の URL（転送元の点を差し替える）。</param>
    void RecordTrail(string? url, string? title, string? redirectFrom);
    /// <summary>その URL を切り離した窓で開く。</summary>
    void OpenUrlInDetachedWindow(string url);
}
