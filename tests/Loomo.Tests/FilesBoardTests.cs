using System.IO;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.App.ViewModels;

namespace sk0ya.Loomo.Tests;

/// <summary>箱のファイル一覧（§26.10）：カラムが、開いているワークスペースをタブの左から受け持つ。</summary>
public sealed class FilesBoardTests : IDisposable
{
    private readonly string _base = Path.Combine(Path.GetTempPath(), $"loomo-board-{Guid.NewGuid():N}");
    private readonly Rooms _rooms = new();
    private readonly List<FilesBoardViewModel> _boards = [];
    private readonly string _a, _b, _c, _d, _e;

    public FilesBoardTests() => (_a, _b, _c, _d, _e) = (Folder("a"), Folder("b"), Folder("c"), Folder("d"), Folder("e"));

    private string Folder(string name)
    {
        var path = Path.Combine(_base, name);
        Directory.CreateDirectory(Path.Combine(path, "src"));
        File.WriteAllText(Path.Combine(path, $"{name}.txt"), name);
        return path;
    }

    public void Dispose()
    {
        foreach (var board in _boards)
            board.Dispose();
        try { Directory.Delete(_base, recursive: true); } catch { /* 一時フォルダーの削除失敗は無視 */ }
    }

    private string StorePath => Path.Combine(_base, "files.json");

    private FilesBoardViewModel Open(params FilesTab[] tabs)
    {
        var board = new FilesBoardViewModel(new FilesBoardStore(StorePath), _rooms,
            new FilesBoardServices(new FakeFilePlacesProvider(), new FileOperationHistory()))
        {
            Inherited = folder => folder == _e ? new FilesColumnSnapshot { CurrentFolder = Path.Combine(_e, "src") } : null,
        };
        _boards.Add(board);
        board.SetTabs(tabs);
        board.Open();
        return board;
    }

    private static FilesTab Tab(string folder, bool active = false) => new(folder, Path.GetFileName(folder), [folder], active);
    private static FilesTab Closed(string folder) => Tab(folder) with { IsOpen = false };
    private static FilesPlace Workspace(string folder) => new(Path.GetFileName(folder), folder, FilesPlaceKind.Workspace);
    private static FilesPlaceGroup Group(FilesBoardViewModel board, string name) => board.Places.Groups.Single(g => g.Name == name);
    private static string[] Shown(FilesBoardViewModel board) => [.. board.Columns.Select(c => c.Tab.Label)];

    private static void Run(Action body) => TestDispatcher.Run(() => { body(); return Task.CompletedTask; });

    [Fact]
    public void 四つにすると左から4つ_一つならいま選んでいるもの() => Run(() =>
    {
        var board = Open(Tab(_a), Tab(_b), Tab(_c, active: true), Tab(_d), Tab(_e));
        Assert.Equal(["c"], Shown(board));

        board.ColumnCount = 4;
        Assert.Equal(["a", "b", "c", "d"], Shown(board));
        Assert.Equal([_a, _b, _c, _d], board.Columns.Select(c => c.Content.CurrentFolder));

        board.ColumnCount = 1;
        board.SetTabs([Tab(_a), Tab(_b, active: true), Tab(_c)]);
        Assert.Equal(["b"], Shown(board));
    });

    [Fact]
    public void 開いている数が足りなくても分け_余りはいま選んでいるもの() => Run(() =>
    {
        var board = Open(Tab(_a, true), Tab(_b), Tab(_c));
        board.ColumnCount = 4;
        Assert.Equal(["a", "b", "c", "a"], Shown(board));
        var a = board.Columns[0].Content;
        a.Navigate(Path.Combine(_a, "src"));
        Assert.Equal(_a, board.Columns[3].Content.CurrentFolder);

        board.SetTabs([Tab(_c), Tab(_a, true), Tab(_b), Tab(_d)]);
        Assert.Equal(["c", "a", "b", "d"], Shown(board));
        Assert.Same(a, board.Columns[1].Content);   // 見ていた場所ごと動く

        board.SetTabs([Tab(_a, true), Tab(_d)]);
        Assert.Equal(4, board.Columns.Count);
        Assert.Equal(["a", "d"], Shown(board)[..2]);
    });

