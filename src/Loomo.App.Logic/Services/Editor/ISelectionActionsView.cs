using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.Core.Files;
using sk0ya.Loomo.Core.Markdown;

namespace sk0ya.Loomo.App.Services;

/// <summary>右クリックの項目が部屋に頼むこと（実体は ShellWindow）。表の編集ダイアログ・Viewer・切り離した窓・デバッガ。</summary>
internal interface ISelectionActionsView
{
    /// <summary>Markdown の表を表の形で編集する。キャンセルなら null。</summary>
    IReadOnlyList<IReadOnlyList<string>>? EditMarkdownTable(MarkdownTableRegion region);
    /// <summary>新しい Markdown の表を表の形で作る。キャンセルなら null。</summary>
    IReadOnlyList<IReadOnlyList<string>>? InsertMarkdownTable();
    /// <summary>そのパスを Viewer ペインで開く（§44.2）。</summary>
    void OpenPathInViewer(string path);
    /// <summary>リンクの宛先を切り離した窓で開く。</summary>
    void OpenLinkInDetachedWindow(LinkOpenTarget target);
    /// <summary>そのファイルを受け持つデバッガ（.NET か TS か）。</summary>
    DebugManagerViewModelBase DebugManagerFor(string? path);
}
