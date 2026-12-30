namespace sk0ya.Loomo.App.Services;

/// <summary>
/// 検索の画面の開け閉めと大きさ（§21.6.4）。部屋の右上に重ね、後ろのペインの並びには触らない。
/// 閉じても語と結果は残る（中身は <see cref="ViewModels.SearchPanelViewModel"/> が持つ）。
/// </summary>
/// <param name="overlay">部屋全体を覆う透明な面（よそを押したら閉じるため）。</param>
/// <param name="box">その中の、検索の画面。</param>
/// <param name="focusQuery">入力欄（残したタブを見ているときは結果）へ焦点を移す。</param>
/// <param name="focusResults">結果へ焦点を移す。</param>
/// <param name="refocus">閉じた後、元のペインへ焦点を戻す。</param>
internal sealed class SearchOverlay(FrameworkElement overlay, FrameworkElement box,
    Action focusQuery, Action focusResults, Action refocus)
{
    private const double Edge = 12;

    public bool IsOpen => overlay.Visibility == Visibility.Visible;

    public void Show()
    {
        overlay.Visibility = Visibility.Visible;
        UpdateSize(overlay.ActualWidth, overlay.ActualHeight);
        focusQuery();
    }

    public void Close(bool refocusPane)
    {
        if (!IsOpen)
            return;
        overlay.Visibility = Visibility.Collapsed;
        if (refocusPane)
            refocus();
    }

    public void FocusResults() => focusResults();

    /// <summary>検索の画面を出している間に効かせるコマンドか。パレットの中だけの Tab（探し方の切り替え）は、欄から欄への移動に残す。</summary>
    internal static bool Accepts(string commandId)
        => commandId is not ("palette.nextScope" or "palette.previousScope")
            && (commandId is "pane.search" || commandId.StartsWith("search.", StringComparison.Ordinal)
                || commandId.StartsWith("palette.", StringComparison.Ordinal));

    /// <summary>後ろに出る一致の行が読めるよう、部屋の半分ほどに留める。狭い部屋では部屋の幅に収める。</summary>
    public void UpdateSize(double width, double height)
    {
        if (width <= 0 || height <= 0)
            return;
        (box.Width, box.Height) = SizeFor(width, height);
    }

    internal static (double Width, double Height) SizeFor(double width, double height)
        => (Math.Max(0, Math.Min(Math.Clamp(width * 0.45, 560, 860), width - Edge * 2)),
            Math.Max(0, Math.Min(Math.Max(height * 0.75, 360), height - Edge * 2)));
}
