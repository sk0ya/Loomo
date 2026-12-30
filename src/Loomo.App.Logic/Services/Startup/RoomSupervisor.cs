using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;

namespace sk0ya.Loomo.App.Services;

/// <summary>
/// 入口（Loomo.App）の側。部屋（Loomo.Room）を別のプロセスで起こし、終わるまで付き添う。自分は画面を持たない。
/// <para>外から見た Loomo の受け口は入口の 1 つだけ：ファイルを開く・乗り換えの頼みは入口が受けて部屋へ取り次ぐ。
/// 入口が落ちても部屋はそのまま使える（部屋が落ちても入口は巻き込まれない）。</para>
/// </summary>
internal sealed class RoomSupervisor
{
    private static readonly TimeSpan ReadyWait = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan ForwardTimeout = TimeSpan.FromSeconds(4);

    private Process? _room;
    private volatile string? _handoffTo;

    /// <summary>部屋を起こし、閉じるまで待つ。返すのは、乗り換えで閉じたときに起こす新しい版（ふつうに閉じたら null）。</summary>
    public string? Run(ExternalOpenRequest request)
    {
        var executable = LoomoExecutables.RoomPath
            ?? throw new FileNotFoundException($"部屋の実行ファイル（{LoomoExecutables.Room}.exe）がありません。");
        using var room = Process.Start(BuildStartInfo(executable, request, Environment.ProcessId))
            ?? throw new InvalidOperationException("部屋を起こせませんでした。");
        _room = room;
        AllowSetForegroundWindow(room.Id);   // エクスプローラーから起こされた入口の「前面へ出てよい」を部屋へ譲る

        WaitUntilReady(room);
        using var relay = new InstanceRelayServer(InstanceRelay.PipeName(Environment.ProcessId), ForwardAsync);
        relay.HandoffRequested += Handoff;
        ExternalOpenStartup.ReleaseElection();   // ここからは後から来た起動が入口へ渡せる

        room.WaitForExit();
        return room.ExitCode == RoomProcess.HandoffExitCode ? _handoffTo : null;
    }

    internal static ProcessStartInfo BuildStartInfo(string executable, ExternalOpenRequest request, int supervisor)
    {
        var start = new ProcessStartInfo(executable) { UseShellExecute = false };
        start.ArgumentList.Add(RoomProcess.SupervisorOption);
        start.ArgumentList.Add(supervisor.ToString(System.Globalization.CultureInfo.InvariantCulture));
        if (!request.IsEmpty)
        {
            start.ArgumentList.Add(RoomProcess.OpenOption);
            start.ArgumentList.Add(JsonSerializer.Serialize(request, InstanceRelay.Json));
        }
        LoomoDataPaths.PassTo(start);
        return start;
    }

    /// <summary>部屋の受け口が立つのを待つ（待たずに名乗ると、続けて開かれたファイルが行き場を失う）。</summary>
    private static void WaitUntilReady(Process room)
    {
        var clock = Stopwatch.StartNew();
        while (clock.Elapsed < ReadyWait && !room.HasExited)
        {
            if (Send(room.Id, new InstanceRelay.Message("probe"), TimeSpan.FromMilliseconds(500)) is { Ok: true })
                return;
        }
    }

    private Task<InstanceRelay.Reply?> ForwardAsync(InstanceRelay.Message message)
    {
        if (_room is not { } room)
            return Task.FromResult<InstanceRelay.Reply?>(null);
        AllowSetForegroundWindow(room.Id);
        return InstanceRelay.SendAsync(InstanceRelay.PipeName(room.Id), message, ForwardTimeout);
    }

    /// <summary>乗り換え：シェルを残して閉じるよう部屋へ頼む。新しい版は、部屋が閉じたあとに入口が起こす。</summary>
    private void Handoff(string executable)
    {
        _handoffTo = executable;
        if (_room is { } room)
            Send(room.Id, new InstanceRelay.Message("handoff", Executable: executable), ForwardTimeout);
    }

    private static InstanceRelay.Reply? Send(int processId, InstanceRelay.Message message, TimeSpan timeout)
        => Task.Run(() => InstanceRelay.SendAsync(InstanceRelay.PipeName(processId), message, timeout)).GetAwaiter().GetResult();

    [DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(int processId);
}

/// <summary>部屋（Loomo.Room）の側から見た入口との約束。</summary>
/// <param name="Supervisor">付き添っている入口の PID。単独で起きたなら null。</param>
/// <param name="Request">最初に開くもの。</param>
internal sealed record RoomProcess(int? Supervisor, ExternalOpenRequest Request)
{
    /// <summary>乗り換えのために閉じた、を入口へ伝える終了コード。ふつうに閉じたら 0。</summary>
    public const int HandoffExitCode = 3;

    public const string SupervisorOption = "--supervisor";
    public const string OpenOption = "--open";

    public static RoomProcess Parse(IReadOnlyList<string> args)
    {
        int? supervisor = null;
        ExternalOpenRequest? request = null;
        for (var i = 0; i + 1 < args.Count; i++)
        {
            if (args[i] == SupervisorOption && int.TryParse(args[i + 1], out var id))
                supervisor = id;
            else if (args[i] == OpenOption)
                request = JsonSerializer.Deserialize<ExternalOpenRequest>(args[i + 1], InstanceRelay.Json);
        }
        return new RoomProcess(supervisor, request ?? (supervisor is null ? StartupArguments.Parse(args) : ExternalOpenRequest.Empty));
    }

    /// <summary>入口がまだ付き添っているか。</summary>
    public bool IsSupervised => Supervisor is { } id && LoomoExecutables.IsAlive(id);

    /// <summary>新しい版への乗り換えを入口へ頼む（入口が部屋へ「閉じて」と返してくる）。頼めなかったら false。</summary>
    public async Task<bool> RequestHandoffAsync(string executable)
        => IsSupervised && await InstanceRelay.SendAsync(InstanceRelay.PipeName(Supervisor!.Value),
            new InstanceRelay.Message("handoff", Executable: executable), TimeSpan.FromSeconds(5)) is { Ok: true };
}

/// <summary>新しい版への乗り換え（§34.6）の、起こす側と待つ側。</summary>
internal static class VersionHandoff
{
    /// <summary>新しい版を起こす（<c>--handoff-from</c> でこのプロセスの終わりを待たせる）。
    /// 起こすのは閉じる側——頼んできたターミナルの中から起こすと、新しい版がそのタブと一緒に終わるため。</summary>
    public static void Start(string executable)
    {
        try
        {
            var start = new ProcessStartInfo(executable)
            {
                UseShellExecute = false,
                WorkingDirectory = Path.GetDirectoryName(executable)!,
            };
            start.ArgumentList.Add(StartupArguments.HandoffFromOption);
            start.ArgumentList.Add(Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture));
            LoomoDataPaths.PassTo(start);
            Process.Start(start)?.Dispose();
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            // 起こせなかった。シェルはホストに残っているので、人がスタートメニューから開けば繋ぎ直す。
            Trace.WriteLine($"新しい版を起こせませんでした: {ex.Message}");
        }
    }

    /// <summary>前の Loomo が終わるまで待つ（長くても 30 秒。それを過ぎたら待たずに立ち上がる）。</summary>
    public static void WaitForPrevious(int processId)
    {
        try
        {
            using var previous = Process.GetProcessById(processId);
            // 前の Loomo がもう終わって PID が別のプロセスに使い回されていたら、待つ相手ではない。
            if (LoomoExecutables.IsLoomo(previous.ProcessName))
                previous.WaitForExit(TimeSpan.FromSeconds(30));
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // もう居ない。
        }
    }
}
