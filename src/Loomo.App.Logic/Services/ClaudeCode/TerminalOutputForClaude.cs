using System.Text;
using sk0ya.Loomo.Core.Safety;

namespace sk0ya.Loomo.App.Services;

/// <summary>
/// MCP の <c>terminal_output</c>（§45.5）の答え：人がいまの部屋のターミナルで回した直近のコマンドとその出力。
/// 「さっきのビルドのエラーを直して」を、人が貼らずに頼めるようにする（Claude Code 2.1.345 の VS Code 拡張の、最近のコマンドを読む道具と同じ役）。
/// <list type="bullet">
/// <item>呼んだ Claude 自身のタブで回ったものは返さない（Claude は自分の出力を知っている）。</item>
/// <item>秘密は伏せる（§24.66 の <see cref="SecretRedactor"/>）。</item>
/// <item>量は全体で <see cref="MaxChars"/> まで。出力は<b>末尾を残す</b>（エラーや集計は末尾に出る）。切ったらそう書く。</item>
/// </list>
/// 純ロジック（テスト対象）。
/// </summary>
public static class TerminalOutputForClaude
{
    public const int MaxChars = 16_000;
    public const int MaxCommands = 5;

    public static string Describe(
        IReadOnlyList<TerminalCommandOutput> outputs, Guid? callerTab, Func<Guid, string?> tabTitle)
    {
        var picked = outputs
            .Where(o => callerTab is not { } own || o.TabId != own)
            .OrderByDescending(o => o.FinishedUtc)
            .Take(MaxCommands)
            .ToList();
        if (picked.Count == 0)
            return "No finished commands recorded in the user's terminals of this workspace (other than your own tab). "
                   + "Only commands run in Loomo's visible terminals since Loomo started are recorded.";

        var budget = MaxChars / picked.Count;
        var sb = new StringBuilder("Recent commands the user ran in Loomo's terminals (newest first). Secrets are masked.\n");
        foreach (var output in picked)
        {
            var title = tabTitle(output.TabId) ?? "Terminal";
            var exit = output.ExitCode is { } code ? $"exit {code}" : "exit unknown";
            sb.Append('\n').Append($"$ {SecretRedactor.Redact(output.Command)}  [{exit}; tab \"{title}\"");
            if (output.WorkingDirectory is { Length: > 0 } dir)
                sb.Append($"; in {dir}");
            sb.Append($"; finished {output.FinishedUtc:u}]\n");
            var text = SecretRedactor.Redact(output.Text).TrimEnd();
            var cut = text.Length > budget;
            if (cut)
                text = text[^budget..];
            if (cut || output.HeadOmitted)
                sb.Append("(output head omitted; showing the end)\n");
            sb.Append(text.Length > 0 ? text : "(no output)").Append('\n');
        }
        return sb.ToString();
    }
}
