using System.Text.Json.Nodes;
using System.Windows.Threading;
using sk0ya.Loomo.Services.ClaudeCode;

namespace sk0ya.Loomo.App.Services;

/// <summary>
/// Claude Code のフックを聞く（§24.1.1・§38.4）。
/// <list type="bullet">
/// <item>Notification（承認を求める）→ <see cref="PermissionRequested"/>（袖のバッジは部屋が付ける）。Loomo が裏ならタスクバーで呼ぶ。
///   タイトルの印だけでは「ターンの終わり」と「承認待ち」がどちらも ✳ で区別できない。</item>
/// <item>SessionStart → どのタブがどのセッションかを覚える。ターミナル見出しのコンテキスト量と、セッションの再開に使う。</item>
/// </list>
/// フックはユーザー全体の設定（<c>~/.claude/settings.json</c>）に入るので、入れる・外すはパレットから明示的に行う。
/// スクリプトは Loomo のターミナルの外では何もしない。受けたフックで起こす他の機能（ターミナルサポート・変更の札）は
/// イベントで知らせ、つなぎ先は部屋が決める。
/// </summary>
internal sealed class ClaudeHooksFeature(
    ShellViewModel vm, IWorkspaceService workspace, PaneActivityTracker paneActivity,
    IRoomTerminals terminals, IRoomPanes panes, IRoomPalette palette, IRoomWindow window, Dispatcher dispatcher) : IDisposable
{
    private ClaudeHookBridge? _bridge;

    /// <summary>フックが繋いでくるパイプの名前（ターミナルの環境変数 <c>LOOMO_CLAUDE_HOOK_PIPE</c>）。聞けていなければ null。</summary>
    public string? PipeName { get; private set; }

    /// <summary>そのタブで Claude Code のセッションが始まった（セッションは覚え、見出しは読み直し済み）。</summary>
    public event Action<Guid>? SessionStarted;

    /// <summary>そのタブのターンが終わった（Stop フックの中身付き）。</summary>
    public event Action<Guid, JsonObject>? Stopped;

    /// <summary>そのタブで次の頼みごとが送られた（UserPromptSubmit フックの中身付き）。</summary>
    public event Action<Guid, JsonObject>? PromptSubmitted;

    /// <summary>そのタブの Claude が承認を求めている。</summary>
    public event Action<Guid>? PermissionRequested;

    /// <summary>そのタブの Claude がしばらく入力を待っている（Notification の <c>idle_prompt</c>）。承認待ちではない。</summary>
    public event Action<Guid>? IdlePrompted;

    /// <summary>そのタブの Claude の最後の返事の書き出しが変わった（ターンの終わりに読んだ・次の頼みごとで消えた）。
    /// 「返事待ちかも」（§38.12）と動いているもの面（§24.54）を引き直す合図。</summary>
    public event Action<Guid>? ReplyChanged;

    public void Start()
    {
        try
        {
            _bridge = new ClaudeHookBridge();
            _bridge.HookReceived += (tab, hookEvent) => dispatcher.BeginInvoke(() => Receive(tab, hookEvent));
            _bridge.Start();
            PipeName = _bridge.PipeName;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.WriteLine($"Claude Code のフックを聞けませんでした: {ex.Message}");
        }
    }

    public void Dispose() => _bridge?.Dispose();

    /// <summary>フックを 1 件受ける（UI スレッドで）。パイプ（前の版のスクリプト）と MCP の橋（§45.3 P0a）の両方から来る。</summary>
    public void Receive(Guid tabId, JsonObject hookEvent)
    {
        if (terminals.AllTabs.All(tab => tab.Id != tabId))
            return;   // 別の Loomo のタブ（パイプ名はユーザーで共有）か、閉じたタブ
        switch ((string?)hookEvent["hook_event_name"])
        {
            case "SessionStart" when (string?)hookEvent["session_id"] is { Length: > 0 } sessionId:
                paneActivity.TerminalAgentSessionStarted(tabId, sessionId, (string?)hookEvent["transcript_path"]);
                if ((string?)hookEvent["source"] != "compact")
                    ForgetReply(tabId);   // /clear・別の会話の再開：前の会話の返事は出さない（compact は同じ会話の続き）
                RefreshContext();
                SessionStarted?.Invoke(tabId);
                break;
            case "UserPromptSubmit":
                ForgetReply(tabId);   // 前のターンの返事は、新しい頼みごとの間は出さない
                PromptSubmitted?.Invoke(tabId, hookEvent);
                break;
            case "Stop":
                ReadReply(tabId, hookEvent);
                Stopped?.Invoke(tabId, hookEvent);
                break;
            case "Notification" when ClaudeHookBridge.IsPermissionRequest(hookEvent):
                PermissionRequested?.Invoke(tabId);
                if (!window.IsActive)
                    window.FlashUntilForeground();
                break;
            case "Notification" when (string?)hookEvent["notification_type"] == "idle_prompt":
                IdlePrompted?.Invoke(tabId);
                break;
        }
    }

    /// <summary>覚えている返事を消す。読みかけの前の返事も捨てる。</summary>
    private void ForgetReply(Guid tabId)
    {
        _replyGeneration[tabId] = _replyGeneration.GetValueOrDefault(tabId) + 1;
        if (paneActivity.SetAgentReply(tabId, null))
            ReplyChanged?.Invoke(tabId);
    }

    /// <summary>ターンの最後の返事の書き出しを裏で読み、覚える（Claude Code 2.1.353 の通知と同じ「返事の書き出し」）。
    /// Stop の入力に本文（<c>last_assistant_message</c>）が載っていればそれを、無ければ記録の末尾を読む。</summary>
    private void ReadReply(Guid tabId, JsonObject hookEvent)
    {
        var generation = _replyGeneration[tabId] = _replyGeneration.GetValueOrDefault(tabId) + 1;
        var message = (string?)hookEvent["last_assistant_message"];
        var transcript = (string?)hookEvent["transcript_path"];
        _ = Task.Run(() => ClaudeLastReply.Read(message, transcript)).ContinueWith(task =>
        {
            if (!task.IsCompletedSuccessfully || terminals.AllTabs.All(tab => tab.Id != tabId)
                || _replyGeneration.GetValueOrDefault(tabId) != generation)
                return;
            if (paneActivity.SetAgentReply(tabId, task.Result))
                ReplyChanged?.Invoke(tabId);
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    /// <summary>タブ → 返事の読み取りの世代（読み終わる前に次の頼みごと・次のターンが来たら、古い読みを捨てる）。</summary>
    private readonly Dictionary<Guid, int> _replyGeneration = new();

    // ── ターミナル見出しのコンテキスト量（statusline 相当） ───────────────

    /// <summary>前に出ているタブが Claude のセッションなら、その記録から「いまのコンテキストの大きさ」を読んで
    /// 見出しに出す。ターンの終わりとタブの切り替えで読み直す（記録は数 MB になり得るので裏で読む）。</summary>
    public void RefreshContext()
    {
        vm.ClaudeChanges.ShowFor(terminals.ActiveTab?.Id);   // 札は前に出ているタブのものだけ（§15.4）
        if (terminals.ActiveTab is not { } tab || paneActivity.AgentSessionOf(tab.Id) is not { TranscriptPath: { Length: > 0 } path })
        {
            vm.ClaudeContext = "";
            return;
        }
        var tabId = tab.Id;
        _ = Task.Run(() => ClaudeSessionCatalog.Read(path)).ContinueWith(task =>
        {
            if (terminals.ActiveTab?.Id != tabId)
                return;
            var summary = task.IsCompletedSuccessfully ? task.Result : null;
            vm.ClaudeContext = summary?.ContextTokens is { } tokens ? $"⧉ {ClaudeSessionCatalog.FormatTokens(tokens)}" : "";
            vm.ClaudeContextToolTip = summary is null ? "" : string.Join(Environment.NewLine, new[]
            {
                summary.Title is { Length: > 0 } title ? $"セッション: {title}" : null,
                summary.ContextTokens is { } t ? $"コンテキスト: {t:N0} トークン（最後の応答の時点）" : null,
                summary.Model is { Length: > 0 } model ? $"モデル: {model}" : null,
            }.Where(line => line is not null));
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    // ── パレット ─────────────────────────────────────────────────

    public void Install()
    {
        try
        {
            var added = ClaudeHookInstaller.Install();
            Dialogs.Message(window.Window, added
                    ? $"Claude Code のフックを設定しました。\n{ClaudeHookInstaller.SettingsPath()}\n\n次に起動する claude から、承認待ちが袖のバッジに出ます。元の設定は settings.json.loomo-backup に残してあります。"
                    : "Claude Code のフックは設定済みです。",
                "Claude Code", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            Dialogs.Message(window.Window, $"フックを設定できませんでした: {ex.Message}", "Claude Code", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    public void Uninstall()
    {
        try
        {
            var removed = ClaudeHookInstaller.Uninstall();
            Dialogs.Message(window.Window, removed ? "Claude Code のフックを外しました。" : "Loomo のフックは設定されていません。",
                "Claude Code", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            Dialogs.Message(window.Window, $"フックを外せませんでした: {ex.Message}", "Claude Code", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    /// <summary>「Claude Code のセッションを再開…」：このワークスペースのセッションを新しい順に並べ、選んだものを
    /// 新しいターミナルタブで <c>claude --resume</c> する。常駐セッション（§34）が切れたあとでも会話へ戻れる。</summary>
    public void OpenSessions() => ListSessions("Claude セッション", ResumeSession);

    /// <summary>「Claude Code のセッションを枝分かれさせて開く…」（§38.11）：同じ一覧から選び、元の会話を残したまま続きを別の会話にする。
    /// タイル表示（§24.131）で元のタブと並べて見比べられる。</summary>
    public void OpenSessionsToFork() => ListSessions("枝分かれさせて開く", ForkSession);

    private async void ListSessions(string category, Action<string> open)
    {
        var sessions = await Task.Run(() => ClaudeSessionCatalog.List(workspace));
        var now = DateTime.UtcNow;
        var items = sessions.Select(session => new PaletteCommand(category,
            session.Title is { Length: > 0 } title ? title : session.LastPrompt ?? session.SessionId,
            () => open(session.SessionId))
        {
            Badge = session.ContextTokens is { } tokens ? ClaudeSessionCatalog.FormatTokens(tokens) : null,
            Detail = string.Join(Environment.NewLine, new[]
            {
                $"最終更新: {RelativeAgeText.Of(now - session.LastWriteUtc)}",
                session.LastPrompt is { Length: > 0 } prompt ? $"最後の頼みごと: {prompt}" : null,
                $"ID: {session.SessionId}",
            }.Where(line => line is not null)),
        }).ToList();
        if (items.Count == 0)
            items.Add(new PaletteCommand(category, "このワークスペースの Claude Code セッションは見つかりませんでした", () => { }));
        palette.ShowList(items);
    }

    /// <summary>新しいターミナルタブで <c>claude --resume</c> する（人が選んだ操作なので、新しいタブに 1 行だけ打つ）。</summary>
    public void ResumeSession(string sessionId) => RunInNewTab(sessionId, "");

    /// <summary>元の会話を残したまま、写しを新しいターミナルタブで続ける。</summary>
    public void ForkSession(string sessionId) => RunInNewTab(sessionId, " --fork-session");

    private void RunInNewTab(string sessionId, string options)
    {
        // 記録のファイル名から来る文字列なので、シェルに打つ前に形を確かめる（UUID の文字だけ）。
        if (sessionId.Length is 0 or > 64 || !sessionId.All(c => char.IsAsciiLetterOrDigit(c) || c == '-'))
            return;
        terminals.NewTab();
        if (terminals.ActiveTab is not { } tab)
            return;
        RunWhenShellReady(tab, $"claude --resume {sessionId}{options}");
        panes.Focus(PaneKind.Terminal);
    }

    /// <summary>新しいタブのシェルがプロンプトを出したら（OSC133 の A）コマンドを打つ。シェル統合が来ないシェル
    /// のために 5 秒で諦めて打つ。</summary>
    private void RunWhenShellReady(TerminalTab tab, string command)
    {
        var sent = false;
        void Send()
        {
            if (sent)
                return;
            sent = true;
            tab.View.ShellCommandActivity -= OnActivity;
            tab.View.SendTerminalInput(command + "\r");
        }
        void OnActivity(object? sender, ShellCommandActivityEventArgs e)
        {
            if (e.Phase == ShellCommandPhase.PromptStart)
                dispatcher.BeginInvoke(Send);
        }
        tab.View.ShellCommandActivity += OnActivity;
        var fallback = new DispatcherTimer(DispatcherPriority.Normal, dispatcher) { Interval = TimeSpan.FromSeconds(5) };
        fallback.Tick += (_, _) =>
        {
            fallback.Stop();
            Send();
        };
        fallback.Start();
    }
}