    [Fact]
    public void 一つだけ開いていても4つに分けられ_隣を替えても見ていた場所は動かない() => Run(() =>
    {
        var board = Open(Tab(_a, true));
        board.SetTabs([Tab(_a, true)], [Closed(_b)]);
        board.ColumnCount = 4;
        Assert.Equal(["a", "a", "a", "a"], Shown(board));
        Assert.Equal(4, board.Columns.Select(c => c.Content).Distinct().Count());
        var third = board.Columns[2].Content;
        third.Navigate(Path.Combine(_a, "src"));

        board.Choose(board.Columns[0], board.ClosedTabs[0]);
        Assert.Equal(["b", "a", "a", "a"], Shown(board));
        Assert.Same(third, board.Columns[2].Content);

        // 余りの枚は、別のタブへ移っても見ていたもののまま。
        board.SetTabs([Tab(_a), Tab(_c, true)], [Closed(_b)]);
        Assert.Equal(["b", "c", "a", "a"], Shown(board));
        Assert.Same(third, board.Columns[2].Content);
    });

    [Fact]
    public void 開いていないワークスペースは畳んで並び_押すと開かずに中を見られる() => Run(() =>
    {
        var board = Open(Tab(_a, true));
        board.SetTabs([Tab(_a, true)], [Closed(_b), Closed(_c)]);
        Assert.Equal([_a], Group(board, "ワークスペース").Items.Select(i => i.FullPath));
        var closed = Group(board, FilesPlaces.ClosedWorkspaces);
        Assert.False(closed.IsExpanded);
        Assert.Equal([_b, _c], closed.Items.Select(i => i.FullPath));

        board.OpenPlace(Workspace(_b));
        Assert.Equal(["b"], Shown(board));
        Assert.Empty(_rooms.OpenedWorkspaces);
        var column = board.Columns[0].Content;
        Assert.False(column.HasRoom);
        column.Navigate(Path.Combine(_b, "src"));
        Assert.False(column.Pins.CanPin(column.CurrentFolder));   // 留めるのは部屋の持ち物
        board.OpenPlace(Workspace(_b));                            // もう 1 度押すと根へ
        Assert.Equal(_b, column.CurrentFolder);

        // 開くと、見ていた場所のまま部屋の要る操作も選べる。
        board.SetTabs([Tab(_a), Tab(_b, true)], [Closed(_c)]);
        Assert.Same(column, board.Columns[0].Content);
        Assert.True(column.HasRoom);
        Assert.Equal([_a, _b], Group(board, "ワークスペース").Items.Select(i => i.FullPath));
    });

    [Fact]
    public void 消えたワークスペースを出すと見つからないと知らせる() => Run(() =>
    {
        var board = Open(Tab(_a, true));
        var gone = Path.Combine(_base, "gone");
        board.SetTabs([Tab(_a, true)], [Closed(gone)]);
        board.OpenPlace(Workspace(gone));
        Assert.True(board.Columns[0].Content.IsFolderMissing);
        Assert.Contains("見つかりません", board.Columns[0].Content.EmptyMessage);
    });

    [Fact]
    public void ワークスペースを開くと一覧を閉じて箱に頼む() => Run(() =>
    {
        var board = Open(Tab(_a, true));
        var closed = 0;
        board.CloseRequested += () => closed++;
        board.OpenWorkspace(_b);
        Assert.Equal(1, closed);
        Assert.Equal([_b], _rooms.OpenedWorkspaces);
    });

    [Fact]
    public void 場所の開け閉めと幅_枚ごとの場所は次も同じ() => Run(() =>
    {
        var board = Open(Tab(_a, true));
        board.SetTabs([Tab(_a, true)], [Closed(_b)]);
        board.ColumnCount = 4;
        board.Choose(board.Columns[3], board.ClosedTabs[0]);
        board.Columns[2].Content.Navigate(Path.Combine(_a, "src"));
        Group(board, FilesPlaces.ClosedWorkspaces).IsExpanded = true;
        Group(board, "ワークスペース").IsExpanded = false;
        board.PlacesWidth = 300;
        board.Dispose();

        var next = new FilesBoardViewModel(new FilesBoardStore(StorePath), _rooms, new FilesBoardServices(new FakeFilePlacesProvider(), new FileOperationHistory()));
        _boards.Add(next);
        next.SetTabs([Tab(_a, true)], [Closed(_b)]);
        next.Open();
        Assert.Equal(["a", "a", "a", "b"], Shown(next));
        Assert.Equal([_a, _a, Path.Combine(_a, "src"), _b], next.Columns.Select(c => c.Content.CurrentFolder));
        Assert.True(Group(next, FilesPlaces.ClosedWorkspaces).IsExpanded);
        Assert.False(Group(next, "ワークスペース").IsExpanded);
        Assert.Equal(300, next.PlacesWidth);
    });

