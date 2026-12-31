using System.Net;
using System.Net.Sockets;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.App.ViewModels;

namespace sk0ya.Loomo.Tests;

/// <summary>新しいタブに並べる、動いているローカルのサーバー（§41.15）。</summary>
public class LocalServersTests
{
    private static readonly Dictionary<int, (int Parent, string Name)> Processes = new()
    {
        [100] = (1, "pwsh.exe"), [110] = (100, "npm.exe"), [111] = (110, "node.exe"),
        [200] = (2, "sk0ya.Loomo.Pty.Host.exe"), [201] = (200, "pwsh.exe"), [202] = (201, "python.exe"),
        [300] = (3, "Discord.exe"),
    };

    private static readonly LocalServerTerminal[] Terminals = [new(100, "shop-front", "npm run dev")];

    private static BrowserHistoryEntry Visit(string url, string? title = null, int minutesAgo = 0)
        => new() { Url = url, Title = title, LastVisitedUtc = new DateTime(2026, 12, 31, 0, 0, 0, DateTimeKind.Utc).AddMinutes(-minutesAgo) };

    [Fact]
    public void ターミナルのものと前に開いたものだけを並べる()
    {
        var servers = LocalServers.Choose([(6463, 300), (8765, 300), (5173, 111), (8000, 202)], Processes, Terminals,
            [Visit("http://localhost:8765/a/b", "見本")]);

        Assert.Equal(
        [
            new LocalServer("http://localhost:5173/", "localhost:5173", "shop-front  ·  npm run dev"),
            new LocalServer("http://localhost:8000/", "localhost:8000", "ほかのターミナル  ·  python"),
            new LocalServer("http://localhost:8765/", "localhost:8765", "見本"),
        ], servers);
    }

    [Fact]
    public void 前に開いたものでも止まっていれば出さない()
        => Assert.Empty(LocalServers.Choose([(6463, 300)], Processes, Terminals, [Visit("http://localhost:5173/")]));

    [Fact]
    public void その都度割り当てられる番号は前に開いたときだけ出す()
    {
        Assert.Empty(LocalServers.Choose([(51234, 111)], Processes, Terminals, []));
        Assert.Single(LocalServers.Choose([(51234, 111)], Processes, Terminals, [Visit("http://127.0.0.1:51234/")]));
    }

    [Fact]
    public void 最後に開いたときの方式で開く()
        => Assert.Equal("https://localhost:5001/", LocalServers.Choose([(5001, 111)], Processes, Terminals,
            [Visit("http://localhost:5001/", minutesAgo: 5), Visit("https://localhost:5001/x")]).Single().Url);

    [Theory]
    [InlineData("http://localhost:5173/", true)]
    [InlineData("http://[::1]:5173/", true)]
    [InlineData("https://127.0.0.1/", true)]
    [InlineData("https://example.com/", false)]
    [InlineData("file:///C:/a.html", false)]
    [InlineData("about:blank", false)]
    [InlineData(null, false)]
    public void 自分のパソコンのサーバーだけを拾う(string? url, bool expected)
        => Assert.Equal(expected, LocalServers.LocalUri(url) is not null);

    [Fact]
    public void 待ち受けを始めたポートが見つかる()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        Assert.Contains((port, Environment.ProcessId), ListeningPorts.ReachableFromLocalhost());
        Assert.Contains(Environment.ProcessId, ListeningPorts.OwnersOf(port));
    }

    [Fact]
    public void 調べ直しても選んだ行はそのまま()
    {
        var list = new LocalServerListViewModel();
        list.Apply([new("b", "b", "1"), new("c", "c", "1")]);
        list.Move(1);
        var selected = list.Selected;
        list.Apply([new("a", "a", "1"), new("b", "b", "2")]);

        Assert.Same(selected, list.Selected);
        Assert.Equal(["a", "b"], list.Rows.Select(r => r.Url));
        Assert.Equal("2", list.Rows[1].Detail);
        list.Move(5);
        Assert.Equal("b", list.Selected?.Url);
        list.Move(-9);
        Assert.Null(list.Selected);
    }
}
