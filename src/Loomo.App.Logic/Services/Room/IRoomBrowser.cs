namespace sk0ya.Loomo.App.Services;

/// <summary>部屋のブラウザペイン（窓口）。実体は ShellWindow。</summary>
internal interface IRoomBrowser
{
    /// <summary>ブラウザペインで開く（ペインを見えるようにする）。<paramref name="title"/> はタブの仮の見出し。</summary>
    Task OpenUrlAsync(string url, string? title = null);

    /// <summary>ブラウザペインの新しいタブで開いて前に出す。</summary>
    Task OpenInNewTabAsync(string url);
}
