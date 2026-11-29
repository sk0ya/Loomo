using System.IO;

namespace sk0ya.Loomo.App.Services;

/// <summary>
/// 部屋のものをターミナルの Claude Code へ渡す（§24.3.1・§24.112・§41）。場所は <c>@path#L10-24</c>、長いもの（PR の本文・
/// ターミナルの選択・画面の画像）は一時フォルダーに書いて <c>@参照</c> で、Claude Code のプロンプトへ<b>入力するだけ</b>（Enter は押さない）。
/// 渡し先は Claude Code が動いているタブ（§24.1.1 のタイトルの印で分かる。前面のタブを先に）。人が選んだ操作でだけ呼ぶ。
/// </summary>
internal sealed class ClaudeInputSender(PaneActivityTracker paneActivity, IRoomTerminals terminals, IRoomPanes panes)
{
    /// <summary>Claude Code が動いているターミナルのタブ（前面のタブを先に）。無ければ null。</summary>
    public TerminalTab? ClaudeTab()
        => paneActivity.AgentTabFor(terminals.ActiveTab?.Id) is { } tabId ? terminals.Tabs.FirstOrDefault(t => t.Id == tabId) : null;

    /// <summary>エディタの右クリック「ペインへ送る」の先頭に入れる「Claude Code（…）」。Claude Code のタブが無ければ null。</summary>
    public MenuItem? BuildEditorMenuItem(VimEditorControl? control)
    {
        if (control?.FilePath is not { Length: > 0 } path)
            return null;
        if (ClaudeTab() is not { } tab)
            return null;
        var (start, end) = SelectedLines(control);
        var item = new MenuItem
        {
            Header = $"Claude Code（{ClaudeCodeReference.Label(path, start, end)}）",
            ToolTip = "この場所を @参照 としてターミナルの Claude Code のプロンプトへ入力する（送信はしない）",
        };
        item.Click += (_, _) => SendReference(tab, path, start, end);
        return item;
    }

    /// <summary>Alt+K：エディタで見ている場所（選択があれば行範囲）を <c>@参照</c> で Claude Code の入力欄へ入れる。
    /// 送信はしない。Claude が動いているタブが無ければ知らせるだけ。</summary>
    public void SendLocationOf(VimEditorControl? control)
    {
        if (control is null)
            return;
        // 知らせはエディタの下の状態行へ出す（トーストは一瞬で消え、押したのに何も起きないように見える）。
        if (control.FilePath is not { Length: > 0 } path)
        {
            control.ShowStatusMessage("Alt+K: 場所を渡すファイルがありません（先にファイルを保存してください）。");
            return;
        }
        if (ClaudeTab() is not { } tab)
        {
            control.ShowStatusMessage("Alt+K: Claude Code が動いているタブが見つかりません。ターミナルの claude を前に出してから押してください。");
            return;
        }
        var (start, end) = SelectedLines(control);
        SendReference(tab, path, start, end);
    }

    private static (int? Start, int? End) SelectedLines(VimEditorControl control)
    {
        if (control.HasSelection && control.SelectionAsLspRange() is { } selection)
        {
            var (s, e) = ClaudeCodeReference.LinesOfSelection(selection.Start.Line, selection.End.Line, selection.End.Character);
            return (s, e);
        }
        return (null, null);
    }

    /// <summary>ターミナルの選んだ文字を Claude Code へ渡す（右クリック「ペインへ送る ▸ Claude Code」）。
    /// 長いログが頼みごとを埋めないよう、一時フォルダーに書いて <c>@参照</c> で渡す（ブラウザの PR と同じ形）。</summary>
    /// <param name="report">渡せなかった理由を出す場所（ターミナルサポートの知らせ欄）。</param>
    public MenuItem? BuildTerminalMenuItem(string selectedText, bool hasSelection, Action<string> report)
    {
        if (!hasSelection || string.IsNullOrWhiteSpace(selectedText) || ClaudeTab() is null)
            return null;
        var lines = selectedText.Split('\n').Length;
        var item = new MenuItem
        {
            Header = $"Claude Code（選んだ {lines} 行）",
            ToolTip = "選んだ文字を一時ファイルに書き、@参照 としてターミナルの Claude Code のプロンプトへ入力する（送信はしない）",
        };
        item.Click += (_, _) => _ = HandTextAsync("terminal-selection.txt", selectedText, report);
        return item;
    }

