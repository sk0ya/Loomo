using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using sk0ya.Loomo.Core.Settings;
using sk0ya.Loomo.Core.Processes;
using sk0ya.Loomo.Services.ClaudeCode;

namespace sk0ya.Loomo.Services.Grabble;

/// <summary>Grabble に返す Claude の答え。ページ（Grabble の app/src/host.ts）がそのまま読む形。</summary>
public sealed record GrabbleClaudeUsage(int Input, int Output, int CacheRead, int CacheWrite);

public sealed record GrabbleClaudeResult(string? Text, string? Model, GrabbleClaudeUsage? Usage, string? Error)
{
    public static GrabbleClaudeResult Fail(string error) => new(null, null, null, error);
}

/// <summary>
/// Grabble（思いつきを話題ごとに整理する道具）の整理役として、裏で <c>claude -p</c> を1回呼ぶ。
/// 約束は Grabble の docs/ブリッジ.md の <c>claude</c> op（開発用ホスト app/devHost.ts と同じ呼び方）。
/// <list type="bullet">
/// <item>道具は一切持たせない（<c>--tools=</c>）。返事の文字だけが欲しい。</item>
/// <item>空のフォルダーで動かし、<c>--setting-sources project</c> でユーザー設定（フック）も読ませない——
///   リポジトリの CLAUDE.md や、Loomo のフックが裏の呼び出しに反応しないように。</item>
/// <item>Loomo の端末から継いだ印（<c>LOOMO_TERMINAL_TAB</c> など）は外す（<see cref="HeadlessClaude"/> と同じ理由）。</item>
/// </list>
/// </summary>
public static class GrabbleClaude
{
    /// <summary>速さの段 → モデル。打つたびの整理は速さ優先、見直しと振り返りは賢さ優先。</summary>
    public static string ModelFor(string? tier) => tier == "smart" ? "sonnet" : "haiku";

    /// <summary>
    /// <c>claude</c> に渡す引数。fast は <c>--effort low</c>：Haiku は道具なしでも考え（thinking）、出力トークンの半分以上が
    /// 見えない考えだった。low で出力はおよそ 2 割減り、整理の結果は変わらなかった（Grabble の docs/ブリッジ.md）。
    /// </summary>
    /// <param name="system">ページの指示文。あれば整理係の一文の後ろに足して system prompt にする。毎回ほぼ同じなので
    /// 2回目からキャッシュから読まれる（1割の値段）。本文に混ぜると、末尾の行が毎回違うせいで全体が毎回キャッシュへ
    /// 書かれる（1.25 倍）だけで一度も読まれなかった（2026-12-17 実測）。</param>
    public static IReadOnlyList<string> ArgumentsFor(string? tier, string? system = null)
    {
        var args = new List<string>
        {
            "-p", "--output-format", "json", "--model", ModelFor(tier), "--tools=", "--strict-mcp-config",
            "--no-session-persistence", "--setting-sources", "project", "--system-prompt",
            string.IsNullOrWhiteSpace(system) ? SystemPrompt : SystemPrompt + "\n\n" + system,
        };
        if (tier != "smart")
            args.AddRange(["--effort", "low"]);
        return args;
    }

    private const string SystemPrompt =
        "あなたは思考整理アプリ Grabble の中で動く整理係です。道具は使わず、頼まれた形式の文字だけを返します。";

    private static readonly TimeSpan Timeout = TimeSpan.FromMinutes(3);

