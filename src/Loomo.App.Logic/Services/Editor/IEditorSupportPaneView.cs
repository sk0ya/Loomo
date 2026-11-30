using Microsoft.Web.WebView2.Core;
using sk0ya.Loomo.Core.Files;

namespace sk0ya.Loomo.App.Services;

/// <summary>EditorSupport ペインの部屋の側（実体は ShellWindow）。ペインを出す場所・見えているか・切り離した複製など、部屋の配置に関わることだけ。</summary>
internal interface IEditorSupportPaneView
{
    /// <summary>ペインが画面に出ているか（ドックなら出ている面か、タイルなら見えている葉か）。</summary>
    bool IsPaneShown { get; }
    /// <summary>ペインが袖のミニチュア（サムネイル）としてだけ出ているか。そのときは描かない。</summary>
    bool IsInThumbnail { get; }
    /// <summary>ペインを出す（ドックはその領域へ、タイルは Editor の右隣へ）。</summary>
    void ShowPane();
    /// <summary>Editor のペインを出す（ドックで畳んであれば出す）。</summary>
    void ShowEditorPane();
    /// <summary>切り離した窓に出している EditorSupport の複製。</summary>
    IEnumerable<DetachedEditorSupportView> Mirrors { get; }
    /// <summary>そのタブをプレビューしたことを軌跡へ残す。</summary>
    void RecordTrailPreview(EditorTab tab);
    /// <summary>袖のカード用にページの見た目を撮る。</summary>
    Task CaptureThumbnailAsync();
    /// <summary>コードのアウトラインの見た目を作る。</summary>
    ICodeOutlineView CreateOutlineView();
    /// <summary>ブラウザの新しいタブにページを出す。<paramref name="configure"/> は読み込む前に呼ぶ（仮想ホストの割り当てなど）。</summary>
    Task OpenPageInBrowserAsync(string pageUrl, string title, Action<CoreWebView2> configure);
    /// <summary>リンクの宛先を切り離した窓で開く。</summary>
    void OpenLinkInDetachedWindow(LinkOpenTarget target);
}
