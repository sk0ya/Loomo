namespace sk0ya.Loomo.App.Views;

/// <summary>ShellWindow: ペインの右側に添える面（<see cref="PaneSide"/>）の、開く・閉じる・焦点を移す。
/// 中身の組み立ては ShellWindow.TerminalSupport.cs・ShellWindow.BrowserSupport.cs。</summary>
public partial class ShellWindow {
    private PaneSide[]? _paneSides;
    private PaneSide[] PaneSides => _paneSides ??= [CreateTerminalSide(), CreateBrowserSide()];

    private PaneSide? SideOf(PaneKind kind) => Array.Find(PaneSides, side => side.Pane == kind);

    /// <summary>焦点のある右側。閉じていれば null。</summary>
    private PaneSide? FocusedSide => Array.Find(PaneSides, side => side.Model.IsOpen && _focusedRegion == side.Focus);

    /// <summary>幅の割り付けと、ヘッダーのボタン・保存を結ぶ。</summary>
    private void WirePaneSide(PaneSide side, Grid grid, GridSplitter splitter) {
        _ = new PaneSideLayout(side.Model, grid, splitter, side.View);
        side.Model.StateChanged += (_, _) => SaveActiveWorkspaceSnapshot();
    }

    private void WirePaneSideToggle(PaneSide side, System.Windows.Controls.Primitives.ToggleButton toggle) {
        toggle.DataContext = side.Model;
        toggle.Click += (_, _) => {
            // 右側に居たまま閉じたら、打鍵の行き先を本体へ戻す。
            if (!side.Model.IsOpen && _focusedRegion == side.Focus)
                FocusPane(side.Pane);
        };
    }

    /// <summary>ペインを出し、その右側を開いて、焦点を移す。</summary>
    private void ShowPaneSide(PaneKind kind) {
        if (SideOf(kind) is not { } side)
            return;
        EnsurePaneVisibleOrSwapTopLeft(kind);
        side.Model.IsOpen = true;
        FocusPaneSide(side);
    }

    /// <summary>中身は初めて見えたときに作るので、並べ終わってから焦点を移す。</summary>
    private void FocusPaneSide(PaneSide side) => Dispatcher.BeginInvoke(DispatcherPriority.Input, () => {
        if (side.View.IsVisible)
            side.FocusContent();
    });

    /// <summary>焦点が右側にあれば閉じて、本体へ戻る（ペインを閉じるキー）。</summary>
    private bool CloseFocusedSide() {
        if (FocusedSide is not { } side)
            return false;
        side.Model.IsOpen = false;
        FocusPane(side.Pane);
        return true;
    }
}
