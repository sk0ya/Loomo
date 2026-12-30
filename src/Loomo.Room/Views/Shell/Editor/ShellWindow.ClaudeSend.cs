namespace sk0ya.Loomo.App.Views;
/// <summary>ShellWindow: 部屋のものを Claude Code へ渡す（§24.3.1）配線。中身は <see cref="ClaudeInputSender"/>。
/// 渡せなかった理由の出し先（ブラウザの状態欄・ターミナルサポートの知らせ欄）だけをここで決める。</summary>
public partial class ShellWindow {
    private ClaudeInputSender? _claudeInput;

    private ClaudeInputSender ClaudeInput => _claudeInput ??= new ClaudeInputSender(_paneActivity, this, this);

    /// <summary>ページから読んだもの（PR・Issue の Markdown）を Claude Code へ渡す（§41）。知らせの既定はブラウザの状態欄。</summary>
    private Task HandToClaudeAsync(string fileName, string markdown, Action<string>? report = null)
        => ClaudeInput.HandTextAsync(fileName, markdown, report ?? _browserSupport.ReportStatus);
}