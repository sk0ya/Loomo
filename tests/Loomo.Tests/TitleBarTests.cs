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
    public void 既定は_4つがタブの左_検索と並べ方が右()
    {
        var sut = new TitleBarViewModel(new LoomoSettings());

        Assert.Equal(["running", "workitems", "files", "grabble"], sut.Left);
        Assert.Equal(["search", "tile"], sut.Right);
        Assert.All(sut.Items, item => Assert.True(item.IsShown));
    }

    [Fact]
    public void 動かすとタブをまたいで反対側へ移り_端では止まる()
    {
        var sut = new TitleBarViewModel(new LoomoSettings());

        sut.Move("grabble", 1, All);
        Assert.Equal(["running", "workitems", "files"], sut.Left);
        Assert.Equal(["grabble", "search", "tile"], sut.Right);

        sut.Move("grabble", 1, All);
        Assert.Equal(["search", "grabble", "tile"], sut.Right);

        Assert.False(sut.CanMove("running", -1, All));
        Assert.False(sut.CanMove("tile", 1, All));
    }

    [Fact]
    public void 見えていない項目は飛び越える()
    {
        var sut = new TitleBarViewModel(new LoomoSettings());

        Assert.False(sut.CanMove("search", 1, id => id != "tile"));
        sut.Move("search", -1, id => id != "grabble");
        Assert.Equal(["running", "workitems", "files", "grabble", "search"], sut.Left);
        sut.Move("search", -1, id => id != "grabble");
        Assert.Equal(["running", "workitems", "search", "files", "grabble"], sut.Left);
    }

    [Fact]
    public void 置いた場所へ入り_隠していた項目はそこに出る()
    {
        var sut = new TitleBarViewModel(new LoomoSettings());
        sut.Items.Single(i => i.Id == "tile").IsShown = false;
        Assert.Equal(["search"], sut.ShownRight.Select(i => i.Id));

        sut.Place("tile", right: false, before: "running");
        Assert.Equal(["tile", "running", "workitems", "files", "grabble"], sut.ShownLeft.Select(i => i.Id));

        sut.Place("running", right: true, before: null);
        Assert.Equal(["search", "running"], sut.Right);
        sut.Place("running", right: false, before: null);
        Assert.Equal(["tile", "workitems", "files", "grabble", "running"], sut.Left);

        sut.Place("running", right: false, before: "running");
        sut.Place("知らない項目", right: true, before: null);
        Assert.Equal(["tile", "workitems", "files", "grabble", "running"], sut.Left);
        Assert.Equal(["search"], sut.Right);
    }

    [Fact]
    public void Grabbleの窓の大きさは割合で残り_壊れた値は使わない()
    {
        var settings = new LoomoSettings();
        var sut = new TitleBarViewModel(settings);
        sut.ResizeGrabble(0.4, 3);
        Assert.Equal((0.4, 1), new TitleBarViewModel(settings).GrabbleSize);
        settings.TitleBar.GrabbleWidth = double.NaN;
        Assert.Equal((0.5, 1), sut.GrabbleSize);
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
            Assert.Equal(["running", "workitems", "files", "grabble", "search"], restored.Left);
            Assert.False(restored.Items.Single(i => i.Id == "workitems").IsShown);

            loaded.TitleBar.Left = ["むかしの項目", "search"];
            loaded.TitleBar.Right = ["search"];
            var arranged = new TitleBarViewModel(loaded);
            Assert.Equal(["search", "running", "workitems", "files", "grabble"], arranged.Left);
            Assert.Equal(["tile"], arranged.Right);
        }
        finally { File.Delete(path); }
    }
}
