using System.IO;
using System.Text.Json.Nodes;
using sk0ya.Loomo.Services.ClaudeCode;

namespace sk0ya.Loomo.App.Services;

/// <summary>
/// Claude Code の接続の状態（§45.3 P0d）と、待っている知らせ・指摘（§45.4 P1）。新しい画面は作らず、パレットの一覧で見せる。
/// 各行の実行は既存の操作（フックの設定・窓口の登録のコピー・知らせの取り消し）に繋ぐ。
/// </summary>
/// <param name="mcpRunning">Loomo の MCP の窓口（§43.6 D）が動いているか。</param>
/// <param name="copyRegistration">Claude Code に窓口を登録するコマンドをコピーする。</param>
/// <param name="notesChanged">知らせを取り消した（PR のコメントと一緒に出している行の印を描き直す）。</param>
internal sealed class ClaudeStatusFeature(
    ClaudeNoteQueue notes, ClaudeHooksFeature hooks, ClaudeAgentsFeature agents, IRoomPalette palette,
    Func<bool> mcpRunning, Action copyRegistration, Action notesChanged)
{
    private const string Category = "Claude 接続";

    private static PaletteCommand Item(string category, string title, Action run, string detail) =>
        new(category, title, run) { Detail = detail };

    /// <summary>接続の状態を一覧にする。行を選ぶとその場の操作を行う。</summary>
    public async void Open()
    {
        // ~/.claude.json は UI スレッドで読まない（大きい・同期フォルダーに在る場合に止まる）。背景で読んでから開く。
        var registered = await Task.Run(ClaudeCodeRegistered);
        var hookState = ClaudeHookInstaller.IsLegacyInstalled() ? "古い版（入れ直すと新しくなります）"
            : ClaudeHookInstaller.IsInstalled() ? "入っている"
            : ClaudeHookInstaller.IsPartiallyInstalled() ? "一部だけ（入れ直すと足りない分が入ります）" : "入っていない";
        var running = mcpRunning();
        var window = running ? "動いています" : "止まっています";
        var pending = notes.Sessions().Sum(session => notes.Count(session));

        palette.ShowList([
            Item(Category, $"フック：{hookState}", hooks.Install,
                "承認待ち・セッション・次の頼みごとへの知らせ・保存していないファイルの知らせに使います。選ぶと設定し直します。"),
            Item(Category, $"Loomo の窓口（道具）：{window}", copyRegistration,
                running
                    ? "選ぶと、Claude Code に登録するコマンドをコピーします（PowerShell に貼って 1 回実行）。"
                    : "Claude Code 連携が切れています。設定の Claude Code 連携を確かめてください。"),
            Item(Category, $"Claude Code への登録：{(registered ? "済み" : "まだ")}", copyRegistration,
                registered ? "~/.claude.json に loomo があります（ユーザー全体）。"
                           : "まだ登録されていません。選ぶとコマンドをコピーします。"),
            Item(Category, $"動いている Claude：{agents.Count} 件", agents.Open,
                "このワークスペースのターミナルで動いている Claude Code の一覧を開きます。"),
            Item(Category, $"次の頼みごとに添える知らせ：{pending} 件", OpenNotes,
                "指摘と動きの知らせを一覧にします。選ぶと取り消せます。"),
        ]);
    }

    /// <summary>~/.claude.json に loomo の登録があるか（ユーザー全体の登録）。読めなければ「まだ」。</summary>
    private static bool ClaudeCodeRegistered()
    {
        try
        {
            var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude.json");
            if (!File.Exists(path))
                return false;
            return JsonNode.Parse(File.ReadAllText(path)) is JsonObject root
                && root["mcpServers"] is JsonObject servers && servers.ContainsKey(LoomoMcpServer.ServerName);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            return false;
        }
    }

    /// <summary>次の頼みごとに添える知らせを一覧にする。選ぶと、その知らせを取り消す。</summary>
    public void OpenNotes()
    {
        var items = new List<PaletteCommand>();
        foreach (var session in notes.Sessions())
        {
            var shortId = session.Length > 8 ? session[..8] : session;
            foreach (var note in notes.Peek(session))
            {
                var captured = (Session: session, Note: note);
                var firstLine = note.Text.Split('\n')[0];
                items.Add(Item($"知らせ（{note.Kind}・{shortId}）",
                    firstLine.Length > 70 ? firstLine[..70] + "…" : firstLine,
                    () =>
                    {
                        if (notes.Discard(captured.Session, captured.Note))
                        {
                            ToastService.Info("知らせを取り消しました");
                            notesChanged();
                        }
                    },
                    note.Text));
            }
        }
        if (items.Count == 0)
            items.Add(new PaletteCommand("知らせ", "次の頼みごとに添える知らせはありません", () => { }));
        palette.ShowList(items);
    }
}
