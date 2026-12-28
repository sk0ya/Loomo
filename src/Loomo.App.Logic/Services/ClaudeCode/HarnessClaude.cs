using sk0ya.Loomo.App.ViewModels;

namespace sk0ya.Loomo.App.Services;

/// <summary>ハーネスペインの頼みごとを、見えるターミナルの新しいタブの Claude Code に渡す（§37.5）。
/// 始め方は「課題から作業を始める」と同じ（<see cref="WorkStartFeature.StartClaudeInNewTabAsync"/>）。</summary>
internal sealed class HarnessClaude(Func<WorkStartFeature> workStart, IRoomTerminals terminals, Func<Guid, bool> isBusy) : IHarnessClaude
{
    /// <summary>動いているところを見たタブ。Loomo を開き直した直後は動いていても busy と分からないので、
    /// 見ていないタブを「止まった」と言わないために覚える。</summary>
    private readonly HashSet<Guid> _seenBusy = [];

    public Task<Guid?> StartAsync(string directory, string prompt, string exchangeDirectory)
        => workStart().StartClaudeInNewTabAsync(directory, CommandLine(prompt, exchangeDirectory));

    /// <summary>打つ 1 行。依頼と結果の置き場だけ、聞かずに読み書きしてよいと伝える。<c>--add-dir</c> は毎回「信頼するか」を
    /// 聞かれ、既定の答えが「終了」なので使わない（2026-12-27 実測）。許可の指定は値をいくつでも取るので、頼みごとより後ろに置く。</summary>
    internal static string CommandLine(string prompt, string exchangeDirectory)
    {
        var path = exchangeDirectory.Replace('\\', '/').TrimEnd('/');
        // 絶対パスの規則は // から始める。ドライブは //c/… の形。
        if (path.Length > 1 && path[1] == ':')
            path = $"//{char.ToLowerInvariant(path[0])}{path[2..]}";
        return $"{WorkTicketStart.PowerShellClaudeCommand(prompt)} --allowedTools "
            + $"{WorkTicketStart.PowerShellQuote($"Read({path}/**)")} {WorkTicketStart.PowerShellQuote($"Edit({path}/**)")}";
    }

    public bool HasStopped(Guid tabId)
    {
        if (terminals.AllTabs.Any(t => t.Id == tabId))
        {
            if (!isBusy(tabId))
                return _seenBusy.Contains(tabId);
            _seenBusy.Add(tabId);
            return false;
        }
        return _seenBusy.Contains(tabId) && !terminals.ShellTabIds.Contains(tabId);
    }

    public void Show(Guid tabId) => terminals.GoTo(tabId);
}
