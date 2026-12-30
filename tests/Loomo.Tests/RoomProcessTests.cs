using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.Core.Settings;

namespace sk0ya.Loomo.Tests;

/// <summary>入口（Loomo.App）と部屋（Loomo.Room）の間の約束。</summary>
public sealed class RoomProcessTests
{
    [Fact]
    public void 入口が渡した要求を部屋がそのまま受け取る()
    {
        var request = new ExternalOpenRequest(@"C:\仕事 場\app", [@"C:\a b\""引用"".txt", @"C:\末尾\"], ["https://example.com/?a=1&b=2"]);

        var start = RoomSupervisor.BuildStartInfo("room.exe", request, 1234);
        var received = RoomProcess.Parse([.. start.ArgumentList]);

        Assert.Equal(1234, received.Supervisor);
        Assert.Equal(request.WorkspaceFolder, received.Request.WorkspaceFolder);
        Assert.Equal(request.Files, received.Request.Files);
        Assert.Equal(request.Urls, received.Request.Urls);
    }

    [Fact]
    public void 開くものが無ければ空の要求になる()
    {
        var start = RoomSupervisor.BuildStartInfo("room.exe", ExternalOpenRequest.Empty, 1);

        Assert.True(RoomProcess.Parse([.. start.ArgumentList]).Request.IsEmpty);
        Assert.DoesNotContain(RoomProcess.OpenOption, start.ArgumentList);
    }

    [Fact]
    public void 単独で起きた部屋には付き添いが居ない()
    {
        var process = RoomProcess.Parse([]);

        Assert.Null(process.Supervisor);
        Assert.False(process.IsSupervised);
    }

    [Fact]
    public void Loomo_でないプロセスは付き添いと見なさない()
        => Assert.False(LoomoExecutables.IsAlive(Environment.ProcessId));

    [Fact]
    public async Task 入口の受け口は問い合わせと開いてを部屋へ取り次ぐ()
    {
        string entrance = $"sk0ya.Loomo.Relay.Test.{Guid.NewGuid():N}", roomPipe = entrance + ".room";
        using var room = new InstanceRelayServer(roomPipe);
        room.SetFolders([@"C:\work"]);
        var opened = new List<ExternalOpenRequest>();
        room.SetHandler(opened.Add);
        using var relay = new InstanceRelayServer(entrance, m => InstanceRelay.SendAsync(roomPipe, m, TimeSpan.FromSeconds(5)));

        var probe = await InstanceRelay.SendAsync(entrance, new InstanceRelay.Message("probe"), TimeSpan.FromSeconds(10));
        var open = await InstanceRelay.SendAsync(entrance, new InstanceRelay.Message("open", Files: [@"C:\a.txt"]), TimeSpan.FromSeconds(10));

        Assert.Equal([@"C:\work"], probe!.Folders!);
        Assert.True(open!.Ok);
        Assert.Equal([@"C:\a.txt"], Assert.Single(opened).Files);
    }

    [Fact]
    public async Task 部屋が答えなければ渡せなかったと答える()
    {
        var name = $"sk0ya.Loomo.Relay.Test.{Guid.NewGuid():N}";
        using var relay = new InstanceRelayServer(name, _ => Task.FromResult<InstanceRelay.Reply?>(null));

        var reply = await InstanceRelay.SendAsync(name, new InstanceRelay.Message("open", Files: [@"C:\a.txt"]), TimeSpan.FromSeconds(5));

        Assert.False(reply!.Ok);
    }
}
