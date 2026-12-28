using System.IO;
using sk0ya.Loomo.Services.ClaudeCode;

namespace sk0ya.Loomo.App.Services;

/// <summary>
/// いま動いている Claude Code の一覧（§38.8）。VS Code の Agents ウィンドウのセッション一覧にあたるもの。袖のバッジ（§24.1.1）は
/// ペイン単位の集約なので、Claude を複数のタブ（ワークツリーごと等）で回していると「どれが自分を待っているか」が分からない——
/// それをタブ単位に開いて並べ、選べばそのタブへ行く。
/// </summary>
/// <param name="shortcutFor">コマンドの ID からいまのショートカットの表記（無ければ null）。</param>
/// <param name="openSessions">「Claude Code のセッションを再開…」（<see cref="ClaudeHooksFeature.OpenSessions"/>）。</param>
internal sealed class ClaudeAgentsFeature(
    PaneActivityTracker paneActivity, IRoomTerminals terminals, IRoomPanes panes, IRoomPalette palette, IRoomStatus status,
    Func<string, string?> shortcutFor, Action openSessions)
{
    /// <summary>動いている Claude Code の数（接続の状態の一覧に出す）。</summary>
    public int Count => paneActivity.AgentTabs().Count;

    /// <summary>パレット「動いている Claude Code」。</summary>
    public async void Open()
    {
        var agents = paneActivity.AgentTabs()
            .Select(agent => (Agent: agent, Tab: terminals.Tabs.FirstOrDefault(t => t.Id == agent.TabId)))
            .Where(pair => pair.Tab is not null)
            .ToList();
        if (agents.Count == 0)
        {
            palette.ShowList([
                new PaletteCommand("Claude Code", "このワークスペースのターミナルで動いている Claude Code はありません", () => { }),
                new PaletteCommand("Claude Code", "Claude Code のセッションを再開…", openSessions,
                    shortcutFor("claude.resumeSession"), "claude.resumeSession"),
            ]);
            return;
        }

        // コンテキスト量は記録（数 MB になり得る）から読むので裏で。読めなくても一覧は出す。
        var summaries = await Task.Run(() => agents.ToDictionary(
            pair => pair.Agent.TabId,
            pair => pair.Agent.TranscriptPath is { Length: > 0 } path ? TryReadSession(path) : null));

        var items = agents.Select(pair =>
        {
            var (agent, tab) = (pair.Agent, pair.Tab!);
            var summary = summaries.GetValueOrDefault(agent.TabId);
            var tabName = tab.CustomName ?? tab.View.HeaderTitle;
            var title = agent.Title ?? summary?.Title ?? tabName;
            var tokens = summary?.ContextTokens is { } t ? $" ⧉ {ClaudeSessionCatalog.FormatTokens(t)}" : "";
            return new PaletteCommand("Claude Code", title, () => GoTo(agent.TabId))
            {
                Badge = ClaudeAgentTab.Label(agent.State) + tokens,
                Detail = string.Join(Environment.NewLine, new[]
                {
                    $"状態: {ClaudeAgentTab.Label(agent.State)}",
                    $"タブ: {tabName}",
                    tab.View.WorkingDirectory is { Length: > 0 } cwd ? $"場所: {cwd}" : null,
                    summary?.LastPrompt is { Length: > 0 } prompt ? $"最後の頼みごと: {prompt}" : null,
                    paneActivity.AgentReplyOf(agent.TabId) is { } reply ? $"最後の返事: {reply.Line}" : null,
                    summary?.ContextTokens is { } context ? $"コンテキスト: {context:N0} トークン（最後の応答の時点）" : null,
                    agent.SessionId is { } id ? $"ID: {id}" : null,
                }.Where(line => line is not null)),
            };
        }).ToList();
        palette.ShowList(items);
    }

    /// <summary>自分の番のタブへ 1 打で移る（§38.10）：承認待ち → 入力待ちの順。答えずに押し続ければ次へ巡る。</summary>
    public void GoToNextWaiting()
    {
        var waiting = paneActivity.AgentTabs()
            .Where(agent => terminals.Tabs.Any(tab => tab.Id == agent.TabId))
            .ToList();
        // ターミナルに居ないとき（ブラウザ・エディタを見ている）は、選ばれているだけのタブを「もう居る」と数えない。
        var here = panes.Focused == PaneKind.Terminal ? terminals.ActiveTab?.Id : null;
        if (NextWaiting(waiting, here) is { } next)
            GoTo(next);
        else
            status.Show("承認待ち・入力待ちの Claude Code は、ほかにありません");
    }

    /// <summary>次に移る先。<paramref name="agents"/> は人の番が先の並び。今のタブが待ちの中に居ればその次（端で先頭へ戻る）、
    /// 居なければ先頭。今のタブのほかに待ちが無ければ null。</summary>
    internal static Guid? NextWaiting(IReadOnlyList<ClaudeAgentTab> agents, Guid? activeTabId)
    {
        var waiting = agents.Where(a => a.State is ClaudeAgentState.NeedsApproval or ClaudeAgentState.TurnEnded)
            .Select(a => a.TabId).ToList();
        if (waiting.Count == 0)
            return null;
        var current = activeTabId is { } active ? waiting.IndexOf(active) : -1;
        var next = waiting[(current + 1) % waiting.Count];
        return next == activeTabId ? null : next;
    }

    private static ClaudeSessionSummary? TryReadSession(string transcriptPath)
    {
        try { return ClaudeSessionCatalog.Read(transcriptPath); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    private void GoTo(Guid tabId)
    {
        if (terminals.Tabs.All(tab => tab.Id != tabId))
            return;
        panes.Focus(PaneKind.Terminal);
        terminals.Activate(tabId);
    }
}