    /// <summary>文字（PR・Issue の Markdown・コマンドの出力）を一時ファイルに書いて <c>@参照</c> で渡す。渡せなければ <paramref name="report"/>。</summary>
    public async Task HandTextAsync(string fileName, string text, Action<string> report)
    {
        if (await HandFileAsync(fileName, path => File.WriteAllTextAsync(path, text)) is { } error)
            report(error);
    }

    /// <summary>一時フォルダーに書いて <c>@参照</c> を Claude Code の入力欄へ入れる（送信はしない）。失敗したら理由、うまくいけば null。
    /// 文字（PR の本文・ターミナルの選択）も画像（ブラウザの画面・§24.110）もここを通る。</summary>
    public async Task<string?> HandFileAsync(string fileName, Func<string, Task> write)
    {
        if (ClaudeTab() is not { } tab)
            return "Claude Code が動いているターミナルがありません。ターミナルで claude を起動してください。";
        var folder = ClaudeHandoffFiles.Folder;
        // 同じ秒に二度渡されても上書きしないよう、名前に短い一意の印を入れる。
        // 名前にはリポジトリが入る（owner/repo の / や プロジェクト名の記号はファイル名に使えない字に置き換える）。
        var invalid = Path.GetInvalidFileNameChars();
        var stamp = $"{DateTime.Now:HHmmss}-{Guid.NewGuid().ToString("N")[..8]}";
        var named = $"{Path.GetFileNameWithoutExtension(fileName)}-{stamp}{Path.GetExtension(fileName)}";
        var path = Path.Combine(folder, new string(named.Select(c => invalid.Contains(c) ? '-' : c).ToArray()));
        try
        {
            Directory.CreateDirectory(folder);
            await write(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return $"渡すものを書けませんでした: {ex.Message}";
        }
        SendReference(tab, path, null, null);
        return null;
    }

    /// <summary>問題・失敗したテスト・Git・Diff の一覧からの「Claude Code へ渡す」（§24.112）。場所は <c>@参照</c> を並べて
    /// 文面を続け、長いもの（テストの失敗）は一時ファイルに書いて渡す。どれも入力するだけで送信しない。
    /// 渡せなかった理由は通知欄へ（項目は Claude が居るときだけ出るので、出るのは押す間に居なくなったときくらい）。</summary>
    public void OnHandoffRequested(ClaudeHandoffRequest request)
    {
        if (request.DocumentText is { } text)
        {
            _ = HandTextAsync(request.DocumentName ?? "handoff.md", text, ToastService.Warning);
            return;
        }
        if (ClaudeTab() is not { } tab)
        {
            ToastService.Warning("Claude Code が動いているターミナルがありません。ターミナルで claude を起動してください。");
            return;
        }
        Send(tab, ClaudeHandoffInput.Compose(request, tab.View.WorkingDirectory));
    }

    private void SendReference(TerminalTab tab, string path, int? start, int? end)
        => Send(tab, ClaudeCodeReference.Format(path, tab.View.WorkingDirectory, start, end));

    private void Send(TerminalTab tab, string input)
    {
        if (terminals.Tabs.All(t => t.Id != tab.Id))
            return;   // メニューを開いている間に閉じられた
        panes.EnsureVisible(PaneKind.Terminal);
        terminals.Activate(tab.Id);
        tab.View.SendTerminalInput(input);
        panes.Focus(PaneKind.Terminal);
    }
}
