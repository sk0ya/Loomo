using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.Core.Settings;

namespace sk0ya.Loomo.App;

/// <summary>
/// 入口。何を開くか——前の版からの乗り換え・安定版の配置・起動中の Loomo への引き渡し——を決めてから、箱（<see cref="BoxApp"/>）を
/// 開く。ワークスペースは箱が Loomo.Room を 1 つずつ別のプロセスで起こして見せる（<see cref="BoxController"/>）。
/// </summary>
internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        // データのフォルダーの指定（LOOMO_DATA_DIR）を読んで、子のプロセスへは渡さない（LoomoDataPaths.Capture）。
        LoomoDataPaths.Capture();

        // 箱の窓（帯・ファイル一覧・設定）は CPU で描く。GPU で描くと、窓ごとの描画先と Direct3D のぶんを開いている間ずっと抱え、
        // 閉じて隠した一覧の窓も離さない（§31.22）。部屋は別のプロセスなので GPU のまま。
        RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;

        // 乗り換えで前の Loomo に起こされた：前の Loomo が常駐ホストのシェルを放すまで待つ（同じシェルは先勝ち・§34.5）。
        if (StartupArguments.TryGetHandoffFrom(args) is { } previous)
            VersionHandoff.WaitForPrevious(previous);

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

        try
        {
            // 別の Loomo がもう開いているなら、前回の部屋と並びはそちらのもの。こちらは頼まれたものだけを開き、並びも残さない。
            var box = new BoxController(new BoxStateStore(BoxStateStore.DefaultPath()), remembers: BoxStateStore.TryOwn())
            {
                OpenAt = StartupArguments.TryGetBounds(args),
            };
            box.Start(request);
            new BoxApp(box).Run();
            if (box.HandoffTo is { } next)
                VersionHandoff.Start(next);
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or Win32Exception)
        {
            // まだ窓が無いので、黙って終わると「押しても何も起きない」になる。
            MessageBox.Show($"Loomo を開けませんでした。\n{ex.Message}", "Loomo", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
}
