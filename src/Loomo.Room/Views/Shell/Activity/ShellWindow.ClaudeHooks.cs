namespace sk0ya.Loomo.App.Views;
/// <summary>
/// ShellWindow: Claude Code のフック（§24.1.1・§38.4）の配線。中身は <see cref="ClaudeHooksFeature"/>。受けたフックで
/// 起こす部屋の側の仕事（ターミナルサポートの読み直し・変更の札・袖のバッジ）をここでつなぐ。
/// </summary>
public partial class ShellWindow {
    private ClaudeHooksFeature? _claudeHooksFeature;

    private ClaudeHooksFeature ClaudeHooks => _claudeHooksFeature ??= new ClaudeHooksFeature(
        _vm, _workspace, _paneActivity, this, this, this, this, Dispatcher);

    /// <summary>パイプ名を先に決める（ターミナルの環境変数に入る）。</summary>
    private void StartClaudeHooks() {
        ClaudeHooks.SessionStarted += _ => RequestTerminalSupportRefresh();
        ClaudeHooks.ReplyChanged += _ => UpdatePaneActivityBadge(PaneKind.Terminal);   // 「返事待ちかも」（§38.12）と、動いているもの面の返事の書き出し（§24.54）
        ClaudeHooks.Stopped += (tabId, hookEvent) => _ = ClaudeChanges.PostNoticeAsync(tabId, hookEvent);
        ClaudeHooks.PromptSubmitted += ClaudeChanges.OnPromptSubmitted;
        ClaudeHooks.PermissionRequested += tabId => {
            PaneActivity.AgentNeedsApproval(tabId);
            ClaudeInput.OnPermissionRequested(tabId);
        };
        // 承認待ちが解けた合図：頼みごと（§24.114）を待たせていたら送れるようになる。
        ClaudeHooks.PromptSubmitted += (tabId, _) => ClaudeInput.OnApprovalSettled(tabId);
        ClaudeHooks.Stopped += (tabId, _) => ClaudeInput.OnApprovalSettled(tabId);
        ClaudeHooks.IdlePrompted += ClaudeInput.OnApprovalSettled;
        Services.ClaudeHandoff.Instance.UseTargetResolver(ClaudeInput.TargetFor);
        Services.ClaudeHandoff.Instance.Instructed += ClaudeInput.OnInstructed;
        // Git・Diff の一覧の「Claude Code へ渡す」（§24.112）。IDE ペインの撤去（2026-12-12）で結線ごと消え、押しても届かなくなっていた。
        Services.ClaudeHandoff.Instance.Requested += ClaudeInput.OnHandoffRequested;
        // Claude の入力欄の書きかけを読む（§24.114）：画面は常駐ホストの画面モデルから（覗く §24.108 と同じ口）。
        Services.ClaudeHandoff.Instance.UseScreenReader(tabId => TerminalSessions.PersistentTerminalsEnabled
            ? _ptyHost.TailAsync(tabId, 60)
            : Task.FromResult<string?>(null));
        ClaudeHooks.Start();
    }
}