using sk0ya.Loomo.Services.ClaudeCode;

namespace sk0ya.Loomo.App.Services;

/// <summary>「Claude Code の会話を中身で探す…」（§38.11）：言葉を聞き、当たったターンをパレットに並べる。
/// 選ぶと、そのターンをターミナルサポートで読むか、会話を再開するかを選ぶ。</summary>
/// <param name="openRecord">記録（パス・頼みごとの行）をターミナルサポートに留めて開く。</param>
internal sealed class ClaudeConversationSearchFeature(
    IWorkspaceService workspace, IRoomPalette palette, IRoomWindow window,
    Action<string, int> openRecord, Action<string> resume, Action<string> fork)
{
    private const string Category = "Claude の会話";
    private string _last = "";

    public async void Open()
    {
        if (Dialogs.Prompt(window.Window, "Claude Code の会話を探す",
                "このワークスペースの会話で、頼みごとと返事に出てきた言葉：", _last) is not { } query || query.Trim().Length == 0)
            return;
        _last = query.Trim();
        IReadOnlyList<PaletteCommand> loading = [new PaletteCommand(Category, $"「{_last}」を探しています…", () => { })];
        palette.ShowList(loading);
        var hits = await Task.Run(() => ClaudeConversationSearch.Search(workspace, _last));
        if (!palette.IsShowing(loading))
            return;   // 待たずに閉じた・別の一覧へ移った
        var now = DateTime.UtcNow;
        var items = hits.Select(hit => new PaletteCommand(Category, hit.Snippet, () => OpenActions(hit))
        {
            Detail = string.Join(Environment.NewLine,
                hit.Title, $"{(hit.FromHuman ? "頼みごと" : "Claude の返事")}・最終更新 {RelativeAgeText.Of(now - hit.LastWriteUtc)}"),
        }).ToList();
        if (items.Count == 0)
            items.Add(new PaletteCommand(Category, $"「{_last}」が出てくる会話は見つかりませんでした", () => { }));
        palette.ShowList(items);
    }

    private void OpenActions(ClaudeConversationHit hit)
    {
        PaletteCommand Act(string label, Action run) => new(Category, label, run) { Detail = $"{hit.Title}{Environment.NewLine}{hit.Snippet}" };
        palette.ShowList([
            Act("このターンを読む（ターミナルサポート）", () => openRecord(hit.Path, hit.PromptLine)),
            Act("この会話を再開（新しいタブ）", () => resume(hit.SessionId)),
            Act("この会話を枝分かれさせて開く（元の会話は残る）", () => fork(hit.SessionId)),
        ]);
    }
}
