using System.IO;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.Core.Abstractions;
using sk0ya.Loomo.Services.Search;

namespace sk0ya.Loomo.Tests;

/// <summary>いまのワークスペースの外も探す（箱の帯の検索欄で場所を選んだとき・§21.6.1）。</summary>
public sealed class SearchPlaceTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("loomo-place").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private SearchTarget Target(string name, params (string File, string Text)[] files)
    {
        var folder = Directory.CreateDirectory(Path.Combine(_root, name)).FullName;
        foreach (var (file, text) in files)
            File.WriteAllText(Path.Combine(folder, file), text);
        return new SearchTarget(name, folder, [folder]);
    }

    private static (SearchPanelViewModel Panel, SearchPanelQuery Query) Create(string current)
    {
        var workspace = new FakeWorkspaceService();
        workspace.OpenFolder(current);
        var mapper = new SearchResultTreeMapper();
        var query = new SearchPanelQuery(new WorkspaceSearchService(workspace), mapper);
        return (new SearchPanelViewModel(workspace, query, mapper), query);
    }

    [Fact]
    public void 探す場所は_この_すべて_名指しから選び_消えたワークスペースならこのへ戻る()
    {
        SearchTarget a = new("a", @"C:\a", [@"C:\a"]), b = new("b", @"C:\b", [@"C:\b", @"C:\b2"]);
        SearchTarget[] all = [a, b];

        Assert.Null(BoxSearchPlaces.Resolve(null, a.RootPath, all));
        Assert.Equal(all, BoxSearchPlaces.Resolve(BoxSearchPlaces.All, a.RootPath, all)!.Targets);
        Assert.Equal([b], BoxSearchPlaces.Resolve(@"c:\B\", a.RootPath, all)!.Targets);
        Assert.Null(BoxSearchPlaces.Resolve(b.RootPath, b.RootPath, all));   // 名指しでも、選んでいる所ならいつもの検索
        Assert.Null(BoxSearchPlaces.Resolve(@"C:\gone", a.RootPath, all));
        Assert.Equal(BoxSearchPlaces.ThisLabel, BoxSearchPlaces.Label(@"C:\gone", all));
        Assert.Equal("b", BoxSearchPlaces.Label(b.RootPath, all));
        foreach (var (value, label) in new[] { (null, BoxSearchPlaces.ThisLabel), (BoxSearchPlaces.All, BoxSearchPlaces.AllLabel), (b.RootPath, "b"), (@"C:\gone", BoxSearchPlaces.ThisLabel) })
            Assert.Equal(label, Assert.Single(BoxSearchPlaces.Choices(value, all), c => c.IsCurrent).Label);
    }

    [Fact]
    public void 探す場所は_箱から部屋へそのまま渡り_次に開いたときも残る()
    {
        var sent = new RoomSearch("a \"b\"", new SearchPlace("x", [new SearchTarget("w", @"C:\w", [@"C:\w", @"C:\v"])]));
        var got = BoxOps.Read<RoomSearch>(BoxOps.Write(sent))!;
        Assert.Equal(sent.Text, got.Text);
        Assert.Equal(sent.Place!.Targets[0].Folders, got.Place!.Targets[0].Folders);
        Assert.Null(BoxOps.Read<RoomSearch>(BoxOps.Write(new RoomSearch("a", null)))!.Place);

        var store = new BoxStateStore(Path.Combine(_root, "box.json"));
        store.Save(new BoxState { SearchIn = BoxSearchPlaces.All });
        Assert.Equal(BoxSearchPlaces.All, store.Load().SearchIn);
    }

    [Fact]
    public async Task ワークスペースごとにまとめ_一致の無いものと無いフォルダーは出さない()
    {
        var a = Target("a", ("one.txt", "needle 1\nneedle 2"));
        var b = Target("b", ("two.txt", "hay"));
        var c = Target("c", ("three.txt", "needle 3"));
        var gone = new SearchTarget("gone", Path.Combine(_root, "gone"), [Path.Combine(_root, "gone")]);
        var again = new SearchTarget("again", a.RootPath, [a.RootPath + "\\"]);

        var result = await Create(a.RootPath).Query.GrepPlaceAsync("needle", false, false, null, null,
            new SearchPlace("すべてのワークスペース", [a, b, gone, c, again]), CancellationToken.None);

        var nodes = result.Roots.Cast<SearchFolderNode>().ToList();
        Assert.Equal(["a", "c"], nodes.Select(n => n.Name));
        Assert.Equal([2, 1], nodes.Select(n => n.Count));
        Assert.Equal("3 件 / 2 ファイル / 2 ワークスペース", result.StatusMessage);
    }

    [Fact]
    public async Task 多すぎるときは_ワークスペースごとの上限までにして_そう書く()
    {
        var many = Target("many", ("m.txt", string.Join('\n', Enumerable.Repeat("needle", SearchPanelQuery.MaxPerWorkspace + 50))));
        var few = Target("few", ("f.txt", "needle"));

        var result = await Create(few.RootPath).Query.GrepPlaceAsync("needle", false, false, null, null,
            new SearchPlace("すべてのワークスペース", [many, few]), CancellationToken.None);

        Assert.Equal([SearchPanelQuery.MaxPerWorkspace, 1], result.Roots.Cast<SearchFolderNode>().Select(n => n.Count));
        Assert.Contains("1 つにつき 300 件まで", result.StatusMessage);
    }

    [Fact]
    public void ほかのワークスペースの一致は_選んでも移らず_開くとそのワークスペースへ頼む()
    {
        var (here, there) = (Target("here", ("h.txt", "")), Target("there", ("t.txt", "")));
        var panel = Create(here.RootPath).Panel;
        panel.SearchText("needle", new SearchPlace("すべてのワークスペース", [here, there]));
        var (previewed, activated) = (new List<string>(), new List<string>());
        (SearchTarget Target, SearchHit Hit)? asked = null;
        panel.PreviewRequested += (_, h) => previewed.Add(h.FullPath);
        panel.ActivateRequested += (_, h) => activated.Add(h.FullPath);
        panel.OpenInWorkspaceRequested += (t, h) => asked = (t, h);
        var mine = SearchMatchItem.ForSymbol(Path.Combine(here.RootPath, "h.txt"), "h.txt", 1, 1, "");
        var other = SearchMatchItem.ForSymbol(Path.Combine(there.RootPath, "t.txt"), "t.txt", 3, 2, "");

        panel.Preview(other);
        Assert.Null(asked);
        panel.Activate(other);
        panel.Preview(mine);
        panel.Activate(mine);

        Assert.Equal((there, new SearchHit(other.FullPath, 3, 2, "needle")), asked);
        Assert.Equal([mine.FullPath], previewed);
        Assert.Equal([mine.FullPath], activated);
    }

    [Fact]
    public void 外も探しているあいだは_置換とタブに残すを出さず_戻せる()
    {
        var here = Target("here", ("h.txt", "needle"));
        var panel = Create(here.RootPath).Panel;
        panel.SearchText("needle", new SearchPlace("すべてのワークスペース", [here]));
        panel.ReplaceText = "x";
        var file = Path.Combine(here.RootPath, "h.txt");

        Assert.True(panel.HasPlace);
        Assert.False(panel.CanReplace);
        Assert.False(panel.CanPinResults);
        Assert.False(panel.ReplaceOne(SearchMatchItem.ForSymbol(file, "h.txt", 1, 1, "needle")));
        Assert.Equal(0, panel.ReplaceInFile(new SearchFileGroup(file, "h.txt", [])));
        Assert.Equal("needle", File.ReadAllText(file));

        panel.LeavePlaceCommand.Execute(null);
        Assert.False(panel.HasPlace);
        Assert.True(panel.CanReplace);
        Assert.Equal("needle", panel.Query);

        panel.SearchText("needle", new SearchPlace("すべてのワークスペース", [here]));
        panel.Scope = SearchScope.FileName;
        Assert.False(panel.HasPlace);
    }
}
