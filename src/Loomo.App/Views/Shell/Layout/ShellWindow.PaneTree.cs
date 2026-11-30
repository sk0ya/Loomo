namespace sk0ya.Loomo.App.Views;
/// <summary>ShellWindow: レイアウトツリーの変更操作（ペイン移動・袖からの配置・配置全体の変換）。手順は <see cref="TileLayoutController"/>。
/// ツリーの構築/描画は ShellWindow.PaneLayout.cs、ドラッグ操作は ShellWindow.PaneDrag.cs。</summary>
public partial class ShellWindow {
    private void MovePane(PaneKind source, PaneKind target, DropZone zone, bool span = false)
        => Tiles.Move(source, target, zone, span);
    /// <summary>ペインの配置全体を回す・裏返す・縦横を入れ替える・中身を巡回させる（§24.84）。分割表示のときだけ効く。</summary>
    private void TransformPaneLayout(Func<PaneNode, PaneNode> transform) {
        if (CurrentDisplayMode != DisplayMode.Layout) {
            ToastService.Info("ペインの配置は分割表示のときに変えられます（Ctrl+Shift+T で表示を切り替え）");
            return;
        }
        Tiles.Transform(transform);
    }
    private void PlaceWingPane(PaneKind dragged, PaneKind target, bool center, DropZone? zone, bool span = false)
        => Tiles.Place(dragged, target, center, zone, span);
}
