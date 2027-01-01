using System.IO;
using sk0ya.Loomo.App.Layout;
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
    public void 入れ替えの間は_前から映っていた部屋だけを残す()
    {
        static BoxRoom Room(bool visible, bool drawing = false)
            => new() { Window = new IntPtr(1), Visible = visible, Drawing = drawing };
        var before = Room(visible: true);
        var halfDrawn = Room(visible: true, drawing: true);
        var hidden = Room(visible: false);
        var next = Room(visible: false);
        BoxRoom[] rooms = [before, halfDrawn, hidden, next];

        Assert.Equal([before], BoxController.Staying(rooms, [next]));
        Assert.Empty(BoxController.Staying(rooms, [halfDrawn]));   // 新しく出す部屋が無ければ、待つものも無い
        Assert.Empty(BoxController.Staying(rooms, []));            // 最小化
        next.Window = IntPtr.Zero;                                 // まだ起きていない部屋は、いつ出るか分からない
        Assert.Empty(BoxController.Staying(rooms, [next]));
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
    public void 左に並べると_頼んだ部屋が左に映る()
    {
        var layout = Layout("a", "b", "c");

        Assert.True(layout.TileLeft("b"));
        Assert.Equal(["b", "a"], layout.Shown);
        Assert.Equal("b", layout.Active);
        layout.TileLeft("c");   // 並びを出しているときは右を残す
        Assert.Equal(["c", "a"], layout.Shown);
        layout.TileLeft("a");   // 右の部屋を左へ＝左右を入れ替える
        Assert.Equal(["a", "c"], layout.Shown);
        layout.TileLeft("a");   // もう左にいる
        Assert.Equal(["a", "c"], layout.Shown);
    }

    [Fact]
    public void タブの順を変えても_選んでいる部屋と並びは変わらない()
    {
        var layout = Layout("a", "b", "c");
        layout.TileRight("b");

        Assert.True(layout.Move("a", 2));
        Assert.Equal(["b", "c", "a"], layout.Rooms);
        Assert.Equal(["a", "b"], layout.Shown);
        Assert.False(layout.Move("a", 9));   // もう端
    }

    // 窓は (100,100)-(1100,800)、帯は上の 36px。
    [Theory]
    [InlineData(500, 110, 2, false, "Reorder")]
    [InlineData(500, 146, 2, false, "Reorder")]      // 帯から少し外れただけ
    [InlineData(200, 400, 2, false, "TileLeft")]
    [InlineData(900, 400, 2, false, "TileRight")]
    [InlineData(1500, 400, 2, false, "NewWindow")]
    [InlineData(1500, 400, 2, true, "OtherBox")]
    [InlineData(1500, 400, 1, true, "OtherBox")]     // 最後の 1 つも、別の窓へは移せる
    [InlineData(1500, 400, 1, false, "None")]        // 1 つしか無い部屋は、もう単独の窓
    [InlineData(200, 400, 1, false, "None")]
    public void タブを離した場所で_起きることが決まる(int x, int y, int rooms, bool other, string expected)
        => Assert.Equal(expected, BoxTabDrop.Decide(x, y, new(100, 100, 1100, 136), new(100, 136, 1100, 800), 600, rooms, () => other).ToString());

    [Fact]
    public void 離した場所の窓は_モニタからはみ出さない()
    {
        var area = new ScreenRect(0, 0, 1920, 1040);
        Assert.Equal(new ScreenRect(440, 282, 1440, 982), BoxTabDrop.WindowAt(500, 300, 1000, 700, area));
        Assert.Equal(new ScreenRect(920, 340, 1920, 1040), BoxTabDrop.WindowAt(1900, 1000, 1000, 700, area));
        Assert.Equal(area, BoxTabDrop.WindowAt(1900, 1000, 3000, 2000, area));
    }

    [Fact]
    public void 移した部屋の窓の場所は_起動の引数で渡る()
    {
        var at = new ScreenRect(-1200, 40, -200, 740);
        string[] args = ["--workspace", _root, .. StartupArguments.FormatBoundsArgument(at).Split(' ')];

        Assert.Equal(at, StartupArguments.TryGetBounds(args));
        var request = StartupArguments.Parse(args);
        Assert.Equal(_root, request.WorkspaceFolder);
        Assert.False(request.HasItems);
        Assert.Null(StartupArguments.TryGetBounds(["--at", "1,2,3"]));
        Assert.Null(StartupArguments.TryGetBounds(["--at", "1,2,0,5"]));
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
        // 役の名前は PC 全体で共通なので、同時に走る別のテスト実行と重ならない番号にする。
        var box = -Environment.ProcessId;
        Assert.True(BoxRevival.TryTakeTurn(box));
        Assert.False(BoxRevival.TryTakeTurn(box));
    }

    [Fact]
    public void 開いていたものが無ければ_部屋を起こさず開始画面から始まる()
    {
        using var box = new BoxController(new BoxStateStore(Path.Combine(_root, "none.json")), remembers: true);
        box.Start(ExternalOpenRequest.Empty);

        Assert.True(box.AtStart);
        Assert.Empty(box.Rooms);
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
    public void タブの印は_人の番を作業中より先に出し_終わった部屋には出さない()
    {
        var room = new BoxRoom { Folder = @"C:\仕事" };
        room.Describe("仕事");
        Assert.Equal((0, false, @"C:\仕事", "仕事"), (room.Attention, room.ShowsWorking, room.ToolTip, room.SpokenName));

        room.Report = new RoomReport { IsWorking = true };
        room.Describe("仕事");
        Assert.True(room.ShowsWorking);
        Assert.Equal("仕事、Claude Code が作業中", room.SpokenName);

        room.Report = new RoomReport { IsWorking = true, Attention = 2 };
        room.Describe("仕事");
        Assert.Equal((2, false, "仕事、あなたの番 2 件"), (room.Attention, room.ShowsWorking, room.SpokenName));
        Assert.Contains("あなたの番 2 件", room.ToolTip);

        room.HasEnded = true;
        room.Describe("仕事");
        Assert.Equal((0, false, "仕事"), (room.Attention, room.ShowsWorking, room.SpokenName));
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
