using System.Windows;
using sk0ya.Loomo.App.Layout;
using sk0ya.Loomo.App.Services;

namespace sk0ya.Loomo.App.Detach;

/// <summary>
/// <see cref="DetachedWindowManager"/> が切り離しウィンドウ（実体は DetachedPaneWindow）に求めること。
/// 窓としての操作（前面化・位置・表示状態・ハンドル）は <see cref="Window"/> で、タブの出し入れ・結合の案内・
/// 置き場所はここのメンバーで行う。窓の生成はマネージャーが受け取る関数に任せる（このアセンブリはビューを知らない）。
/// 窓からマネージャーへの知らせ（閉じた・ドラッグの開始と終了）は、窓が自分をこの型で渡す。
/// </summary>
internal interface IDetachedPaneWindow
{
    /// <summary>窓そのもの。</summary>
    Window Window { get; }

    /// <summary>載っている項目（タブの並び順）。</summary>
    IEnumerable<DetachedItem> Items { get; }

    int ItemCount { get; }

    bool Contains(DetachedItem item);

    /// <summary>タブとして足し、アクティブにする。</summary>
    void AddItem(DetachedItem item);

    /// <summary>タブを外す。最後の 1 枚を外すと窓を閉じる。<paramref name="dispose"/> が false なら中身は生かしたまま（載せ替え用）。</summary>
    void RemoveItem(DetachedItem item, bool dispose);

    void SetActive(DetachedItem item);

    void RestoreActiveIndex(int index);

    /// <summary>保存しておいたタイル表示（§24.132）を戻す。並べていなければ null。</summary>
    void RestoreTiles(ViewportNodeSnapshot? layout);

    /// <summary>常に手前（タイトルバーのピン・§24.36）。</summary>
    void SetTopmost(bool topmost);

    /// <summary>ドラッグ中に「離せばここへ入る」案内を出す／消す。</summary>
    void SetMergeTarget(bool enabled);

    /// <summary>窓ごとのドラッグで、元の窓に「結合する」案内を出す／消す。</summary>
    void SetMergeSourceHint(bool enabled);

    /// <summary>焦点を奪わずに出した窓を、人が触るまで非アクティブのまま保つ。</summary>
    void HoldActivationUntilTouched();

    void PlaceAtStartup(ShellWindowPlacement placement);

    ShellWindowPlacement? CapturePlacement();

    DetachedWindowSnapshot Capture(Func<DetachedItem, DetachedItemSnapshot?> captureItem);

    /// <summary>窓を閉じ、載っている項目をすべて破棄する（アプリ終了時）。</summary>
    void CloseAndDisposeItems();
}
