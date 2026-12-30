using System.IO;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.Core.Settings;

namespace sk0ya.Loomo.Tests;

/// <summary>箱（Loomo.App）の中の部屋の並び・残し方・部屋との約束。</summary>
public sealed class BoxTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("loomo-box-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private static BoxLayout<string> Layout(params string[] rooms)
    {
        var layout = new BoxLayout<string>();
        foreach (var room in rooms)
            layout.Add(room);
        layout.Select(rooms[0]);
        return layout;
    }

    [Fact]
    public void 並べると今の部屋が左_頼んだ部屋が右に映る()
    {
        var layout = Layout("a", "b", "c");

        Assert.Equal(["a"], layout.Shown);
        Assert.True(layout.TileRight("b"));
        Assert.Equal(["a", "b"], layout.Shown);
        Assert.Equal("b", layout.Active);
    }

    [Fact]
    public void 並べていない部屋を選ぶとそれだけが映り_組を選ぶと並びに戻る()
    {
        var layout = Layout("a", "b", "c");
        layout.TileRight("b");

        layout.Select("c");
        Assert.Equal(["c"], layout.Shown);
        layout.Select("a");
        Assert.Equal(["a", "b"], layout.Shown);
    }

    [Fact]
    public void 並びを出しているときは左を残して右を入れ替える()
    {
        var layout = Layout("a", "b", "c");
        layout.TileRight("b");

        layout.TileRight("c");
        Assert.Equal(["a", "c"], layout.Shown);
        layout.TileRight("a");   // 左の部屋を右へ＝左右を入れ替える
        Assert.Equal(["c", "a"], layout.Shown);
    }

    [Fact]
    public void 見ている部屋を右に並べると_直前に見ていた部屋が左になる()
    {
        var layout = Layout("a", "b", "c");
        layout.Select("c");
        layout.Select("b");

        Assert.True(layout.TileRight("b"));
        Assert.Equal(["c", "b"], layout.Shown);
        Assert.False(Layout("a").TileRight("a"));
    }

    [Fact]
    public void 組の片方を閉じると相方だけが残る()
    {
        var layout = Layout("a", "b", "c");
        layout.TileRight("b");

        layout.Remove("b");

        Assert.Null(layout.Pair);
        Assert.Equal(["a"], layout.Shown);
        layout.Remove("a");
        Assert.Equal("c", layout.Active);
        layout.Remove("c");
        Assert.Empty(layout.Shown);
    }

    [Fact]
    public void 隣の部屋は端で反対側へ回る()
    {
        var layout = Layout("a", "b", "c");

        Assert.Equal("c", layout.Neighbour(-1));
        layout.Select("c");
        Assert.Equal("a", layout.Neighbour(1));
        Assert.Null(Layout("a").Neighbour(1));
    }

    [Fact]
    public void 部屋と並びを残して戻し_無くなったフォルダーは外す()
    {
        var store = new BoxStateStore(Path.Combine(_root, "sub", "box.json"));
        Assert.Empty(store.Load().Rooms);

        store.Save(new BoxState { Rooms = [_root, Path.Combine(_root, "無い")], Active = _root, Left = _root, Ratio = 0.3 });

        var loaded = store.Load();
        Assert.Equal([_root], loaded.Rooms);
        Assert.Equal((_root, _root, 0.3), (loaded.Active, loaded.Left, loaded.Ratio));
    }

    [Theory]
    [InlineData(0, 600, false)]    // ふつうに閉じた・サインアウト
    [InlineData(-1, 600, true)]    // 落ちた・止められた
    [InlineData(-1, 5, false)]     // 起こすたびに落ちる箱を起こし続けない
    public void 落ちた箱だけを起こし直す(int exitCode, int seconds, bool expected)
        => Assert.Equal(expected, BoxRevival.ShouldRevive(exitCode, TimeSpan.FromSeconds(seconds)));

    [Fact]
    public void 箱を起こし直す役は1つだけ()
    {
        Assert.True(BoxRevival.TryTakeTurn(-77));
        Assert.False(BoxRevival.TryTakeTurn(-77));
    }

    [Fact]
    public void 壊れた保存は空として扱う()
    {
        var path = Path.Combine(_root, "box.json");
        File.WriteAllText(path, "{ rooms: ");
        Assert.Empty(new BoxStateStore(path).Load().Rooms);
    }

    [Fact]
    public void 部屋の様子は中身で比べ_送っても変わらない()
    {
        var report = new RoomReport { ProcessId = 3, WorkspaceId = Guid.NewGuid(), Folder = @"C:\仕事", Folders = [@"C:\仕事"], Label = "分割" };

        var received = BoxOps.Read<RoomReport>(BoxOps.Write(report));

        Assert.Equal(report, received);
        Assert.NotEqual(report, received! with { Label = "ドック" });
    }

    [Fact]
    public void ターミナルで走らせるのは案内している導入コマンドだけ()
    {
        var known = sk0ya.Loomo.Services.Lsp.LspServerCatalog.Servers.First(s => !string.IsNullOrWhiteSpace(s.InstallCommand)).InstallCommand;

        Assert.True(BoxedRoomFeature.IsKnownInstall(known));
        Assert.False(BoxedRoomFeature.IsKnownInstall(known + "; calc"));
        Assert.False(BoxedRoomFeature.IsKnownInstall("calc"));
        Assert.False(BoxedRoomFeature.IsKnownInstall(null));
    }

    [Fact]
    public async Task ほかの部屋で開いているワークスペースへは切り替えない()
    {
        var list = new WorkspaceListViewModel(new WorkspaceCatalogStore(Path.Combine(_root, "workspaces.json")), new WorkspaceRoomStore(_root));
        var other = Directory.CreateDirectory(Path.Combine(_root, "other")).FullName;
        var asked = new List<string>();
        list.OpenElsewhere = snapshot =>
        {
            asked.Add(snapshot.RootPath);
            return true;
        };

        list.ActivateFolder(other);
        await list.ActivateWorkspaceAsync(list.Workspaces.Single());

        Assert.Equal([other, other], asked);
        Assert.Null(list.ActiveWorkspace);

        list.SetShown(list.Workspaces.Single().Id);   // 箱の一覧：印だけが付く
        Assert.Equal(other, list.ActiveEntry?.RootPath);
        list.Flush();
    }
}
