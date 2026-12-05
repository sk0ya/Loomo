using System.IO;
using sk0ya.Loomo.Core.Harness;
using sk0ya.Loomo.Services.ClaudeCode;

namespace sk0ya.Loomo.App.Services;

/// <summary>
/// 出自（§43）。コミットしていない行の blame（行末の注記・<c>:Gblame</c> の欄）に、その行を書いた Claude Code の頼みごとを出す。
/// 行から頼みごとへ（全文・会話の再開）、頼みごとから「それで変わった場所」へ。索引（<see cref="ClaudeProvenanceIndex"/>）は記録を
/// 裏で読む——UI スレッドでは、すでに読んだものを引くだけ。軌跡の展開ビューの Claude の段（§43.6 C）の材料もここが読む。
/// </summary>
/// <param name="showRecord">ターミナルサポートに記録を留めてそのターンを開く（記録のパス・プロンプトの行・前に出ているタブ）。</param>
/// <param name="resumeSession">新しいタブで <c>claude --resume</c>（<see cref="ClaudeHooksFeature.ResumeSession"/>）。</param>
/// <param name="tabOfSession">そのセッションの Claude Code がいま動いているタブ（頼みごとの差分から「Claude Code に頼む」の宛先）。</param>
internal sealed class ClaudeProvenanceFeature(
    IWorkspaceService workspace, IRoomEditors editors, IRoomDiff diff, IRoomPalette palette, IRoomPanes panes, IRoomTerminals terminals,
    Func<string, int, Guid?, Task> showRecord, Action<string> resumeSession, Func<string, Guid?> tabOfSession)
{
    private ClaudeProvenanceIndex? _index;
    private ProvenanceUsageLog? _usage;
    private ClaudeDayActivity? _dayActivity;
    /// <summary>読み終えた日のターン。段を描くとき（UI スレッド）はここから引くだけ。</summary>
    private (DateOnly Day, IReadOnlyList<ClaudeTurnSpan> Turns, DateTime LoadedUtc)? _dayTurns;
    private DateOnly? _dayLoading;

    /// <summary>読み直すまでの間。展開ビューは 1 分ごと・記録のたびに組み直すが、記録フォルダーを見に行くのはこの間隔まで。</summary>
    private static readonly TimeSpan DayTurnsMaxAge = TimeSpan.FromSeconds(20);

    /// <summary>行を書いた頼みごとの索引（エディタの blame・動きの記録・MCP も引く）。</summary>
    public ClaudeProvenanceIndex Index => _index ??= new ClaudeProvenanceIndex(
        workspace, store: new ProvenanceStore(ProvenanceStore.DefaultPath()));

    /// <summary>出自の項目を押した回数（§43.6 の測り直し）。使われていなければ外す、の物差し。</summary>
    private ProvenanceUsageLog Usage => _usage ??= new ProvenanceUsageLog(ProvenanceUsageLog.DefaultPath());

    /// <summary>軌跡の展開ビューの Claude の段が変わった（描き直させる）。</summary>
    public event Action? DayTurnsChanged;

    /// <summary>blame の欄で Claude の行を押した：頼みごとを通知欄に出す（コミットの行なら差分が開く場所）。</summary>
    public void ShowBlameRequest(Editor.Controls.Git.EditorBlameLine blame)
    {
        if (Index.FromHandle(blame.OriginalLine) is { } write)
            ShowRequest(write);
    }

    private void ShowRequest(ClaudeWrite write)
    {
        Usage.Record("request.show");
        var at = write.At?.LocalDateTime.ToString("yyyy-MM-dd HH:mm") ?? "";
        ToastService.Info($"この行を書いた頼みごと（{at}）\n{ClaudeTranscriptParser.Shorten(write.Prompt, 400)}");
    }

    /// <summary>頼みごとへの項目（変わった場所・全文のコピー・会話の再開）。コミットしていない行でも、最近コミットした
    /// 行（§43.6 A2a）でも同じ並び。<paramref name="withShow"/>：欄を押すと差分が開く行（コミット済み）には
    /// 「この行を書いた頼みごと」も足す。</summary>
    public void AddRequestMenuItems(ContextMenu menu, ClaudeWrite write, bool withShow)
    {
        if (withShow)
        {
            var show = new MenuItem { Header = $"この行を書いた頼みごと：{ClaudeTranscriptParser.Shorten(write.PromptHead, 40)}" };
            show.Click += (_, _) => ShowRequest(write);
            menu.Items.Add(show);
        }
        // 置き場から読み戻した頼みごと（§43.6 A2b）で、元の記録がもう無いもの：出せるのは本文だけ。
        // 差分・変わった場所・会話・再開は記録が要るので並べない（押しても何も出ない項目を置かない）。
        if (write.Stored && !File.Exists(write.TranscriptPath))
        {
            var gone = new MenuItem { Header = "（元の記録は消えています。残っているのは頼みごとの本文だけ）", IsEnabled = false };
            menu.Items.Add(gone);
            AddCopyRequestItem(menu, write);
            return;
        }
        var diffItem = new MenuItem { Header = "この頼みごとの差分を開く" };
        diffItem.Click += (_, _) =>
        {
            Usage.Record("request.diff");
            OpenRequestDiff(write);
        };
        menu.Items.Add(diffItem);
        var read = new MenuItem { Header = "この頼みごとの会話を読む（ターミナルサポート）" };
        read.Click += (_, _) =>
        {
            Usage.Record("request.read");
            OpenRecord(write.TranscriptPath, write.PromptLine);
        };
        menu.Items.Add(read);
        var places = new MenuItem { Header = "この頼みごとで変わった場所…" };
        places.Click += (_, _) =>
        {
            Usage.Record("request.places");
            OpenRequestPlaces(write);
        };
        menu.Items.Add(places);
        AddCopyRequestItem(menu, write);
        // セッション ID は記録のファイル名から来る文字列なので、シェルに打つ前に形を確かめる（UUID の文字だけ）。
        if (write.SessionId.Length is > 0 and <= 64 && write.SessionId.All(c => char.IsAsciiLetterOrDigit(c) || c == '-'))
        {
            var resume = new MenuItem { Header = "この会話を再開（新しいタブで claude --resume）" };
            resume.Click += (_, _) =>
            {
                Usage.Record("request.resume");
                resumeSession(write.SessionId);
            };
            menu.Items.Add(resume);
        }
    }

    private void AddCopyRequestItem(ContextMenu menu, ClaudeWrite write)
    {
        var copy = new MenuItem { Header = "頼みごとの全文をコピー" };
        copy.Click += (_, _) =>
        {
            Usage.Record("request.copy");
            try { Clipboard.SetText(write.Prompt); } catch { /* クリップボード占有中は無視 */ }
        };
        menu.Items.Add(copy);
    }

    /// <summary>:Gblame の欄の右クリック：Claude の行なら頼みごとの項目、最後に「Blame を閉じる」。</summary>
    public void AddBlameMenuItems(ContextMenu menu, VimEditorControl control, Editor.Controls.Git.EditorBlameLine blame)
    {
        if (Index.FromHandle(blame.OriginalLine) is { } write)
        {
            AddRequestMenuItems(menu, write, withShow: false);
            menu.Items.Add(new Separator());
        }
        var close = new MenuItem { Header = "Blame を閉じる", InputGestureText = ":Gblame" };
        close.Click += (_, _) => control.ExecuteCommand("Gblame");
        menu.Items.Add(close);
    }

    /// <summary>頼みごと → その頼みごとの差分（§43.6 A3）。書き換えたファイルを、頼みごとの前と後で Diff ペインに並べる。
    /// 記録とバックアップを読むのは裏で。あとから変わったファイル・前後を組めず抜粋になったファイルは、一覧の見出しで言う。</summary>
    private async void OpenRequestDiff(ClaudeWrite origin)
    {
        try
        {
            if (await ShowRequestDiffAsync(origin) == 0)
                ToastService.Info("この頼みごとの書き込みは、記録から読めませんでした");
        }
        catch (Exception ex)
        {
            ToastService.Error($"頼みごとの差分を組めませんでした: {ex.Message}");
        }
    }

    /// <summary>頼みごとの差分を Diff に出す。返すのは出したファイルの数（0 なら何も出していない）。</summary>
    public async Task<int> ShowRequestDiffAsync(ClaudeWrite origin, bool takeFocus = true)
    {
        IReadOnlyList<ClaudeWrite> writes = Index.WritesOfRequest(origin);
        var comparisons = await Task.Run(() => ClaudeRequestComparisons.Build(
            ClaudeRequestDiffBuilder.Build(writes), origin, workspace.ToDisplayPath));
        if (comparisons.Count > 0)
            diff.Show(new DiffOpenTarget.Request(comparisons, origin.PromptHead) { ClaudeTabId = tabOfSession(origin.SessionId) }, takeFocus);
        return comparisons.Count;
    }

    /// <summary>行 → 頼みごと → そのときの Claude の返事（§43.6 A4）。ターミナルサポートに記録を留めて、そのターンを開く。
    /// 再開（<c>--resume</c>）と違って何も動かさない——読むだけ。</summary>
    private async void OpenRecord(string transcriptPath, int promptLine)
    {
        panes.EnsureVisible(PaneKind.TerminalSupport);
        try
        {
            await showRecord(transcriptPath, promptLine, terminals.ActiveTab?.Id);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ToastService.Error($"記録を読めませんでした: {ex.Message}");
        }
    }

    /// <summary>ターミナルサポートのターン・動き・軌跡から（§39・§43.6 A3）。記録を読むのは裏で。ファイルを書き換えていない
    /// 頼みごと・索引の期間より古い記録は、そう言う。</summary>
    public async void OpenTurnDiff(string sessionId, int promptLine, string usageKey = "turn.diff")
    {
        Usage.Record(usageKey);
        IReadOnlyList<ClaudeWrite> writes;
        try
        {
            writes = await Task.Run(() => Index.WritesOfRequest(sessionId, promptLine));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ToastService.Error($"記録を読めませんでした: {ex.Message}");
            return;
        }
        if (writes.Count == 0)
        {
            ToastService.Info("この頼みごとはファイルを書き換えていません（または記録が古くて読んでいません）");
            return;
        }
        OpenRequestDiff(writes[0]);
    }

    // ===== 軌跡の二声化（§43.6 C）：展開ビューの Claude の段 =====

    /// <summary>その日のターン。手元にあるものを返し、古ければ裏で読み直して、変わっていたら <see cref="DayTurnsChanged"/>。</summary>
    public IReadOnlyList<ClaudeTurnSpan> TurnsOfDay(DateOnly day)
    {
        var known = _dayTurns is { } cached && cached.Day == day ? cached : ((DateOnly, IReadOnlyList<ClaudeTurnSpan>, DateTime)?)null;
        if ((known is null || DateTime.UtcNow - known.Value.Item3 > DayTurnsMaxAge) && _dayLoading != day)
            _ = LoadTurnsAsync(day);
        return known?.Item2 ?? [];
    }

    private async Task LoadTurnsAsync(DateOnly day)
    {
        _dayLoading = day;
        var activity = _dayActivity ??= new ClaudeDayActivity(workspace);
        IReadOnlyList<ClaudeTurnSpan> turns;
        try
        {
            turns = await Task.Run(() => activity.Read(day));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            turns = [];
        }
        finally
        {
            if (_dayLoading == day)
                _dayLoading = null;
        }
        var changed = _dayTurns is not { } previous || previous.Day != day || !previous.Turns.SequenceEqual(turns);
        _dayTurns = (day, turns, DateTime.UtcNow);
        if (changed)
            DayTurnsChanged?.Invoke();
    }

    /// <summary>展開ビューの Claude の段を押した：書き換えたターンは頼みごとの差分、そうでなければ会話のその場所。</summary>
    public void OpenTurnFromTrail(ClaudeTurnSpan turn)
    {
        if (turn.FilesWritten > 0)
        {
            OpenTurnDiff(turn.SessionId, turn.PromptLine, "trail.diff");
            return;
        }
        Usage.Record("trail.read");
        OpenRecord(turn.TranscriptPath, turn.PromptLine);
    }

    /// <summary>頼みごと → それで変わった場所。ファイルごとに 1 行、選ぶとその書き込みがいまある行へ行く
    /// （行は中身で探す。もう残っていなければファイルの先頭）。</summary>
    private async void OpenRequestPlaces(ClaudeWrite origin)
    {
        var writes = Index.WritesOfRequest(origin);
        var places = await Task.Run(() => writes
            .GroupBy(write => write.FilePath, StringComparer.OrdinalIgnoreCase)
            .Select(group => (Path: group.Key, Edits: group.Count(), Added: group.Sum(w => w.Lines.Count),
                Line: ClaudeRequestPlaces.FirstLineOf(group.Key, group)))
            .ToList());
        var items = places.Select(place => new PaletteCommand("変わった場所",
            workspace.ToDisplayPath(place.Path),
            () =>
            {
                Usage.Record("places.jump");
                _ = editors.OpenAtAsync(place.Path, place.Line ?? 1, 1);
            })
        {
            Badge = $"+{place.Added}",
            Detail = string.Join(Environment.NewLine, new[]
            {
                $"頼みごと: {origin.PromptHead}",
                $"書き込み {place.Edits} 回・足した行 {place.Added}",
                place.Line is { } line ? $"いまの {line} 行目" : "この頼みごとが足した行は、もうファイルに残っていません",
            }),
        }).ToList();
        if (items.Count == 0)
            items.Add(new PaletteCommand("変わった場所", "この頼みごとの書き込みは見つかりませんでした", () => { }));
        palette.ShowList(items);
    }
}
