namespace sk0ya.Loomo.App.Services;

/// <summary>タブをキーボードで並べ替える（§24.77）。ピン留めの組と外れた組はまたがない——
/// 番号（§24.47）はピン留めを先頭に数えるので、組をまたいで動かすと番号の意味が崩れる。</summary>
internal static class TabMovePolicy
{
    /// <summary><paramref name="index"/> のタブを <paramref name="delta"/>（-1＝左、+1＝右）へ動かすときに
    /// 入れ替える相手の位置。同じ組に隣が無ければ -1。</summary>
    public static int Target<TTab>(IReadOnlyList<TTab> tabs, int index, int delta, Func<TTab, bool> isPinned)
    {
        if (index < 0 || index >= tabs.Count || delta == 0)
            return -1;
        var step = Math.Sign(delta);
        var pinned = isPinned(tabs[index]);
        for (var i = index + step; i >= 0 && i < tabs.Count; i += step)
        {
            if (isPinned(tabs[i]) == pinned)
                return i;
        }

        return -1;
    }

    /// <summary><paramref name="from"/> の要素を <paramref name="to"/> の位置へ動かす（間の要素は 1 つずつずれる）。</summary>
    public static void Move<TTab>(IList<TTab> tabs, int from, int to)
    {
        if (from == to || from < 0 || to < 0 || from >= tabs.Count || to >= tabs.Count)
            return;
        var item = tabs[from];
        tabs.RemoveAt(from);
        tabs.Insert(to, item);
    }

    /// <summary>
    /// 掴んだタブの落ち着き先の添字。判定は<b>進む側の端</b>と隣のタブの中心で行う——右へ運ぶなら
    /// 右端が隣の中心を越えたら入れ替え、左へ運ぶなら左端が手前の中心を越えたら入れ替え
    /// （＝隣に半分以上かぶったら場所を譲る）。
    ///
    /// <para>中心どうしで比べると<b>最後の位置へ届かない</b>：掴んだタブは帯の内側へクランプされるので、
    /// 掴んだタブが隣より幅広いと、右端まで運んでも中心が隣の中心を越えられず末尾へ行けない
    /// （実機のドラッグで踏んだ。幅の違う2枚では入れ替えが一度も起きなかった）。端で比べればこの取りこぼしが
    /// 無く、しかも入れ替えの境目は左右どちらへ運んでも同じ位置になる＝行き来しても暴れない。</para>
    /// </summary>
    internal static int DragTarget(
        IReadOnlyList<double> homeCenters, int draggedIndex, double draggedLeft, double draggedRight)
    {
        if (draggedIndex < 0 || draggedIndex >= homeCenters.Count)
            return -1;
        var index = draggedIndex;
        for (var i = draggedIndex + 1; i < homeCenters.Count; i++)
            if (!double.IsNaN(homeCenters[i]) && homeCenters[i] < draggedRight)
                index = i;
        for (var i = draggedIndex - 1; i >= 0; i--)
            if (!double.IsNaN(homeCenters[i]) && homeCenters[i] > draggedLeft)
                index = i;
        return index;
    }
}
