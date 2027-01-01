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
    public void 既定は_全部がタブの右()
    {
        var sut = new TitleBarViewModel(new LoomoSettings());

        Assert.Empty(sut.Left);
        Assert.Equal(["running", "workitems", "files", "search", "tile"], sut.Right);
        Assert.All(sut.Items, item => Assert.True(item.IsShown));
    }

    [Fact]
    public void 動かすとタブをまたいで反対側へ移り_端では止まる()
    {
        var sut = new TitleBarViewModel(new LoomoSettings());

        sut.Move("running", -1, All);
        Assert.Equal(["running"], sut.Left);
        Assert.Equal(["workitems", "files", "search", "tile"], sut.Right);

        sut.Move("files", 1, All);
        Assert.Equal(["workitems", "search", "files", "tile"], sut.Right);

        Assert.False(sut.CanMove("running", -1, All));
        Assert.False(sut.CanMove("tile", 1, All));
    }

    [Fact]
    public void 見えていない項目は飛び越える()
    {
        var sut = new TitleBarViewModel(new LoomoSettings());

        Assert.False(sut.CanMove("search", 1, id => id != "tile"));
        sut.Move("search", -1, id => id != "files");
        Assert.Equal(["running", "search", "workitems", "files", "tile"], sut.Right);
    }

    [Fact]
    public void 置いた場所へ入り_隠していた項目はそこに出る()
    {
        var sut = new TitleBarViewModel(new LoomoSettings());
        sut.Items.Single(i => i.Id == "tile").IsShown = false;
        Assert.Equal(["running", "workitems", "files", "search"], sut.ShownRight.Select(i => i.Id));

        foreach (var id in new[] { "running", "workitems", "files" })
            sut.Place(id, right: false, before: null);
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
    public void 並びと出し入れはファイルに残り_知らない項目は捨て_増えた項目は右へ足す()
    {
        var path = Path.GetTempFileName();
        try
        {
            var settings = new LoomoSettings();
            var sut = new TitleBarViewModel(settings, new SettingsStore(path));
            sut.Place("search", right: false, before: null);
            sut.Items.Single(i => i.Id == "workitems").IsShown = false;

            var loaded = new LoomoSettings();
            new SettingsStore(path).Load(loaded);
            var restored = new TitleBarViewModel(loaded);
            Assert.Equal(["search"], restored.Left);
            Assert.False(restored.Items.Single(i => i.Id == "workitems").IsShown);

            loaded.TitleBar.Left = ["むかしの項目", "search"];
            loaded.TitleBar.Right = ["search"];
            var arranged = new TitleBarViewModel(loaded);
            Assert.Equal(["search"], arranged.Left);
            Assert.Equal(["running", "workitems", "files", "tile"], arranged.Right);
        }
        finally { File.Delete(path); }
    }
}
