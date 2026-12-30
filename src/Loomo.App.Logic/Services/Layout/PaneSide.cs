using sk0ya.Loomo.App.ViewModels;

namespace sk0ya.Loomo.App.Services;

/// <summary>ペインの右側に添える面の 1 つ（ターミナルサポート §39.6.1・ブラウザサポート §41.1.1）。
/// 焦点の移動・閉じる・幅の変更は、どのペインの右側でもこれを見て同じに扱う。</summary>
/// <param name="Focus">焦点の位置としての右側。ペインは本体と同じで、ビューポートの ID だけで見分ける。</param>
/// <param name="Main">左に残る本体の置き場。</param>
/// <param name="View">右側の面。</param>
/// <param name="FocusContent">右側の中身へ焦点を当てる。</param>
internal sealed record PaneSide(PaneFocusTarget Focus, PaneSideViewModel Model, FrameworkElement Main, FrameworkElement View, Action FocusContent)
{
    public PaneKind Pane => Focus.Pane!.Value;
}
