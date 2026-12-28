using System.IO;
using System.Windows.Threading;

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
        => paneActivity.AgentTabFor(terminals.ActiveTab?.Id) is { } tabId ? terminals.AllTabs.FirstOrDefault(t => t.Id == tabId) : null;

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

    /// <summary>Git・Diff の一覧からの「Claude Code へ渡す」（§24.112）。場所は <c>@参照</c> を並べて
    /// 文面を続け、長いもの（Diff の選択の抜き出しなど）は一時ファイルに書いて渡す。どれも入力するだけで送信しない。
    /// 渡せなかった理由は通知欄へ（項目は Claude が居るときだけ出るので、出るのは押す間に居なくなったときくらい）。</summary>
    public void OnHandoffRequested(ClaudeHandoffRequest request)
    {
        if (request.DocumentText is { } text)
        {
            _ = HandTextAsync(request.DocumentName ?? "handoff.md", text, ToastService.Warning);
            return;
        }
        // その差分を見せた会話（Diff のファイル一覧から）に Claude が居ればそこへ、居なければいつもの宛先へ。
        var tab = request.TargetTabId is { } preferred && TargetFor(preferred) is { } target
            ? terminals.AllTabs.FirstOrDefault(t => t.Id == target.TabId)
            : null;
        if ((tab ?? ClaudeTab()) is not { } destination)
        {
            ToastService.Warning("Claude Code が動いているターミナルがありません。ターミナルで claude を起動してください。");
            return;
        }
        Send(destination, ClaudeHandoffInput.Compose(request, destination.View.WorkingDirectory));
    }

    // ── 頼みごとを送る（§24.114） ─────────────────────────────────

    /// <summary>渡し先の Claude Code（<see cref="ClaudeHandoff.TargetFor"/> の中身）。<paramref name="preferredTab"/> があればそのタブに
    /// Claude が居るときだけそれ（別の Claude へ黙って回さない）。無ければ前に出ているタブ（Claude なら）か最後に動いた Claude。</summary>
    public ClaudeHandoffTarget? TargetFor(Guid? preferredTab)
    {
        var tabId = preferredTab ?? paneActivity.AgentTabFor(terminals.ActiveTab?.Id);
        if (tabId is not { } id || AgentOf(id) is not { } agent || terminals.AllTabs.FirstOrDefault(t => t.Id == id) is not { } tab)
            return null;
        var name = tab.CustomName is { Length: > 0 } custom ? custom
            : agent.Title is { Length: > 0 } title ? title
            : "";
        return new ClaudeHandoffTarget(id, name);
    }

    private ClaudeAgentTab? AgentOf(Guid tabId) => paneActivity.AgentTabs().FirstOrDefault(t => t.TabId == tabId);

    /// <summary>承認を求めてから、まだ答えの出ていないタブ。タイトルの印は承認待ちでも ✳（ターンの終わりと同じ）なので、フックで覚える。
    /// 頼みごとをこの間に打つと、承認の選択肢に文字と Enter が入ってしまう。</summary>
    private readonly HashSet<Guid> _awaitingApproval = new();
    private readonly List<ClaudeInstruction> _pending = new();
    /// <summary>タブごとの最後に送った時刻。送った直後はタイトルの印が作業中に変わるまでの間があるので、続けて送らない。</summary>
    private readonly Dictionary<Guid, DateTime> _lastSent = new();
    private DispatcherTimer? _pendingTimer;

    /// <summary>そのタブの Claude が承認を求めた（Notification フック）。</summary>
    public void OnPermissionRequested(Guid tabId) => _awaitingApproval.Add(tabId);

    /// <summary>承認待ちが解けた合図（次の頼みごと・ターンの終わり・しばらく入力を待っている知らせ）。</summary>
    public void OnApprovalSettled(Guid tabId) => _awaitingApproval.Remove(tabId);

    /// <summary>頼みごとを受ける（<see cref="ClaudeHandoff.Instructed"/>）。入力を待っていればすぐ送り、作業中・承認待ちなら
    /// 待ってから送る。フックが入っていないと承認待ちが分からないので送らない（承認の選択肢を選んでしまわないように）。</summary>
    public void OnInstructed(ClaudeInstruction instruction)
    {
        var target = instruction.Target;
        if (paneActivity.AgentSessionOf(target.TabId) is null)
        {
            ToastService.Warning("この Claude Code が承認待ちかどうかが分からないので送れません。"
                + "コマンドパレットの「Claude Code のフックを設定」をしてから、claude を起動し直してください。");
            return;
        }
        _pending.Add(instruction);
        DeliverPending();
        if (!_pending.Contains(instruction))
            return;
        ToastService.Info($"{Describe(target)}は{(AgentOf(target.TabId)?.State == ClaudeAgentState.Asking ? "質問の答えを待っている" : IsAwaitingApproval(target.TabId) ? "承認を待っている" : "作業中")}ので、入力を待つ状態になったら送ります");
        if (_pendingTimer is null)
        {
            _pendingTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
            _pendingTimer.Tick += (_, _) => DeliverPending();
        }
        _pendingTimer.Start();
    }

    private static string Describe(ClaudeHandoffTarget target)
        => target.Name.Length > 0 ? $"Claude Code（{target.Name}）" : "Claude Code ";

    private bool IsAwaitingApproval(Guid tabId)
        => _awaitingApproval.Contains(tabId) || (AgentOf(tabId) is { } agent && ClaudeAgentTab.IsBlocked(agent.State));

    /// <summary>待っている頼みごとのうち、宛先が入力を待っているものを送る。Claude が居なくなったものは捨てる（頼みごとはクリップボードへ）。</summary>
    private void DeliverPending()
    {
        foreach (var instruction in _pending.ToList())
        {
            var tabId = instruction.Target.TabId;
            if (AgentOf(tabId) is not { } agent)
            {
                _pending.Remove(instruction);
                ClipboardText.Set(instruction.Request.Note ?? "");
                ToastService.Warning($"{Describe(instruction.Target)}が居なくなったので送れませんでした。頼みごとはクリップボードに写しました。");
                continue;
            }
            if (agent.State == ClaudeAgentState.Working)
            {
                _awaitingApproval.Remove(tabId);   // 承認に答えて作業へ戻った
                continue;
            }
            if (IsAwaitingApproval(tabId)
                || (_lastSent.TryGetValue(tabId, out var sent) && DateTime.UtcNow - sent < TimeSpan.FromSeconds(3))
                || terminals.AllTabs.FirstOrDefault(t => t.Id == tabId) is not { } tab)   // 別のワークスペースのタブ：戻ってきたら送る
                continue;
            _pending.Remove(instruction);
            _lastSent[tabId] = DateTime.UtcNow;
            _ = SubmitAsync(tab, instruction);
        }
        if (_pending.Count == 0)
            _pendingTimer?.Stop();
    }

    /// <summary>入力欄へ打ち、少し置いて Enter を押す。フォーカスは動かさない（人は差分を読み続けられる）。</summary>
    private async Task SubmitAsync(TerminalTab tab, ClaudeInstruction instruction)
    {
        var request = instruction.Request;
        string? document = null;
        if (request.DocumentText is { } text)
        {
            document = Path.Combine(ClaudeHandoffFiles.Folder,
                $"{Path.GetFileNameWithoutExtension(request.DocumentName ?? "diff-selection")}-{DateTime.Now:HHmmss}-{Guid.NewGuid().ToString("N")[..8]}.md");
            try
            {
                Directory.CreateDirectory(ClaudeHandoffFiles.Folder);
                await File.WriteAllTextAsync(document, text);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                ClipboardText.Set(request.Note ?? "");
                ToastService.Warning($"選んだ行を書き出せなかったので送れませんでした（{ex.Message}）。頼みごとはクリップボードに写しました。");
                return;
            }
        }
        var draftKept = false;
        if (request.ReplacesDraft is { Length: > 0 } replaced)
        {
            // 書きかけを頼みごとへ持ってきた：入力欄がまだその書きかけなら空にしてから打つ（Ctrl+C は中身があれば入力欄を空にするだけ）。
            // 変わっていたら（人が書き足した・送った）消さない。読み直せないときも消さない。
            var current = await ClaudeHandoff.Instance.ReadDraftAsync(tab.Id);
            if (current?.Text == replaced)
            {
                tab.View.SendTerminalInput(CtrlC);
                await Task.Delay(ClearDelay);
            }
            else
            {
                draftKept = current is not { Text.Length: 0 };
            }
        }
        if (!tab.View.SendTerminalInput(ClaudeHandoffInput.ComposeInstruction(request, document, tab.View.WorkingDirectory)))
        {
            ClipboardText.Set(request.Note ?? "");
            ToastService.Warning($"{Describe(instruction.Target)}へ送れませんでした。頼みごとはクリップボードに写しました。");
            return;
        }
        await Task.Delay(SubmitDelay);
        if (terminals.AllTabs.Any(t => t.Id == tab.Id))
            tab.View.SendTerminalInput("\r");
        if (draftKept)
            ToastService.Warning($"{Describe(instruction.Target)}へ送りました。入力欄の書きかけが持ってきたときと変わっていたので、消さずに一緒に送りました");
        else
            ToastService.Info($"{Describe(instruction.Target)}へ送りました");
    }

    /// <summary>入力欄を空にしてから打つまでの間（空にした描き直しを待つ）。</summary>
    private static readonly TimeSpan ClearDelay = TimeSpan.FromMilliseconds(150);

    /// <summary>Ctrl+C。Claude Code は入力欄に中身があれば空にするだけ（作業中なら止めるが、送るのは入力を待つときだけ）。</summary>
    private const string CtrlC = "\u0003";

    /// <summary>打ってから Enter までの間。続けて届くと Claude Code は貼り付けと見なし、Enter が改行になる。</summary>
    private static readonly TimeSpan SubmitDelay = TimeSpan.FromMilliseconds(250);

    private void SendReference(TerminalTab tab, string path, int? start, int? end)
        => Send(tab, ClaudeCodeReference.Format(path, tab.View.WorkingDirectory, start, end));

    private void Send(TerminalTab tab, string input)
    {
        if (terminals.AllTabs.All(t => t.Id != tab.Id))
            return;   // メニューを開いている間に閉じられた
        terminals.GoTo(tab.Id);
        tab.View.SendTerminalInput(input);
    }
}