    [Fact]
    public void 場所は中身の変わらない見出しを作り直さず_ピン留めをその場で映す() => Run(() =>
    {
        var board = Open(Tab(_a, true));
        var workspaces = Group(board, "ワークスペース");
        var items = workspaces.Items;
        board.SetTabs([Tab(_a, true)]);
        Assert.Same(workspaces, Group(board, "ワークスペース"));
        Assert.Same(items, workspaces.Items);

        board.Columns[0].Content.Pins.Pin(Path.Combine(_a, "src"));
        Assert.Equal(Path.Combine(_a, "src"), Group(board, "ピン留め").Items.Single().FullPath);
    });

    [Fact]
    public void 選び直したカラムはそこに留まり_そのワークスペースを閉じると既定へ戻る() => Run(() =>
    {
        var board = Open(Tab(_a, true), Tab(_b), Tab(_e));
        board.ColumnCount = 2;

        board.Choose(board.Columns[0], Tab(_e));
        Assert.Equal(["e", "b"], Shown(board));
        board.SetTabs([Tab(_b), Tab(_a, true), Tab(_e)]);
        Assert.Equal(["e", "a"], Shown(board));

        board.SetTabs([Tab(_b), Tab(_a, true)]);
        Assert.Equal(["b", "a"], Shown(board));
    });

    [Fact]
    public void 同じワークスペースを2枚で別々に見られる() => Run(() =>
    {
        var board = Open(Tab(_a, true), Tab(_b));
        board.ColumnCount = 2;
        board.Choose(board.Columns[1], Tab(_a));

        Assert.Equal(["a", "a"], Shown(board));
        Assert.NotSame(board.Columns[0].Content, board.Columns[1].Content);
        board.Columns[1].Content.Navigate(Path.Combine(_a, "src"));
        Assert.Equal(_a, board.Columns[0].Content.CurrentFolder);
    });

    [Fact]
    public void 一つのときに選び直しても_タブを移ると選んでいるものへ戻る() => Run(() =>
    {
        var board = Open(Tab(_a, true), Tab(_b), Tab(_c));
        board.Choose(board.Columns[0], Tab(_c));
        Assert.Equal(["c"], Shown(board));

        board.SetTabs([Tab(_a), Tab(_b, true), Tab(_c)]);
        Assert.Equal(["b"], Shown(board));
    });

    [Fact]
    public void 場所を頼まれると_そのワークスペースのカラムで出し_無ければ操作しているカラムを替える() => Run(() =>
    {
        var board = Open(Tab(_a, true), Tab(_b), Tab(_c));
        board.ColumnCount = 2;

        board.Reveal(_b, Path.Combine(_b, "src"));
        Assert.Equal(Path.Combine(_b, "src"), board.Columns[1].Content.CurrentFolder);
        Assert.Same(board.Columns[1], board.ActiveColumn);

        board.Reveal(_c, Path.Combine(_c, "c.txt"));
        Assert.Equal(["a", "c"], Shown(board));
        Assert.Equal(Path.Combine(_c, "c.txt"), board.Columns[1].Content.PendingSelection);
    });

    [Fact]
    public void 枚数と大きさと場所は次も同じ_覚えが無ければペインだった頃の場所() => Run(() =>
    {
        var board = Open(Tab(_a, true), Tab(_b));
        board.ColumnCount = 2;
        board.Resize(0.5, 0.4);
        board.Columns[1].Content.Navigate(Path.Combine(_b, "src"));
        board.Dispose();

        var next = Open(Tab(_e, true), Tab(_b));
        Assert.Equal(["e", "b"], Shown(next));
        Assert.Equal((0.5, 0.4), (next.Width, next.Height));
        Assert.Equal(Path.Combine(_e, "src"), next.Columns[0].Content.CurrentFolder);
        Assert.Equal(Path.Combine(_b, "src"), next.Columns[1].Content.CurrentFolder);
    });

    [Fact]
    public void 開いたままLoomoを終えても枚ごとのワークスペースは次も同じ() => Run(() =>
    {
        var board = Open(Tab(_a, true));
        board.SetTabs([Tab(_a, true)], [Closed(_b)]);
        board.ColumnCount = 4;
        board.Choose(board.Columns[1], board.ClosedTabs[0]);
        board.Columns[1].Content.Navigate(Path.Combine(_b, "src"));
        board.SetTabs([], [Closed(_a), Closed(_b)]);   // 部屋が先に閉じる
        board.Dispose();

        var next = Open();
        next.SetTabs([Tab(_a, true)], [Closed(_b)]);
        Assert.Equal(["a", "b", "a", "a"], Shown(next));
        Assert.Equal(Path.Combine(_b, "src"), next.Columns[1].Content.CurrentFolder);
    });

