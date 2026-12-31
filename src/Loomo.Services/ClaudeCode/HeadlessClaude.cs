using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using sk0ya.Loomo.Core.Processes;

namespace sk0ya.Loomo.Services.ClaudeCode;

/// <summary>裏で <c>claude -p</c> を回す口（Viewer 作り・Grabble の整理・返事の判定が使う）。見えるターミナルには打たない。</summary>
public static class HeadlessClaude
{
    /// <summary>裏の Claude Code を対話なしで起こす。頼みごとは標準入力で渡す（引用符の取り違えを避ける）。
    /// 許す道具は <paramref name="tools"/> だけで、push は道具の側でも断る。Loomo の端末から継いだ印（MCP の橋が部屋へ
    /// つなぐための <c>LOOMO_TERMINAL_TAB</c> など）は外す——裏の Claude が人間の画面に物を置かないように。</summary>
    public static async Task<(int ExitCode, string Output)> RunClaudeAsync(
        string folder, string prompt, IReadOnlyList<string> tools, TimeSpan timeout, CancellationToken cancel)
    {
        var info = new ProcessStartInfo(ResolveClaude())
        {
            WorkingDirectory = folder,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            StandardInputEncoding = new UTF8Encoding(false),
        };
        foreach (var arg in new[] { "-p", "--output-format", "text", "--permission-mode", "acceptEdits" })
            info.ArgumentList.Add(arg);
        info.ArgumentList.Add("--allowedTools");
        foreach (var tool in tools)
            info.ArgumentList.Add(tool);
        info.ArgumentList.Add("--disallowedTools");
        info.ArgumentList.Add("Bash(git push:*)");
        foreach (var name in new[] { "LOOMO_TERMINAL_TAB", "CLAUDE_CODE_SSE_PORT", "ENABLE_IDE_INTEGRATION" })
            info.Environment.Remove(name);

        using var process = Process.Start(info) ?? throw new InvalidOperationException("claude を起動できません");
        ChildProcessIo.TrySetBackgroundPriority(process);
        var output = ChildProcessIo.ReadToEndAsync(process.StandardOutput, "裏のclaude:stdout");
        var error = ChildProcessIo.ReadToEndAsync(process.StandardError, "裏のclaude:stderr");
        try
        {
            await process.StandardInput.WriteAsync(prompt).ConfigureAwait(false);
            process.StandardInput.Close();
        }
        catch (IOException) { }
        using var limit = new CancellationTokenSource(timeout);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancel, limit.Token);
        try
        {
            await process.WaitForExitAsync(linked.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); } catch { }
            if (cancel.IsCancellationRequested)
                throw;
            return (-1, $"（{timeout.TotalMinutes:0} 分で打ち切りました）");
        }
        return (process.ExitCode, (await output.ConfigureAwait(false)).Trim() is { Length: > 0 } text ? text : await error.ConfigureAwait(false));
    }

    /// <summary>claude（Claude Code）の実行ファイルを PATH と既定のインストール先から探す。Grabble のペインも使う。</summary>
    internal static string ResolveClaude()
    {
        foreach (var folder in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
        {
            foreach (var name in new[] { "claude.exe", "claude.cmd" })
            {
                try
                {
                    var path = Path.Combine(folder.Trim('"'), name);
                    if (File.Exists(path))
                        return path;
                }
                catch (ArgumentException) { }
            }
        }
        var local = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "bin", "claude.exe");
        return File.Exists(local) ? local : "claude";
    }
}
