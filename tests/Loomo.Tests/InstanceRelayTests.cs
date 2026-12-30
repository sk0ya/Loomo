using sk0ya.Loomo.App.Services;

namespace sk0ya.Loomo.Tests;

public sealed class InstanceRelayTests
{
    private static string UniquePipe() => $"sk0ya.Loomo.Relay.Test.{Guid.NewGuid():N}";

    [Fact]
    public async Task Probe_answers_the_current_folders()
    {
        var name = UniquePipe();
        using var server = new InstanceRelayServer(name);
        server.SetFolders([@"C:\work\app", @"C:\libs\shared"]);

        var reply = await InstanceRelay.SendAsync(name, new InstanceRelay.Message("probe"), TimeSpan.FromSeconds(5));

        Assert.NotNull(reply);
        Assert.True(reply.Ok);
        Assert.Equal([@"C:\work\app", @"C:\libs\shared"], reply.Folders!);
        Assert.NotEqual(default, reply.LastActiveUtc);
    }

    [Fact]
    public async Task Requests_that_arrive_before_the_handler_are_queued_and_delivered()
    {
        var name = UniquePipe();
        using var server = new InstanceRelayServer(name);

        var reply = await InstanceRelay.SendAsync(name,
            new InstanceRelay.Message("open", Files: [@"C:\a.txt"], Urls: ["https://example.com/"]),
            TimeSpan.FromSeconds(5));
        Assert.True(reply?.Ok);

        var received = new List<ExternalOpenRequest>();
        server.SetHandler(received.Add);

        var request = Assert.Single(received);
        Assert.Equal([@"C:\a.txt"], request.Files);
        Assert.Equal(["https://example.com/"], request.Urls);
    }

    [Fact]
    public async Task Requests_after_the_handler_go_straight_to_it()
    {
        var name = UniquePipe();
        using var server = new InstanceRelayServer(name);
        var received = new TaskCompletionSource<ExternalOpenRequest>(TaskCreationOptions.RunContinuationsAsynchronously);
        server.SetHandler(r => received.TrySetResult(r));

        // 届くかだけを見る。ほかのテストと並ぶと受け口が動き出すまで数秒かかることがあるので、待ちは長めに取る。
        var reply = await InstanceRelay.SendAsync(name, new InstanceRelay.Message("open", Folder: @"C:\work"), TimeSpan.FromSeconds(30));
        Assert.True(reply?.Ok);

        var request = await received.Task.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.Equal(@"C:\work", request.WorkspaceFolder);
    }

    [Fact]
    public async Task A_missing_room_is_reported_as_absent_not_thrown()
    {
        var reply = await InstanceRelay.SendAsync(UniquePipe(), new InstanceRelay.Message("probe"), TimeSpan.FromMilliseconds(200));

        Assert.Null(reply);
    }

    /// <summary>乗り換えの宛先にする偽の Loomo（名前だけ本物と同じ空ファイル）。</summary>
    private static string FakeLoomoExecutable()
    {
        var folder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "loomo-handoff-test-" + Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(folder);
        var path = System.IO.Path.Combine(folder, "sk0ya.Loomo.App.exe");
        System.IO.File.WriteAllBytes(path, []);
        return path;
    }

    [Fact]
    public async Task Handoff_is_refused_until_someone_handles_it()
    {
        var name = UniquePipe();
        using var server = new InstanceRelayServer(name);

        var reply = await InstanceRelay.SendAsync(name,
            new InstanceRelay.Message("handoff", Executable: FakeLoomoExecutable()), TimeSpan.FromSeconds(5));

        // 断られたら、頼んだ側は閉じずに残す（ふつうに閉じるとシェルが終わるので）。
        Assert.False(reply?.Ok);
    }

    [Fact]
    public async Task Handoff_is_refused_for_anything_but_a_Loomo_executable()
    {
        var name = UniquePipe();
        using var server = new InstanceRelayServer(name);
        var handed = new List<string>();
        server.HandoffRequested += handed.Add;
        var notLoomo = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(FakeLoomoExecutable())!, "other.exe");
        System.IO.File.WriteAllBytes(notLoomo, []);

        foreach (var executable in new string?[] { null, notLoomo, @"C:\nowhere\sk0ya.Loomo.App.exe", "sk0ya.Loomo.App.exe" })
        {
            var reply = await InstanceRelay.SendAsync(name, new InstanceRelay.Message("handoff", Executable: executable), TimeSpan.FromSeconds(5));
            Assert.False(reply?.Ok);
        }
        Assert.Empty(handed);
    }

    [Fact]
    public async Task Handoff_as_the_restart_script_sends_it_reaches_the_handler()
    {
        var name = UniquePipe();
        using var server = new InstanceRelayServer(name);
        var handed = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        server.HandoffRequested += executable => handed.TrySetResult(executable);
        var target = FakeLoomoExecutable();

        // tools/dev/Restart-LoomoStable.ps1 と同じ 1 行（ConvertTo-Json の小文字のキー）。
        await using var pipe = new System.IO.Pipes.NamedPipeClientStream(".", name, System.IO.Pipes.PipeDirection.InOut,
            System.IO.Pipes.PipeOptions.Asynchronous | System.IO.Pipes.PipeOptions.CurrentUserOnly);
        await pipe.ConnectAsync(5000);
        var line = System.Text.Json.JsonSerializer.Serialize(new Dictionary<string, string> { ["op"] = "handoff", ["executable"] = target });
        await InstanceRelay.WriteLineAsync(pipe, line, CancellationToken.None);
        var reply = await InstanceRelay.ReadLineAsync(pipe, CancellationToken.None);

        Assert.Contains("\"ok\":true", reply);
        Assert.Equal(target, await handed.Task.WaitAsync(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public void Handoff_from_names_the_previous_Loomo_and_is_not_something_to_open()
    {
        string[] args = ["--handoff-from", "4242"];

        Assert.Equal(4242, StartupArguments.TryGetHandoffFrom(args));
        Assert.True(StartupArguments.Parse(args).IsEmpty);
        Assert.Null(StartupArguments.TryGetHandoffFrom([]));
        Assert.Null(StartupArguments.TryGetHandoffFrom(["--handoff-from", "abc"]));
    }
}
