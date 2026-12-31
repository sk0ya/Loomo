namespace sk0ya.Loomo.App.Layout;

/// <summary>サイドバーの中段区画（既定ではタブ一覧の TABS）が、いまのサイドバーで取ってよい高さの上限。
/// <para>中段の高さは px で覚えている（境目を引いて決めた値）。広い窓で決めた高さのまま窓を縮めると、上段が最小の
/// 高さまで潰れたあとは中段だけが縮まずに残り、一覧の下の方がサイドバーの外へはみ出して切れる。窓の縁を引きずって
/// いる間は、ほかの面が窓についてくるのにタブ一覧だけ動かず、下から削られて見えていた。上段の最小と境目を
/// 残した分で頭打ちにする——覚えている高さそのものは変えないので、窓を広げれば元の高さに戻る。</para></summary>
public static class SidebarSectionLimit
{
    /// <summary>上段に残す最小の高さ。見出し・フォルダーの選択・状態の行の下に、ファイルが数行は見える高さ
    /// （<paramref name="bodyFontSize"/> の 10 倍。80px 固定だと状態の行で切れ、ツリーが 1 行も見えなかった）。
    /// 低いサイドバーでは半分までにして、中段を潰さない。</summary>
    public static double PrimaryMinimum(double available, double bodyFontSize)
        => available <= 0 ? bodyFontSize * 10 : Math.Min(bodyFontSize * 10, available / 2);

    /// <param name="available">サイドバー（上段・境目・中段の器）のいまの高さ。まだ測っていない（0 以下）なら上限なし。</param>
    /// <param name="primaryMinimum">上段に残す最小の高さ。</param>
    /// <param name="splitter">境目の高さ。</param>
    /// <param name="secondaryMinimum">中段の最小の高さ（これより低くはしない）。</param>
    public static double Max(double available, double primaryMinimum, double splitter, double secondaryMinimum)
        => available <= 0 ? double.PositiveInfinity
            : Math.Max(secondaryMinimum, available - primaryMinimum - splitter);

    /// <summary>いまの中段の高さを「人が決めた高さ」として覚えてよいか。上限で頭打ちになっている間の高さは
    /// 窓の都合なので覚えない（覚えると、窓を広げても縮んだまま戻らない）。</summary>
    public static bool IsChosenHeight(double actualHeight, double maxHeight)
        => actualHeight < maxHeight - 0.5;
}
