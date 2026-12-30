using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.App.ViewModels;

namespace sk0ya.Loomo.Tests;

/// <summary>箱のタイトルバーの「動いているもの」（§24.54）：全部の部屋のぶんをワークスペースごとに並べる。</summary>
public sealed class RunningBoardTests
{
    private static readonly DateTime Now = new(2026, 12, 30, 3, 0, 0, DateTimeKind.Utc);
    private readonly List<BoxRoom> _rooms = [];
    private readonly List<BoxRoom> _shown = [];

    private RunningBoardViewModel Board() => new(_rooms, _shown.Add);

    private static RunningEntry Entry(Guid tab, string title, bool attention = false)
        => new($"claude:{tab}", RunningEntryKind.Claude, title, "", Now, attention ? RunningEntryTone.Attention : RunningEntryTone.Normal,
            CanStop: !attention, attention ? RunningEntries.AttentionGroup : RunningEntries.RunningGroup);

    private BoxRoom Room(string label, params RunningEntry[] entries)
    {
        var room = new BoxRoom { Label = label, Running = entries, Attention = entries.Count(e => e.Tone == RunningEntryTone.Attention) };
        _rooms.Add(room);
        return room;
    }

    private static string[] Text(RunningBoardViewModel board)
        => [.. board.Rows.Select(r => r is RunningRoomRow room ? $"[{room.Label}]" : ((RunningItemViewModel)r).Title)];

    [Fact]
    public void タブの順にワークスペースごとに並べ_何も動いていない部屋は出さない()
    {
        Room("Loomo", Entry(Guid.NewGuid(), "a", attention: true), Entry(Guid.NewGuid(), "b"));
        Room("静かな部屋");
        Room("Editor", Entry(Guid.NewGuid(), "c"));
        var board = Board();

        board.Refresh();

        Assert.Equal(["[Loomo]", "a", "b", "[Editor]", "c"], Text(board));
        Assert.Equal((3, 1, false), (board.Count, board.Attention, board.IsEmpty));
        Assert.Equal("動いているもの 3 件、あなたの番 1 件", board.SpokenName);
    }

    [Fact]
    public void 引き直しや並べ替えで_行の実体と選択を保つ()
    {
        var (a, b) = (Guid.NewGuid(), Guid.NewGuid());
        var loomo = Room("Loomo", Entry(a, "a"), Entry(b, "b"));
        Room("Editor", Entry(Guid.NewGuid(), "c"));
        var board = Board();
        board.Refresh();
        var row = board.Rows[2];
        board.Selected = row;

        loomo.Running = [Entry(b, "b2", attention: true), Entry(a, "a")];
        _rooms.Reverse();
        board.Refresh();

        Assert.Equal(["[Editor]", "c", "[Loomo]", "b2", "a"], Text(board));
        Assert.Same(row, board.Rows[3]);
        Assert.Same(row, board.Selected);
    }

    [Fact]
    public void 開くと人の番のものを選び_終わって行が消えても画面は残し_閉じたら片付ける()
    {
        var waiting = Guid.NewGuid();
        Room("Loomo", Entry(Guid.NewGuid(), "a"));
        var editor = Room("Editor", Entry(waiting, "聞いている", attention: true));
        var board = Board();

        board.Open();
        Assert.Equal("聞いている", Assert.IsType<RunningItemViewModel>(board.Selected).Title);
        Assert.Equal(waiting, board.Peek?.TabId);

        editor.Running = [];
        board.Refresh();
        Assert.Null(board.Selected);
        Assert.Equal(waiting, board.Peek?.TabId);

        board.Close();
        Assert.Null(board.Peek);
        board.Refresh();
        Assert.Null(board.Peek);   // 閉じている間は画面を取りに行かない
    }

    [Fact]
    public void 行を押すとその部屋を前に出す()
    {
        var room = Room("Loomo", Entry(Guid.NewGuid(), "a"));
        var board = Board();
        board.Refresh();

        board.Go((RunningItemViewModel)board.Rows[1]);

        Assert.Equal([room], _shown);
    }

    [Fact]
    public void 部屋から箱へ送っても一覧は変わらない()
    {
        var sent = new RoomRunning(42, [Entry(Guid.NewGuid(), "a", attention: true) with { Detail = "長い\n返事" }]);

        var received = BoxOps.Read<RoomRunning>(BoxOps.Write(sent))!;

        Assert.Equal(sent.Entries, received.Entries);
    }

    [Fact]
    public async Task 受け口は_頼んできたプロセスを自分で確かめる()
    {
        var pipe = "loomo-sender-" + Guid.NewGuid().ToString("N");
        var sender = 0;
        using var server = new InstanceRelayServer(pipe)
        {
            Operations = m =>
            {
                sender = m.Sender;
                return Task.FromResult<InstanceRelay.Reply?>(new InstanceRelay.Reply(true));
            },
        };

        var reply = await InstanceRelay.SendAsync(pipe, new InstanceRelay.Message("x") { Sender = 1 }, TimeSpan.FromSeconds(10));

        Assert.True(reply?.Ok);
        Assert.Equal(Environment.ProcessId, sender);
    }
}
