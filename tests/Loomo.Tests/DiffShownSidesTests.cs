using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.App.ViewModels;

namespace sk0ya.Loomo.Tests;

/// <summary>左右並びで片側にしか中身が無いとき、その側のエディタだけを出す（§24.117）。</summary>
public class DiffShownSidesTests
{
    private static DiffSideRowVm Row(string leftLine, string rightLine)
        => new(leftLine.Length > 0 ? "Removed" : "Empty", leftLine, rightLine.Length > 0 ? "Added" : "Empty", rightLine,
            leftLine, rightLine);

    [Fact]
    public void 旧の行が無ければ右だけ()
        => Assert.Equal(DiffShownSides.RightOnly, DiffShownSidesRule.For([Row("", "1"), Row("", "2")]));

    [Fact]
    public void 新の行が無ければ左だけ()
        => Assert.Equal(DiffShownSides.LeftOnly, DiffShownSidesRule.For([Row("1", ""), Row("2", "")]));

    [Fact]
    public void 両方に行があれば左右とも()
        => Assert.Equal(DiffShownSides.Both, DiffShownSidesRule.For([Row("1", ""), Row("", "1")]));

    [Fact]
    public void 行が無い_知らせだけのときは左右のまま()
    {
        Assert.Equal(DiffShownSides.Both, DiffShownSidesRule.For([]));
        Assert.Equal(DiffShownSides.Both,
            DiffShownSidesRule.For([new DiffSideRowVm("Info", "差分はありません", "Info", "差分はありません", "", "")]));
    }
}