    public static async Task<GrabbleClaudeResult> RunAsync(string prompt, string? tier, string? system = null, CancellationToken cancel = default)
    {
        var model = ModelFor(tier);
        var workDir = Path.Combine(LoomoDataPaths.Local, "grabble", "claude");
        var exe = HeadlessClaude.ResolveClaude();
        // npm の claude.cmd は cmd.exe を通るので、改行入りの引数がそこで切れる。そのときは指示文を本文へ戻す
        if (!string.IsNullOrWhiteSpace(system) && exe.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase))
        {
            prompt = system + "\n\n" + prompt;
            system = null;
        }
        return await RunProcessAsync(exe, prompt, ArgumentsFor(tier, system), model, workDir, Timeout, cancel).ConfigureAwait(false);
    }

    /// <summary>裏で <c>claude</c> を 1 回呼び、答えを読む（返事の判定 <see cref="ClaudeCode.ClaudeReplyJudge"/> も同じ口を使う）。</summary>
    internal static async Task<GrabbleClaudeResult> RunProcessAsync(
        string exe, string prompt, IEnumerable<string> arguments, string model, string workDir, TimeSpan timeout, CancellationToken cancel)
    {
        var info = new ProcessStartInfo(exe)
        {
            WorkingDirectory = workDir,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            StandardInputEncoding = new UTF8Encoding(false),
        };
        foreach (var arg in arguments)
            info.ArgumentList.Add(arg);
        foreach (var name in new[] { "LOOMO_TERMINAL_TAB", "CLAUDE_CODE_SSE_PORT", "ENABLE_IDE_INTEGRATION", "CLAUDECODE" })
            info.Environment.Remove(name);

        Process? process;
        try
        {
            Directory.CreateDirectory(workDir);
            process = Process.Start(info);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException or UnauthorizedAccessException)
        {
            return GrabbleClaudeResult.Fail($"claude を起動できません：{ex.Message}（Claude Code をインストールしてログインしてください）");
        }
        if (process is null)
            return GrabbleClaudeResult.Fail("claude を起動できません");
        using (process)
        {
            var output = ChildProcessIo.ReadToEndAsync(process.StandardOutput, "Grabble:claude:stdout");
            var error = ChildProcessIo.ReadToEndAsync(process.StandardError, "Grabble:claude:stderr");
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
                return GrabbleClaudeResult.Fail($"{timeout.TotalSeconds:0} 秒待っても claude が答えなかったので打ち切りました");
            }
            return Parse(await output.ConfigureAwait(false), await error.ConfigureAwait(false), process.ExitCode, model);
        }
    }

    /// <summary><c>claude -p --output-format json</c> の出力を読む。</summary>
    public static GrabbleClaudeResult Parse(string stdout, string stderr, int exitCode, string model)
    {
        try
        {
            using var doc = JsonDocument.Parse(stdout);
            var root = doc.RootElement;
            var text = root.TryGetProperty("result", out var r) && r.ValueKind == JsonValueKind.String ? r.GetString() : "";
            if (root.TryGetProperty("is_error", out var isError) && isError.ValueKind == JsonValueKind.True)
                return GrabbleClaudeResult.Fail(string.IsNullOrWhiteSpace(text) ? "claude がエラーを返しました" : text!);
            GrabbleClaudeUsage? usage = null;
            if (root.TryGetProperty("usage", out var u) && u.ValueKind == JsonValueKind.Object)
                usage = new GrabbleClaudeUsage(Int(u, "input_tokens"), Int(u, "output_tokens"),
                    Int(u, "cache_read_input_tokens"), Int(u, "cache_creation_input_tokens"));
            var actual = root.TryGetProperty("modelUsage", out var mu) && mu.ValueKind == JsonValueKind.Object
                ? mu.EnumerateObject().Select(p => p.Name).FirstOrDefault()
                : null;
            return new GrabbleClaudeResult(text ?? "", actual ?? model, usage, null);
        }
        catch (JsonException)
        {
            var detail = (string.IsNullOrWhiteSpace(stderr) ? stdout : stderr).Trim();
            if (detail.Length > 300)
                detail = detail[..300] + "…";
            return GrabbleClaudeResult.Fail($"claude の応答を読めません（終了コード {exitCode}）：{detail}");
        }
    }

    private static int Int(JsonElement e, string name)
        => e.TryGetProperty(name, out var v) && v.TryGetInt32(out var i) ? i : 0;
}
