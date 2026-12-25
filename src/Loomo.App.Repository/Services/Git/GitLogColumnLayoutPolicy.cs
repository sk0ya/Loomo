namespace sk0ya.Loomo.App.Services;

/// <summary>Git コミット一覧の固定列と余白を含む列幅計算。</summary>
internal static class GitLogColumnLayoutPolicy
{
    internal const double FillColumnMinWidth = 120;

    /// <summary>中身・見出しの広い方へ、最後の列以外は列間の隙間も加えた幅を返す。</summary>
    internal static double LogTailColumnWidth(
        double contentWidth, double headerWidth, bool isLastColumn, double columnGap)
        => Math.Max(contentWidth, headerWidth) + (isLastColumn ? 0 : columnGap);

    /// <summary>境界をドラッグ中の列幅。掴んだときの幅にマウスの移動量を足し、最小・最大で挟む
    /// （最大が最小を割るときは最小）。</summary>
    internal static double DraggedColumnWidth(double startWidth, double moved, double minWidth, double maxWidth)
        => Math.Max(minWidth, Math.Min(Math.Max(minWidth, maxWidth), startWidth + moved));

    /// <summary>境界を引いたときの、境界より右の列（並び順。最後が詳細列）の幅。
    ///
    /// <para><paramref name="grow"/> が正（左へ引いた）なら、手前の列から順に上限まで広げ、使い切ったら次の列へ
    /// 送る。広げた分は余りを吸う列（コミット）が譲るので、合計は <paramref name="fillSlack"/>（コミットが最小幅
    /// まで縮める余地）で止まる。負（右へ引いた）なら逆の順＝奥の列から最小幅まで縮める。どの列も掴んだときの幅
    /// から計算するので、行き過ぎてから戻すとすぐ同じ順でほどける。</para></summary>
    internal static double[] CascadeWidths(
        IReadOnlyList<(double Start, double Min, double Max)> columns, double grow, double fillSlack)
    {
        var widths = new double[columns.Count];
        for (var i = 0; i < columns.Count; i++) widths[i] = columns[i].Start;
        if (grow > 0)
        {
            var remaining = Math.Min(grow, Math.Max(0, fillSlack));
            for (var i = 0; i < columns.Count && remaining > 0; i++)
            {
                var take = Math.Min(remaining, Math.Max(0, columns[i].Max - columns[i].Start));
                widths[i] += take;
                remaining -= take;
            }
        }
        else if (grow < 0)
        {
            var remaining = -grow;
            for (var i = columns.Count - 1; i >= 0 && remaining > 0; i--)
            {
                var give = Math.Min(remaining, Math.Max(0, columns[i].Start - columns[i].Min));
                widths[i] -= give;
                remaining -= give;
            }
        }
        return widths;
    }

    /// <summary>ビューポートと列全体の差分を先頭列へ適用し、最小幅を保つ。</summary>
    internal static double LogFillColumnWidth(double currentWidth, double viewportWidth, double extentWidth)
        => Math.Max(FillColumnMinWidth, currentWidth + (viewportWidth - extentWidth));
}
