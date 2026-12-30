using System.Diagnostics;
using System.IO;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.Core.Settings;

namespace sk0ya.Loomo.App;

/// <summary>
/// 入口。何を開くかを決める——前の版からの乗り換え・安定版の配置・起動中の Loomo への引き渡し——だけを行い、部屋そのものは
/// Loomo.Room が開く。いまは同じプロセスの中で開く。
/// </summary>
internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        // データのフォルダーの指定（LOOMO_DATA_DIR）を読んで、子のプロセスへは渡さない（LoomoDataPaths.Capture）。
        LoomoDataPaths.Capture();

        // 乗り換えで前の Loomo に起こされた：前の Loomo が常駐ホストのシェルを放すまで待つ（同じシェルは先勝ち・§34.5）。
        if (StartupArguments.TryGetHandoffFrom(args) is { } previous)
            WaitForPreviousLoomo(previous);

        // 普段使いの安定版の置き場（stable\next）から起きた：前の版が閉じたので固定のフォルダーへ写し、そこから起こし直す。
        if (StableInstall.TryInstallAndRelaunch(args))
            return;

        // 前回ソースの更新から作った新しい版が入れ替えを待っている（§46）：そちらを起こして終わる。
        if (SelfUpdateLayout.TryStartPendingVersion(args))
            return;

        // 既定のアプリとして起こされた（ファイル・URL・フォルダーが渡された）なら、まず起動中の部屋へ渡す。
        // 全部渡せたらこのプロセスは何も開かずに終わる——部屋を増やさない（ExternalOpenRouting）。
        // 何も渡されていない普通の起動は問い合わせすらしない（起動を遅くしない）。
        if (ExternalOpenStartup.Dispatch(StartupArguments.Parse(args)) is not { } request)
            return;

        var room = new RoomApp(request);
        room.Run();
        if (room.HandoffTo is { } next)
            StartHandoffTarget(next);
    }

    /// <summary>乗り換えで閉じた：新しい版を起こす（<c>--handoff-from</c> でこのプロセスの終わりを待たせる）。
    /// 起こすのはこのプロセス——頼んできたターミナルの中から起こすと、新しい版がそのタブと一緒に終わるため。</summary>
    private static void StartHandoffTarget(string executable)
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
            // 同じデータのまま乗り換える。データの置き場所の指定は起動時にこのプロセスの環境から消してあるので
            // （LoomoDataPaths.Capture）、明示して渡さないと開発版の乗り換えが普段使いのデータで立ち上がる。
            if (LoomoDataPaths.IsOverridden)
                start.Environment[LoomoDataPaths.DataDirectoryVariable] = LoomoDataPaths.Roaming;
            Process.Start(start)?.Dispose();
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            // 起こせなかった。シェルはホストに残っているので、人がスタートメニューから開けば繋ぎ直す。
            Trace.WriteLine($"新しい版を起こせませんでした: {ex.Message}");
        }
    }

    /// <summary>前の Loomo が終わるまで待つ（長くても 30 秒。それを過ぎたら待たずに立ち上がる）。</summary>
    private static void WaitForPreviousLoomo(int processId)
    {
        try
        {
            using var previous = Process.GetProcessById(processId);
            using var self = Process.GetCurrentProcess();
            // 前の Loomo がもう終わって PID が別のプロセスに使い回されていたら、待つ相手ではない。
            if (string.Equals(previous.ProcessName, self.ProcessName, StringComparison.OrdinalIgnoreCase))
                previous.WaitForExit(TimeSpan.FromSeconds(30));
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // もう居ない。
        }
    }
}
