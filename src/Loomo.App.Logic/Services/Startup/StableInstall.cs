using System.Diagnostics;
using System.IO;

namespace sk0ya.Loomo.App.Services;

/// <summary>
/// 普段使いの安定版を、いつも同じフォルダー（<c>%LOCALAPPDATA%\Loomo\stable\app\</c>）から動かすための入れ替え役。
/// 動いている版は自分のフォルダーをロックしているので、その上には写せない。そこで新しい版は置き場
/// （<c>stable\next\</c>）に置いておき、乗り換えで前の版が閉じたあと、置き場から起きたこのプロセスが中身を
/// 固定のフォルダーへ写し、そこから本当の Loomo を起こして自分は終わる（tools/dev/Publish-LoomoStable.ps1）。
/// 置き場の目印は、写し先を書いた <see cref="MarkerFileName"/>。目印が無いふつうの起動では何もしない。
/// ソースの更新での作り直し（§46）も同じ口を使う：<c>bin\Debug</c> の版は、作り直し用の置き場から起きて <c>bin\Debug</c> へ写す。
/// </summary>
internal static class StableInstall
{
    public const string MarkerFileName = "install-to.txt";
    private const string ExecutableName = "sk0ya.Loomo.App.exe";

    /// <summary>置き場から起きたなら写して固定のフォルダーの版を起こし、true を返す（呼び手はそのまま終わる）。
    /// 写せなかったら false——置き場の版のままふつうに立ち上がる（普段使いの Loomo が開かないよりよい）。</summary>
    public static bool TryInstallAndRelaunch(IReadOnlyList<string> args)
    {
        var source = Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory);
        var marker = Path.Combine(source, MarkerFileName);
        if (!File.Exists(marker))
            return false;
        string target;
        try
        {
            target = Path.TrimEndingDirectorySeparator(Path.GetFullPath(File.ReadAllText(marker).Trim()));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return false;
        }
        if (string.Equals(source, target, StringComparison.OrdinalIgnoreCase))
            return false;

        if (!Mirror(source, target))
            return false;
        // 入れた版の目印は下ろす。残すと、次にふつうに起動したとき置き場の版をまた起こしに行く（§46 の起動時の入れ替え）。
        try { File.Delete(marker); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }

        try
        {
            var start = new ProcessStartInfo(Path.Combine(target, ExecutableName))
            {
                UseShellExecute = false,
                WorkingDirectory = target,
            };
            // 起こす版にはこのプロセスの終わりを待たせる（同じシェルは先勝ち・§34.5）。前の版の PID はもう要らない。
            for (var i = 0; i < args.Count; i++)
            {
                if (string.Equals(args[i], StartupArguments.HandoffFromOption, StringComparison.OrdinalIgnoreCase))
                {
                    i++;
                    continue;
                }
                start.ArgumentList.Add(args[i]);
            }
            start.ArgumentList.Add(StartupArguments.HandoffFromOption);
            start.ArgumentList.Add(Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture));
            // データの置き場所の指定は起動時にこのプロセスの環境から消してある（LoomoDataPaths.Capture）。渡し直さないと
            // 開発版（bin\Debug・§46）の入れ替えが普段使いのデータで立ち上がる。
            if (LoomoDataPaths.IsOverridden)
                start.Environment[LoomoDataPaths.DataDirectoryVariable] = LoomoDataPaths.Roaming;
            using var _ = Process.Start(start);
            return true;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Debug.WriteLine($"[安定版] 固定のフォルダーの版を起こせません: {ex.Message}");
            return false;
        }
    }

    /// <summary>置き場の中身を写し先へそっくり写す（写し先にだけある古いファイルは消す）。前の版がまだ
    /// ファイルを放し切っていないことがあるので、robocopy に少し待ってやり直させる。</summary>
    private static bool Mirror(string source, string target)
    {
        try
        {
            var start = new ProcessStartInfo("robocopy.exe")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            foreach (var arg in new[] { source, target, "/MIR", "/XF", MarkerFileName, "/R:10", "/W:1", "/NFL", "/NDL", "/NJH", "/NJS", "/NP" })
                start.ArgumentList.Add(arg);
            using var robocopy = Process.Start(start);
            if (robocopy is null)
                return false;
            robocopy.WaitForExit();
            return robocopy.ExitCode < 8;   // 8 以上が失敗（0〜7 は写した・同じだった等）
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Debug.WriteLine($"[安定版] 写せません: {ex.Message}");
            return false;
        }
    }
}
