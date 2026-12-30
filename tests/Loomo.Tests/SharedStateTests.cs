using System.IO;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.Core.Files;
using sk0ya.Loomo.Core.Settings;
using sk0ya.Loomo.Services.Lsp;
using sk0ya.Loomo.Services.Settings;

namespace sk0ya.Loomo.Tests;

/// <summary>全体の情報は、同時に動く Loomo が互いの変更を消さない（置き場を 2 つ作れば、2 つの Loomo と同じ）。</summary>
public sealed class SharedStateTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("loomo-shared-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string File_(string name) => Path.Combine(_dir, name);

    private string Folder(string name) => Directory.CreateDirectory(Path.Combine(_dir, "rooms", name)).FullName;

    [Fact]
    public async Task 同時に書いても1つも失われない()
    {
        var path = File_("count.txt");
        await Task.WhenAll(Enumerable.Range(0, 8).Select(n => Task.Run(() =>
        {
            for (var i = 0; i < 25; i++)
                ExclusiveFile.Update(path, current => current + $"{n}-{i}\n");
        })));
        Assert.Equal(200, File.ReadAllLines(path).Distinct().Count());
        Assert.Single(Directory.GetFiles(_dir));   // 一時ファイルを残さない
    }

    [Fact]
    public void 二つのLoomoが別々のワークスペースを開いて閉じても一覧に両方残る()
    {
        using var firstStores = new WorkspaceStores(File_("workspaces.json"));
        using var secondStores = new WorkspaceStores(File_("workspaces.json"));
        var first = firstStores.List();
        var second = secondStores.List();
        first.ActivateFolder(Folder("a"));
        second.ActivateFolder(Folder("b"));

        second.Persist();
        first.Persist();   // 相手を知らないまま最後に書く

        using var next = new WorkspaceStores(File_("workspaces.json"));
        Assert.Equal(["a", "b"], next.List().Workspaces.Select(w => w.Name).Order());
    }

    [Fact]
    public void 相手が付けたピン留めと名前は自分の保存で消えない()
    {
        var stores = new WorkspaceStores(File_("workspaces.json"));
        var first = stores.List();
        first.ActivateFolder(Folder("a"));
        first.Persist();
        var other = new WorkspaceStores(File_("workspaces.json")).List();
        other.TogglePinCommand.Execute(other.Workspaces.Single());

        first.Persist();

        Assert.True(new WorkspaceStores(File_("workspaces.json")).List().Workspaces.Single().IsPinned);
        first.Refresh();
        Assert.True(first.Workspaces.Single().IsPinned);
    }

    [Fact]
    public void 相手が足した行は一覧を開くと現れ同じフォルダーは二重に載らない()
    {
        var first = new WorkspaceStores(File_("workspaces.json")).List();
        first.ActivateFolder(Folder("a"));
        var otherStores = new WorkspaceStores(File_("workspaces.json"));
        var other = otherStores.List();
        other.ActivateFolder(Folder("b"));
        other.Persist();

        first.ActivateFolder(Folder("b"));
        first.Persist();

        Assert.Equal(["a", "b"], new WorkspaceStores(File_("workspaces.json")).List().Workspaces.Select(w => w.Name).Order());
        Assert.Equal(other.ActiveWorkspace!.Id, first.ActiveWorkspace!.Id);
    }

    [Fact]
    public void 相手が消した行は消えるが自分が開いている部屋は残る()
    {
        var stores = new WorkspaceStores(File_("workspaces.json"));
        var first = stores.List();
        first.ActivateFolder(Folder("a"));
        first.ActivateFolder(Folder("b"));
        first.Persist();
        stores.Catalog.Update(index => index.Workspaces.Clear());

        first.Refresh();

        Assert.Equal(["b"], first.Workspaces.Select(w => w.Name));
    }

    [Fact]
    public void 設定は別々の項目の変更が両方残る()
    {
        var (one, two) = (new SettingsStore(File_("settings.json")), new SettingsStore(File_("settings.json")));
        var (a, b) = (new LoomoSettings(), new LoomoSettings());
        one.Load(a);
        two.Load(b);
        a.AccentColor = "#112233";
        one.Save(a);
        b.ActivityBar.SidebarWidth = 345;
        b.GitAutoFetch = !b.GitAutoFetch;
        two.Save(b);
        one.Save(a);   // 何も変えていない保存が相手の変更を戻さない

        var loaded = new LoomoSettings();
        new SettingsStore(File_("settings.json")).Load(loaded);
        Assert.Equal("#112233", loaded.AccentColor);
        Assert.Equal(345, loaded.ActivityBar.SidebarWidth);
        Assert.Equal(b.GitAutoFetch, loaded.GitAutoFetch);
    }

    [Fact]
    public void ブックマークと言語サーバーの表も互いの変更を消さない()
    {
        var (one, two) = (new BrowserLibraryStore(File_("browser.json")), new BrowserLibraryStore(File_("browser.json")));
        var (a, b) = (one.Load(), two.Load());
        a.Bookmarks.Add(new BrowserBookmark { Url = "https://a.example" });
        a.Bookmarks.Add(new BrowserBookmark { Url = "https://gone.example" });
        one.Save(a);
        b.Bookmarks.Add(new BrowserBookmark { Url = "https://b.example" });
        two.Save(b);
        a.Bookmarks.RemoveAt(1);
        one.Save(a);
        two.Save(b);   // 相手が消したものを戻さない
        Assert.Equal(["https://a.example", "https://b.example"], two.Load().Bookmarks.Select(x => x.Url).Order());

        var (left, right) = (new LspServerTable(File_("lsp.json")), new LspServerTable(File_("lsp.json")));
        left.Set(".aaa", new("a", [], "a"));
        right.Set(".bbb", new("b", [], "b"));
        var table = new LspServerTable(File_("lsp.json"));
        Assert.NotNull(table.GetForExtension(".aaa"));
        Assert.NotNull(table.GetForExtension(".bbb"));
    }
}
