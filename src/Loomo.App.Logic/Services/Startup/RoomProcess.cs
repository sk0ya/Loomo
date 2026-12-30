using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace sk0ya.Loomo.App.Services;

/// <summary>部屋（Loomo.Room）を起こす箱（Loomo.App）と、起こされた部屋の約束。</summary>
/// <param name="Supervisor">付き添っている箱の PID。じかに起こされたなら null。</param>
/// <param name="Request">最初に開くもの。</param>
internal sealed record RoomProcess(int? Supervisor, ExternalOpenRequest Request)
{
    /// <summary>乗り換えのために閉じた、を入口へ伝える終了コード。ふつうに閉じたら 0。</summary>
    public const int HandoffExitCode = 3;

    public const string SupervisorOption = "--supervisor";
    public const string OpenOption = "--open";

    /// <summary>箱が部屋を起こすときのコマンドライン。<see cref="Parse"/> と対。</summary>
    public static ProcessStartInfo StartInfo(string executable, ExternalOpenRequest request, int supervisor)
    {
        var start = new ProcessStartInfo(executable) { UseShellExecute = false };
        start.ArgumentList.Add(SupervisorOption);
        start.ArgumentList.Add(supervisor.ToString(System.Globalization.CultureInfo.InvariantCulture));
        if (!request.IsEmpty)
        {
            start.ArgumentList.Add(OpenOption);
            start.ArgumentList.Add(JsonSerializer.Serialize(request, InstanceRelay.Json));
        }
        LoomoDataPaths.PassTo(start);
        return start;
    }

    /// <summary>部屋の exe をじかに起こされた：代わりに箱を起こす。箱の exe が隣に無ければ false。</summary>
    public static bool StartBox(IEnumerable<string> args)
    {
        // AppPath は見つからないとき自分自身を返すので、名前まで確かめる（自分を起こし続けない）。
        if (LoomoExecutables.AppPath is not { } path
            || !string.Equals(Path.GetFileNameWithoutExtension(path), LoomoExecutables.App, StringComparison.OrdinalIgnoreCase))
            return false;
        var start = new ProcessStartInfo(path) { UseShellExecute = false };
        foreach (var arg in args)
            start.ArgumentList.Add(arg);
        LoomoDataPaths.PassTo(start);
        using var box = Process.Start(start);
        return box is not null;
    }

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
    /// <paramref name="folder"/> があれば、それを前に出す。
    /// 起こすのは閉じる側——頼んできたターミナルの中から起こすと、新しい版がそのタブと一緒に終わるため。</summary>
    public static void Start(string executable, string? folder = null)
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
            if (folder is not null)
            {
                start.ArgumentList.Add("--workspace");
                start.ArgumentList.Add(folder);
            }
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
