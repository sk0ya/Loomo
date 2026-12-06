using sk0ya.Loomo.App.ViewModels;

namespace sk0ya.Loomo.App.Services;

/// <summary>左右並びで、本文のエディタをどちらに出すか（§24.117）。</summary>
public enum DiffShownSides
{
    /// <summary>左右とも（ふつうの変更）。</summary>
    Both,
    /// <summary>左（旧）だけ：削除されたファイル。新の側に出す行が 1 つも無い。</summary>
    LeftOnly,
    /// <summary>右（新）だけ：追加されたファイル。旧の側に出す行が 1 つも無い。</summary>
    RightOnly,
}

public static class DiffShownSidesRule
{
    /// <summary>
    /// 読み込んだ差分の行から、片側にしか中身が無いかを決める。片側が空き行だけなら、その側のエディタは畳む
    /// （空き行で埋まった半分を並べても読むものが無い）。行が無い・知らせだけ（「差分はありません」）は左右のまま。
    /// <para>出どころ（追加・削除・比較）ではなく行で決めるので、作業ツリー・コミット・比較基準・アドホック比較の
    /// どれでも同じに効く。右で打っている最中の取り直し（<see cref="DiffSessionViewModel.ApplyLiveSideRows"/>）では
    /// 決め直さない——全部消した瞬間に打っている側が畳まれてしまう。</para>
    /// </summary>
    public static DiffShownSides For(IReadOnlyList<DiffSideRowVm> rows)
    {
        var hasLeft = false;
        var hasRight = false;
        foreach (var row in rows)
        {
            hasLeft |= row.LeftLine.Length > 0;
            hasRight |= row.RightLine.Length > 0;
            if (hasLeft && hasRight) return DiffShownSides.Both;
        }
        if (hasRight) return DiffShownSides.RightOnly;
        if (hasLeft) return DiffShownSides.LeftOnly;
        return DiffShownSides.Both;
    }
}