    [Fact]
    public void ファイルを開くと一覧を閉じてその部屋へ_名前の変更は閉じずに知らせる() => Run(() =>
    {
        var board = Open(Tab(_a, true), Tab(_b));
        board.ColumnCount = 2;
        var closed = 0;
        board.CloseRequested += () => closed++;
        var column = board.Columns[1].Content;

        column.RenameEntry(column.Entries.Single(e => e.Name == "b.txt"), "c.txt");
        Assert.Equal(0, closed);
        var moved = _rooms.Orders.Single(o => o.Order.Kind == FilesOrderKind.Moved);
        Assert.Equal((Path.Combine(_b, "b.txt"), Path.Combine(_b, "c.txt")), (moved.Order.Path, moved.Order.Other));

        column.OpenFile(Path.Combine(_b, "c.txt"));
        Assert.Equal(1, closed);
        Assert.Equal((_b, Path.Combine(_b, "c.txt")), _rooms.Opened.Single());
    });

    [Fact]
    public void ピン留めは部屋に頼み_返ってきた一覧を出す() => Run(() =>
    {
        var board = Open(Tab(_a, true));
        var column = board.Columns[0].Content;
        column.Navigate(Path.Combine(_a, "src"));
        Assert.True(column.Pins.CanPin(column.CurrentFolder));

        column.Pins.Pin(column.CurrentFolder);

        Assert.Equal([Path.Combine(_a, "src")], _rooms.Pins);
        Assert.False(column.Pins.CanPin(column.CurrentFolder));
    });

    [Fact]
    public void 参照の更新は_聞いて_当てて_済んだら知らせる()
    {
        var stages = new List<string>();
        var settings = new sk0ya.Loomo.Core.Settings.LspSettings { UpdateReferencesOnFileMove = sk0ya.Loomo.Core.Settings.FileMoveReferenceUpdate.Prompt };
        var answer = FileMoveReferenceAnswer.Update;
        var sut = new BoxFileMoveParticipant(_ => (order, _) =>
        {
            stages.Add(order.Stage);
            return Task.FromResult<InstanceRelay.Reply?>(new InstanceRelay.Reply(true, Payload: "3"));
        }, settings, prompt => { Assert.Equal(("a.txt", 3), (prompt.Name, prompt.FileCount)); return answer; });
        string from = Path.Combine(_a, "a.txt"), to = Path.Combine(_a, "z.txt");

        sut.BeforeMove(from, to, false);
        sut.AfterMove(from, to, false);
        Assert.Equal([FileMoveOrder.Ask, FileMoveOrder.Apply, FileMoveOrder.Done], stages);

        stages.Clear();
        sut.BeforeMove(from, to, false);
        sut.MoveFailed(from, to, false);
        Assert.Equal([FileMoveOrder.Ask, FileMoveOrder.Apply, FileMoveOrder.Failed], stages);

        stages.Clear();
        answer = FileMoveReferenceAnswer.Skip;
        sut.BeforeMove(from, to, false);
        sut.MoveFailed(from, to, false);
        Assert.Equal([FileMoveOrder.Ask], stages);
    }

    private sealed class Rooms : IFilesRooms
    {
        public List<string> Pins { get; } = [];
        public List<(string Folder, string Path)> Opened { get; } = [];
        public List<(string Folder, FilesOrder Order)> Orders { get; } = [];

        public Task<FilesFacts?> FactsAsync(string folder) => Task.FromResult<FilesFacts?>(new FilesFacts([.. Pins], [], []));

        public Task<FilesFacts?> PinAsync(string folder, FilesPin pin)
        {
            if (pin.On) Pins.Add(pin.Path); else Pins.Remove(pin.Path);
            return FactsAsync(folder);
        }

        public List<string> OpenedWorkspaces { get; } = [];
        public void OpenWorkspace(string folder) => OpenedWorkspaces.Add(folder);
        public void OpenFile(string folder, string path) => Opened.Add((folder, path));
        public void Do(string folder, FilesOrder order) => Orders.Add((folder, order));
    }
}
