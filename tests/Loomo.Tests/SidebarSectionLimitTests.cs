using sk0ya.Loomo.App.Layout;

namespace sk0ya.Loomo.Tests;

/// <summary>サイドバー中段（TABS）の上限。広い窓で決めた高さのまま窓を縮めると、上段が最小まで潰れたあと
/// 中段だけが縮まずに残り、窓の縁を引きずる間タブ一覧が下から切れていた分の回帰テスト。</summary>
public class SidebarSectionLimitTests
{
    /// <summary>サイドバーから上段の最小と境目を引いた残りが上限。</summary>
    [Fact]
    public void Leaves_room_for_the_primary_section_and_splitter()
        => Assert.Equal(607 - 80 - 5, SidebarSectionLimit.Max(607, 80, 5, 26));

    /// <summary>どれだけ低くても、中段の最小より低くはしない。</summary>
    [Fact]
    public void Never_goes_below_the_secondary_minimum()
        => Assert.Equal(26, SidebarSectionLimit.Max(90, 80, 5, 26));

    /// <summary>上段には、状態の行の下にファイルが数行見える高さを残す。低いサイドバーでは半分まで。</summary>
    [Theory]
    [InlineData(607, 16, 160)]
    [InlineData(607, 20, 200)]
    [InlineData(200, 16, 100)]
    [InlineData(0, 16, 160)]
    public void Primary_minimum_keeps_a_few_files_visible(double available, double font, double expected)
        => Assert.Equal(expected, SidebarSectionLimit.PrimaryMinimum(available, font));

    /// <summary>まだ測っていない（起動直後の 0）うちは抑えない——覚えた高さが一瞬で潰れないように。</summary>
    [Fact]
    public void Unmeasured_sidebar_imposes_no_limit()
        => Assert.Equal(double.PositiveInfinity, SidebarSectionLimit.Max(0, 80, 5, 26));

    /// <summary>頭打ちの間の高さは覚えない（覚えると窓を広げても戻らない）。上限より低ければ人が決めた高さ。</summary>
    [Theory]
    [InlineData(522, 522, false)]
    [InlineData(521.8, 522, false)]
    [InlineData(400, 522, true)]
    [InlineData(400, double.PositiveInfinity, true)]
    public void Remembers_only_heights_below_the_limit(double actual, double max, bool expected)
        => Assert.Equal(expected, SidebarSectionLimit.IsChosenHeight(actual, max));
}
