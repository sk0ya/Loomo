using System.Diagnostics;
using System.IO.Pipes;
using sk0ya.Loomo.Services.Terminal;

namespace sk0ya.Loomo.Tests;

/// <summary>スレッドプールをわざと塞ぐので、ほかのテストと並べない。</summary>
[CollectionDefinition(nameof(OverlappedPipeStreamTests), DisableParallelization = true)]
public sealed class OverlappedPipeStreamCollection;

/// <summary>端末のパイプはスレッドプールを通さない（§34.16）。</summary>
[Collection(nameof(OverlappedPipeStreamTests))]
public sealed class OverlappedPipeStreamTests : IDisposable
{
    private readonly OverlappedPipeStream _server;
    private readonly OverlappedPipeStream _client;

    public OverlappedPipeStreamTests()
    {
        var name = $"loomo-test-{Guid.NewGuid():N}";
        var server = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        var client = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous);
        var accepted = server.WaitForConnectionAsync();
        client.Connect(5000);
        accepted.Wait(5000);
        (_server, _client) = (new(server), new(client));
    }

    public void Dispose()
    {
        _client.Dispose();
        _server.Dispose();
    }

    [Fact]
    public void スレッドプールが塞がっていても_読み待ちのまま書けて_すぐ往復する()
    {
        var echo = Start(() =>
        {
            var buffer = new byte[64];
            while (_server.Read(buffer) is > 0 and var n) _server.Write(buffer.AsSpan(0, n));
        });
        using var release = new ManualResetEventSlim();
        var blocked = Enumerable.Range(0, ThreadPool.ThreadCount + 24)
            .Select(_ => Task.Run(() => release.Wait(TimeSpan.FromSeconds(20)))).ToArray();
        var behind = Task.Run(() => { });
        try
        {
            var clock = Stopwatch.StartNew();
            for (var i = 0; i < 5; i++)
            {
                _client.Write("hello"u8);
                var reply = new byte[5];
                _client.ReadExactly(reply);
                Assert.Equal("hello"u8.ToArray(), reply);
            }
            Assert.False(behind.IsCompleted, "プールが塞がっていないので、確かめたことにならない");
            Assert.InRange(clock.ElapsedMilliseconds, 0, 1000);   // プール経由だと 1 往復で約 2 秒
        }
        finally
        {
            release.Set();
            Task.WaitAll(blocked);
        }
        _client.Dispose();
        Assert.True(echo.Join(5000));
    }

    [Fact]
    public void 閉じると待っている読みが起き_相手には終わりが届く()
    {
        Exception? thrown = null;
        var reading = Start(() => thrown = Record.Exception(() => _client.Read(new byte[8])));
        Thread.Sleep(100);
        var peer = -1;
        var other = Start(() => peer = _server.Read(new byte[8]));

        _client.Dispose();

        Assert.True(reading.Join(5000));
        Assert.IsType<ObjectDisposedException>(thrown);
        Assert.True(other.Join(5000));
        Assert.Equal(0, peer);
        Assert.Throws<ObjectDisposedException>(() => _client.Write("x"u8));
    }

    [Fact]
    public void 大きなひとかたまりも欠けずに届く()
    {
        var sent = new byte[3 * 1024 * 1024];
        Random.Shared.NextBytes(sent);
        var writing = Start(() => _server.Write(sent));
        var got = new byte[sent.Length];
        _client.ReadExactly(got);
        Assert.True(writing.Join(5000));
        Assert.Equal(sent, got);
    }

    private static Thread Start(ThreadStart body)
    {
        var thread = new Thread(body) { IsBackground = true };
        thread.Start();
        return thread;
    }
}
