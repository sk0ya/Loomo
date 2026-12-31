using System.IO;
using sk0ya.Loomo.App.Layout;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.Services.Search;

namespace sk0ya.Loomo.Tests;

/// <summary>部屋の上に重ねる検索の画面と、箱の検索欄の候補（§21.6.4）。</summary>
public sealed class SearchScreenTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("loomo-suggest").FullName;

    static SearchScreenTests() => SearchSuggestions.Wait = TimeSpan.FromMinutes(1);

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private SearchTarget Target(string name, params (string File, string Text)[] files)
    {
        var folder = Directory.CreateDirectory(Path.Combine(_root, name)).FullName;
        foreach (var (file, text) in files)
        {
            var path = Path.Combine(folder, file);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, text);
        }
        return new SearchTarget(name, folder, [folder]);
    }

    private static SearchPanelViewModel Panel(string current)
    {
        var workspace = new FakeWorkspaceService();
        workspace.OpenFolder(current);
        var mapper = new SearchResultTreeMapper();
        return new SearchPanelViewModel(workspace, new SearchPanelQuery(new WorkspaceSearchService(workspace), mapper), mapper);
    }

    [Theory]
    [InlineData("pane.search", true)]
    [InlineData("palette.open", true)]
    // Tab・Shift+Tab に割り当ててあるので、拾うと検索の画面の中を Tab で動けなくなる。
    [InlineData("palette.nextScope", false)]
    [InlineData("palette.previousScope", false)]
    [InlineData("tab.close", false)]
    public void 検索中に効くキーは_検索とパレットを開くものだけ(string id, bool accepts)
        => Assert.Equal(accepts, SearchOverlay.Accepts(id));

    [Fact]
    public async Task 候補は_ファイル名と中身を少しずつ出し_検索の画面の語には触らない()
    {
        var here = Target("here", ("sub/needle.txt", "x"), ("many.txt", string.Join('\n', Enumerable.Repeat("  a needle", 30))));
        var panel = Panel(here.RootPath);

        var found = await panel.SuggestAsync("needle", null);

        var file = Assert.Single(found, f => f.IsFile);
        Assert.Equal(("needle.txt", "sub", (string?)null), (file.Text, file.Where, file.Workspace));
        var matches = found.Where(f => !f.IsFile).ToList();
        Assert.Equal(SearchSuggestions.MaxMatches, matches.Count);
        Assert.Equal(("a needle", "many.txt:1", 1, 5), (matches[0].Text, matches[0].Where, matches[0].Line, matches[0].Column));
        Assert.Equal("", panel.Query);
        Assert.Empty(panel.Results);
        Assert.Empty(await panel.SuggestAsync(" ", null));
    }

    [Fact]
    public async Task 候補は_ほかのワークスペースからも出し_どこのものか分かる()
    {
        var a = Target("a", ("one.txt", "needle"));
        var b = Target("b", ("needle.md", "hay"));
        var found = await Panel(a.RootPath).SuggestAsync("needle", new SearchPlace("すべて", [a, b]));

        Assert.Equal([("needle.md", "b", b.RootPath), ("needle", "a › one.txt:1", a.RootPath)],
            found.Select(f => (f.Text, f.Where, f.Workspace!)));
        Assert.Equal(found, BoxOps.Read<SearchSuggestion[]>(BoxOps.Write(found)));
    }

    [Fact]
    public void 長い行は_一致の少し前から切り出す()
    {
        Assert.Equal("a needle", SearchSuggestions.Clip("    a needle  ", 7));
        var clipped = SearchSuggestions.Clip(new string('x', 500) + "needle" + new string('y', 500), 501);
        Assert.StartsWith("…", clipped);
        Assert.InRange(clipped.IndexOf("needle", StringComparison.Ordinal), 1, 40);
        Assert.True(clipped.Length < 200);
        Assert.Equal("", SearchSuggestions.Clip("", 1));
    }

    [Fact]
    public void 上下キーは見出しを飛ばし_先頭より上は何も選ばない()
    {
        var rows = SearchSuggestionRows.Build([new(@"C:\a.txt", 0, 0, "a.txt", "", null), new(@"C:\b.txt", 2, 1, "a", "b.txt:2", null)]);
        Assert.Equal(["ファイル", "a.txt", "ファイルの中身", "a", "すべての結果を見る"], rows.Select(r => r.Text));

        List<int> visited = [];
        for (var i = SearchSuggestionRows.Move(rows, -1, 1); visited.Count < 4; i = SearchSuggestionRows.Move(rows, i, 1))
            visited.Add(i);
        Assert.Equal([1, 3, 4, 4], visited);
        Assert.Equal(1, SearchSuggestionRows.Move(rows, 3, -1));
        Assert.Equal(-1, SearchSuggestionRows.Move(rows, 1, -1));

        var none = SearchSuggestionRows.Build([]);
        Assert.False(Assert.Single(none).CanChoose);
        Assert.Equal(-1, SearchSuggestionRows.Move(none, -1, 1));
    }

    [Theory]
    [InlineData(1600, 1000)]
    [InlineData(480, 300)]
    public void 検索の画面は部屋からはみ出さず_後ろを残す(double width, double height)
    {
        var (w, h) = SearchOverlay.SizeFor(width, height);
        Assert.InRange(w, 1, width - 24);
        Assert.InRange(h, 1, height - 24);
        if (width > 1200)
            Assert.True(w < width * 0.6);
    }

    [Fact]
    public void 探す場所を合わせるのは_テキスト検索で変わったときだけ_戻したら箱へ知らせる()
    {
        SearchTarget a = Target("a"), b = Target("b");
        var panel = Panel(a.RootPath);
        var all = new SearchPlace("すべて", [a, b]);
        var left = 0;
        panel.LeftPlace += () => left++;

        panel.MoveTo(all);
        Assert.Same(all, panel.Place);
        panel.MoveTo(new SearchPlace("すべて", [a, b]));   // 同じ場所なら探し直さない
        Assert.Same(all, panel.Place);
        panel.LeavePlaceCommand.Execute(null);
        Assert.Null(panel.Place);
        Assert.Equal(1, left);

        panel.Scope = SearchScope.FileName;
        panel.MoveTo(all);
        Assert.Null(panel.Place);
    }

    [Fact]
    public void 前の版で検索の面を下に出していた部屋は_既定の面で開く()
    {
        var dock = new DockLayoutCoordinator();
        dock.Restore(true, new DockSnapshot { Configured = true, CenterPane = PaneKind.Editor, BottomPane = PaneKind.Search });
        Assert.Equal(DockLayoutCoordinator.InitialBottomPane, dock.BottomPane);
        Assert.False(DockLayoutCoordinator.IsDockable(PaneKind.Search));
        Assert.DoesNotContain(PaneKind.Search, StageModeCoordinator.StageOrder);
    }
}
