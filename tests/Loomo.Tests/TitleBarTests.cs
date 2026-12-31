using System.IO;
using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.Core.Settings;
using sk0ya.Loomo.Services.Settings;

namespace sk0ya.Loomo.Tests;

/// <summary>箱のタイトルバーの項目の並びと出し入れ（§21.6.3）。</summary>
public sealed class TitleBarTests
{
    private static bool All(string id) => true;

    [Fact]
    public void 既定は_一覧の3つがタブの左_検索と並べ方が右()
    {
        var sut = new TitleBarViewModel(new LoomoSettings());

        Assert.Equal(["running", "workitems", "files"], sut.Left);
        Assert.Equal(["search", "tile"], sut.Right);
        Assert.All(sut.Items, item => Assert.True(item.IsShown));
    }

    [Fact]
    public void 動かすとタブをまたいで反対側へ移り_端では止まる()
    {
        var sut = new TitleBarViewModel(new LoomoSettings());

        sut.Move("files", 1, All);
        Assert.Equal(["running", "workitems"], sut.Left);
        Assert.Equal(["files", "search", "tile"], sut.Right);

        sut.Move("files", 1, All);
        Assert.Equal(["search", "files", "tile"], sut.Right);

        Assert.False(sut.CanMove("running", -1, All));
        Assert.False(sut.CanMove("tile", 1, All));
    }

    [Fact]
    public void 見えていない項目は飛び越える()
    {
        var sut = new TitleBarViewModel(new LoomoSettings());

        Assert.False(sut.CanMove("search", 1, id => id != "tile"));
        sut.Move("search", -1, id => id != "files");
        Assert.Equal(["running", "workitems", "files", "search"], sut.Left);
        sut.Move("search", -1, id => id != "files");
        Assert.Equal(["running", "search", "workitems", "files"], sut.Left);
    }

    [Fact]
    public void 置いた場所へ入り_隠していた項目はそこに出る()
    {
        var sut = new TitleBarViewModel(new LoomoSettings());
        sut.Items.Single(i => i.Id == "tile").IsShown = false;
        Assert.Equal(["search"], sut.ShownRight.Select(i => i.Id));

        sut.Place("tile", right: false, before: "running");
        Assert.Equal(["tile", "running", "workitems", "files"], sut.ShownLeft.Select(i => i.Id));

        sut.Place("running", right: true, before: null);
        Assert.Equal(["search", "running"], sut.Right);
        sut.Place("running", right: false, before: null);
        Assert.Equal(["tile", "workitems", "files", "running"], sut.Left);

        sut.Place("running", right: false, before: "running");
        sut.Place("知らない項目", right: true, before: null);
        Assert.Equal(["tile", "workitems", "files", "running"], sut.Left);
        Assert.Equal(["search"], sut.Right);
    }

    [Fact]
    public void 並びと出し入れはファイルに残り_知らない項目は捨て_増えた項目は既定の側へ足す()
    {
        var path = Path.GetTempFileName();
        try
        {
            var settings = new LoomoSettings();
            var sut = new TitleBarViewModel(settings, new SettingsStore(path));
            sut.Move("search", -1, All);
            sut.Items.Single(i => i.Id == "workitems").IsShown = false;

            var loaded = new LoomoSettings();
            new SettingsStore(path).Load(loaded);
            var restored = new TitleBarViewModel(loaded);
            Assert.Equal(["running", "workitems", "files", "search"], restored.Left);
            Assert.False(restored.Items.Single(i => i.Id == "workitems").IsShown);

            loaded.TitleBar.Left = ["むかしの項目", "search"];
            loaded.TitleBar.Right = ["search"];
            var arranged = new TitleBarViewModel(loaded);
            Assert.Equal(["search", "running", "workitems", "files"], arranged.Left);
            Assert.Equal(["tile"], arranged.Right);
        }
        finally { File.Delete(path); }
    }
}
