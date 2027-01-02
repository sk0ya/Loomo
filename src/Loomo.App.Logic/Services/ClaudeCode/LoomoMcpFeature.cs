using sk0ya.Loomo.Services.Terminal;
using System.IO;
using System.Text;
using System.Text.Json.Nodes;
using Editor.Controls.Rendering;
using sk0ya.Loomo.App.Services.Browser;
using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.Services.Browser;
using sk0ya.Loomo.Services.ClaudeCode;
using sk0ya.Loomo.Services.Viewers;

namespace sk0ya.Loomo.App.Services;

/// <summary>
/// 部屋を Claude から使う（§43.6 D）。Loomo が MCP サーバーとして、Claude が<b>人間の前に物を置く</b>道具を出す
/// ——ファイルのこの行・URL・いまの頼みごとの差分・Viewer・新しいターミナルのタブ。人が見ているもの・デバッガ・ブラウザのエラーは読むだけ。
/// <para><b>線引き</b>（主役は人間、§38.1）：置くだけ。既にあるターミナルのタブには打たない（打つのは <c>open_terminal</c> が
/// 自分で足した新しいタブへの 1 行だけ）・タブを閉じない・配置を変えない（隠れているペインを出すために並べ替えない）・
/// <b>フォーカスを奪わない</b>（人間は Claude に向かって打っている最中かもしれない。開いたあと、元のペインへ戻す）。
/// 置いたことは通知で知らせる。開けるのはワークスペースの中のファイルと http(s) の URL だけ。</para>
/// <para>Claude への指摘（§45.4 P1）もここ：エディタのカーソルの行に宛てて書き、動いている Claude の<b>次の頼みごと</b>に添える
/// （UserPromptSubmit の文脈）。Claude の画面には何も打たない。</para>
/// サーバーは別スレッドで動くので、ホストの答えはどれも Dispatcher を通す。
/// </summary>
/// <param name="noteSession">指摘の届け先：このワークスペースで動いている Claude のうち、タブのセッションが分かっているもの。</param>
internal sealed class LoomoMcpFeature(
    LoomoSettings settings,
    IWorkspaceService workspace,
    ClaudeNoteQueue notes,
    ViewerStore viewerStore,
    Func<string?> noteSession,
    ClaudeHooksFeature hooks,
    ClaudeChangesFeature changes,
    ClaudeProvenanceFeature provenance,
    IRoomWindow window,
    IRoomEditors editors,
    IRoomPanes panes,
    IRoomBrowser browser,
    IRoomTerminals terminals,
    IRoomViewers viewers,
    Func<TerminalCommandOutputs?> terminalOutputs,
    Func<Guid, string?> terminalTitle,
    GrabbleFeature grabble,
    Func<Guid?> activeWorkspace)
{
    /// <summary>シェルの最初のプロンプトを待つ長さ（Claude の道具の答えもその間待たせる）。</summary>
    private static readonly TimeSpan TerminalPromptTimeout = TimeSpan.FromSeconds(20);

    private LoomoMcpServer? _server;

    /// <summary><c>start_parallel_work</c> が開いたタブ（§38.13）。ここの会話には「さらに分けない」決まりを渡す。サーバーのスレッドからも読む。</summary>
    private readonly System.Collections.Concurrent.ConcurrentDictionary<Guid, byte> _splitTabs = new();

    private readonly ClaudePeerNotices _peerNotices = new();

    private bool ParallelWork => settings.ClaudeParallelWork;

    /// <summary>指摘を書いた・渡した（エディタの行の印を引き直す）。</summary>
    public event Action<VimEditorControl>? ReviewMarksChanged;

    /// <summary>設定で <c>terminal_output</c> を許しているか（サーバーのスレッドから読む）。</summary>
    private bool ReadsTerminalOutput => settings.ClaudeReadsTerminalOutput;

    /// <summary>MCP サーバーが動いているか。</summary>
    public bool IsRunning => _server is not null;

    public void Start()
    {
        if (!settings.ClaudeCodeIdeIntegration)
            return;
        try
        {
            _server = new LoomoMcpServer(new RoomHost(this));
            _server.Start();
            // Claude Code が起こす橋を、bin の外へ写しておく（起動を待たせない）。
            _ = Task.Run(() => LoomoMcpBridgeInstaller.Install());
        }
        catch (Exception ex) when (ex is IOException or System.Net.Sockets.SocketException or UnauthorizedAccessException)
        {
            System.Diagnostics.Trace.WriteLine($"Loomo の MCP サーバーを開始できませんでした: {ex.Message}");
            _server?.Dispose();
            _server = null;
        }
    }

    public void Stop()
    {
        _server?.Dispose();
        _server = null;
    }

    /// <summary>Claude Code への登録はユーザーが自分で 1 回だけ打つ（ユーザーの設定 <c>~/.claude.json</c> に定義が 1 つ入る）。
    /// Loomo は黙って書かない——コマンドをクリップボードへ渡すところまで。</summary>
    public void CopyRegistrationCommand()
    {
        // 登録するのは橋の場所（%LOCALAPPDATA% へ写したもの）。まだ写せていなければここで写す。
        if (!LoomoMcpBridgeInstaller.Install())
        {
            ToastService.Error("Claude Code とつなぐ橋（sk0ya.Loomo.McpBridge.exe）を用意できませんでした");
            return;
        }
        try { Clipboard.SetText(LoomoMcpBridgeInstaller.RegistrationCommand(LoomoMcpBridgeInstaller.InstalledExe)); }
        catch { ToastService.Error("クリップボードへコピーできませんでした"); return; }
        ToastService.Info(_server is null
            ? "登録のコマンドをコピーしました（いまは MCP サーバーが動いていません。設定の Claude Code 連携を確かめてください）"
            : "登録のコマンドをコピーしました。ターミナル（PowerShell）に貼って 1 回だけ実行してください。"
              + "そのあと起動した claude から使えます（開いてあるタブでも）");
    }

    private string HiddenNote(PaneKind kind) => panes.IsShown(kind) ? "" : "（そのペインはいま出ていません）";

    // ───── 指摘（§45.4 P1） ─────

    /// <summary>UserPromptSubmit の答え：このセッションの知らせを添える（1 件は 2 回まで。返事が橋に届かなかった回の保険に、重複を許す）。
    /// 無ければ null（フックは何も書かない）。サーバーのスレッドから呼ばれる。</summary>
    private JsonObject? NoteForPrompt(LoomoCaller caller, JsonObject hookEvent)
    {
        if ((string?)hookEvent["session_id"] is not { Length: > 0 } session)
            return null;
        var texts = new List<string>();
        var taken = notes.Take(session);
        if (taken.Count > 0)
        {
            texts.Add(ClaudeNoteQueue.FormatContext(taken));
            window.Window.Dispatcher.BeginInvoke(() =>
            {
                if (editors.ActiveTab is { IsRealized: true } active)
                    ReviewMarksChanged?.Invoke(active.Control);   // 渡した指摘の印は消す
            });
        }
        if (ParallelWork && caller is { Tab: not null, Nested: false })
        {
            var peers = PeersOf(session, (string?)hookEvent["cwd"]);
            if (_peerNotices.TakeNew(session, peers) && ClaudeParallelWork.PeersNote(peers) is { } note)
                texts.Add(note);
        }
        return texts.Count == 0 ? null : HookContext("UserPromptSubmit", string.Join("\n\n", texts));
    }

    private static JsonObject HookContext(string hookEventName, string text) => new()
    {
        ["hookSpecificOutput"] = new JsonObject
        {
            ["hookEventName"] = hookEventName,
            ["additionalContext"] = text,
        },
    };

    // ───── 並行作業（§38.13） ─────

    /// <summary>常駐シェルは更新をまたぐので、会話が始まるたびに現在の部屋の配置を使う。</summary>
    private JsonObject? GuideForSession(LoomoCaller caller, JsonObject hookEvent)
    {
        if ((string?)hookEvent["session_id"] is { Length: > 0 } session)
            _peerNotices.Forget(session);
        return SessionGuide(caller, AppContext.BaseDirectory, ParallelWork, caller.Tab is { } tab && _splitTabs.ContainsKey(tab));
    }

    internal static JsonObject? SessionGuide(LoomoCaller caller, string appDirectory, bool parallelWork, bool split)
    {
        if (caller is not { Tab: not null, Nested: false })
            return null;

        var guides = new List<string>();
        if (parallelWork)
            guides.Add(split ? ClaudeParallelWork.SplitGuide() : ClaudeParallelWork.Guide());

        var directory = Path.Combine(appDirectory, "tools", "Understandability");
        var exe = Path.Combine(directory, "Understandability.exe");
        if (File.Exists(exe) && File.Exists(Path.Combine(directory, "knowledge.json")) &&
            File.Exists(Path.Combine(directory, "Understandability.dll")))
        {
            var path = exe.Replace('\\', '/');
            var bash = "'" + path.Replace("'", "'\\''") + "'";
            var powershell = "& '" + path.Replace("'", "''") + "'";
            guides.Add($"""
                Loomo の C# 理解コスト検出器を使えます。対象リポジトリで変更のレビューや類似コードの確認を頼まれたら、次のコマンドで JSON を取得できます。
                Bash: {bash} diff --limit 10
                PowerShell: {powershell} diff --limit 10
                diff は HEAD と作業ツリーを比較します。コミット間は diff HEAD~1 HEAD、個別解析は analyze <.cs/.csproj/.sln のパス> --limit 10、全コマンドは --help --json です。
                Methods の増減・Relations の根拠行・Similarity の類似箇所を確認してください。点数は仮の重みです。終了コード 2 は Errors を確認してください。
                """);
        }
        return guides.Count == 0 ? null : HookContext("SessionStart", string.Join("\n\n", guides));
    }

    /// <summary>同じリポジトリで動いている、ほかの Claude（別の部屋・Loomo の外のものも）。小さいファイルを読むだけで git は起こさない。</summary>
    private static IReadOnlyList<ClaudePeer> PeersOf(string session, string? directory)
        => ClaudeParallelWork.Peers(ClaudeLiveSessions.Read(), session, directory, GitWorkTreeHeads.Locate, IsClaudeProcess, DateTimeOffset.UtcNow);

    private async Task<LoomoRoomResult> StartParallelWorkAsync(LoomoCaller? caller, string name, string brief, string? directory)
    {
        if (caller?.Tab is { } callerTab && _splitTabs.ContainsKey(callerTab))
            return new LoomoRoomResult(false, "This session was itself split off from another one, so it cannot split further. Do the work yourself.");
        directory ??= caller?.Tab is { } own ? terminals.AllTabs.FirstOrDefault(t => t.Id == own)?.View.WorkingDirectory : null;
        if (WorkspaceLookup.Folder(workspace, directory) is not { } start)
            return new LoomoRoomResult(false, "That folder is not in the user's workspace (or does not exist). Pass cwd.");
        if (!panes.IsShown(PaneKind.Terminal))
            return new LoomoRoomResult(false, "The terminal pane is not shown right now, so nothing was started. Do the work yourself.");

        var self = caller?.Tab is { } id ? hooks.SessionOf(id) ?? "" : "";
        string settingsFile;
        try
        {
            var (repository, busy) = await Task.Run(() => (GitWorkTreeHeads.Locate(start), PeersOf(self, start).Count(peer => peer.Busy)));
            if (repository is not { } found)
                return new LoomoRoomResult(false, "That folder is not in a git repository, so the work cannot get its own worktree. Do it yourself.");
            if (busy >= ClaudeParallelWork.MaxBusyPeers)
                return new LoomoRoomResult(false, $"{busy} other Claude Code sessions are already working in this repository. Do the work yourself, one piece after another.");
            if (Directory.Exists(Path.Combine(found.Root, ".claude", "worktrees", name)))
                return new LoomoRoomResult(false, $"A worktree named {name} already exists. Choose another name.");
            settingsFile = await Task.Run(WriteLaunchSettings);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new LoomoRoomResult(false, $"Could not prepare the new session: {ex.Message}");
        }

        var tab = await panes.KeepFocusAsync(() => Task.FromResult(terminals.OpenInBackground(start, name)));
        TerminalTraceLog.Current?.Tab(tab.Id, "claude-split", name);
        if (!await TerminalPrompt.WaitForFirstAsync(tab, TerminalPromptTimeout))
        {
            ToastService.Error($"Claude が作業「{name}」を分けようとしましたが、ターミナルの準備が間に合わず、始めていません");
            return new LoomoRoomResult(false, "A new terminal tab was opened, but its shell did not become ready in time, so nothing was started.");
        }
        _splitTabs[tab.Id] = 0;   // claude が起きて SessionStart が届く前に
        if (!tab.View.SendTerminalInput(ParallelWorkCommand.Line(name, brief, settingsFile) + "\r"))
            return new LoomoRoomResult(false, "A new terminal tab was opened, but the session could not be started in it.");
        ToastService.Info($"Claude が作業を分け、ターミナルの「{name}」で始めました");
        return new LoomoRoomResult(true,
            $"Starting another Claude Code session in the new terminal tab \"{name}\", on branch worktree-{name} in its own worktree. "
            + "It reports to the user, not to you. Do not do that piece yourself.");
    }

    private static string WriteLaunchSettings()
    {
        var path = Path.Combine(LoomoDataPaths.Local, "claude", "parallel-work-settings.json");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        if (!File.Exists(path) || File.ReadAllText(path) != ClaudeParallelWork.LaunchSettings)
            File.WriteAllText(path, ClaudeParallelWork.LaunchSettings);
        return path;
    }

    /// <summary>このファイルに宛てた、まだ Claude に渡していない指摘の印（行ごと）。</summary>
    public IReadOnlyList<EditorNoteMarker> ReviewMarksFor(string? path)
    {
        if (string.IsNullOrEmpty(path))
            return [];
        return notes.ReviewNotesFor(path)
            .Where(note => note.Line > 0)
            .GroupBy(note => note.Line - 1)
            .OrderBy(group => group.Key)
            .Select(group => new EditorNoteMarker(group.Key, NoteMarkerKind.Open, group.Count(),
                FirstLine(group.First().Text)))
            .ToList();
    }

    /// <summary>その行の指摘の説明（印の上に出す）。</summary>
    public object? ReviewTooltipFor(string? path, int line0)
    {
        if (string.IsNullOrEmpty(path))
            return null;
        var lineNotes = notes.ReviewNotesFor(path).Where(note => note.Line - 1 == line0).ToList();
        if (lineNotes.Count == 0)
            return null;
        return new System.Windows.Controls.TextBlock
        {
            Text = string.Join("\n\n", lineNotes.Select(note => note.Text)) + "\n\n（クリックで一覧・取り消し）",
            TextWrapping = TextWrapping.Wrap,
            MaxWidth = 520,
        };
    }

    private static string FirstLine(string text)
    {
        var line = text.Split('\n')[0];
        return line.Length > 60 ? line[..60] + "…" : line;
    }

    /// <summary>「Claude への指摘を書く」。線引き：見えるターミナルに打たない・書き換えない・フォーカスを動かさない（入力は既存の
    /// 複数行の入力ダイアログ）。送るのは次の頼みごとまで待つ——作業中の Claude へ割り込ませない。</summary>
    public void WriteReviewNote()
    {
        if (editors.ActiveTab is not { IsRealized: true } tab || tab.Control.FilePath is not { Length: > 0 } path)
        {
            ToastService.Info("指摘を書くファイルを前に出してください（カーソルの行に宛てます）");
            return;
        }
        if (noteSession() is not { } session)
        {
            ToastService.Info("Claude が動いているタブがありません。指摘は、動いている Claude の次の頼みごとに添えられます");
            return;
        }
        // エディタのカーソルは 0 始まり（LSP と同じ）。人に見せるのは 1 始まり。
        var line = tab.Control.Caret.Line + 1;
        var where = $"{workspace.ToDisplayPath(path)}:{line}";
        var text = Dialogs.Prompt(window.Window, "Claude への指摘",
            $"{where} の行に宛てる指摘です。送ると、動いている Claude が次の頼みごとでこれを読みます。", "",
            multiline: true);
        if (string.IsNullOrWhiteSpace(text))
            return;
        notes.Add(session, new ClaudeNote($"{where} について：{text.Trim()}", DateTimeOffset.Now,
            Path: path, Line: line));
        ReviewMarksChanged?.Invoke(tab.Control);
        ToastService.Info($"指摘を書きました（{where}）。Claude が次の頼みごとで読みます");
    }

    // ───── 読むだけの道具（§45.5 P2） ─────

    /// <summary>人間がいま見ているもの（`what_human_sees`）。UI スレッドで読む。中身は選択の範囲だけ。</summary>
    private LoomoRoomResult DescribeHumanView()
    {
        const int MaxSelection = 4000;
        var sb = new StringBuilder();
        sb.AppendLine($"Front pane: {panes.Focused?.ToString() ?? "unknown"}");
        var active = editors.ActiveTab;
        if (active is { IsRealized: true } tab && tab.Control.FilePath is { Length: > 0 } path)
        {
            sb.AppendLine($"Editor file: {workspace.ToDisplayPath(path)}{(tab.Control.IsModified ? "（未保存の変更あり）" : "")}");
            sb.AppendLine($"Caret line: {tab.Control.Caret.Line + 1}");
            if (tab.Control.HasSelection && tab.Control.SelectedText is { Length: > 0 } selected)
            {
                var shown = selected.Length > MaxSelection ? selected[..MaxSelection] + "\n…（続きは省略）" : selected;
                sb.AppendLine("Selection:");
                sb.AppendLine(shown);
            }
        }
        else
        {
            sb.AppendLine("Editor file: none in front");
        }
        var others = editors.Tabs
            .Where(open => open.PeekFilePath is { Length: > 0 } && !ReferenceEquals(open, active))
            .Take(20)
            .Select(open => workspace.ToDisplayPath(open.PeekFilePath!))
            .ToList();
        if (others.Count > 0)
        {
            sb.AppendLine("Other open files:");
            foreach (var other in others)
                sb.AppendLine($"- {other}");
        }
        return new LoomoRoomResult(true, sb.ToString().TrimEnd());
    }

    /// <summary>ブラウザペインの前に出ているページのエラーと警告（`browser_errors`・UI スレッドで読む）。読むのは<b>ローカルのページだけ</b>
    /// （localhost・Loomo のファイル・ワークスペースのフォルダーの中のファイル）。ほかのサイトは、サインインしていることがあるので読まない。</summary>
    /// <summary>人が回したコマンドと出力（`terminal_output`・UI スレッドで読む）。読んだことは通知欄に出す——何を見られたかが人に分かるように（§45.5）。</summary>
    private LoomoRoomResult DescribeTerminalOutput(LoomoCaller? caller)
    {
        var outputs = terminalOutputs()?.Latest ?? [];
        var text = TerminalOutputForClaude.Describe(outputs, caller?.Tab, terminalTitle);
        var count = outputs.Count(o => caller?.Tab is not { } own || o.TabId != own);
        if (count > 0)
            ToastService.Info($"Claude がターミナルの出力を読みました（直近 {Math.Min(count, TerminalOutputForClaude.MaxCommands)} 件）");
        return new LoomoRoomResult(true, text);
    }

    /// <summary>この部屋の Grabble のメモ（`grabble_notes`・読むだけ）。読んだことは通知欄に出す——人のメモを何に使われたかが分かるように
    /// （`terminal_output` と同じ）。前に出ている部屋は UI スレッドで読み、ファイルは裏で読む。</summary>
    private async Task<LoomoRoomResult> DescribeGrabbleNotesAsync()
    {
        if (activeWorkspace() is not { } id)
            return new LoomoRoomResult(true, "No workspace is open in Loomo, so there are no Grabble notes to read.");
        var text = GrabbleNotes.Describe(await grabble.LoadNotesAsync(id));
        if (text != GrabbleNotes.Empty)
            ToastService.Info("Claude が Grabble のメモを読みました");
        return new LoomoRoomResult(true, text);
    }

    private LoomoRoomResult DescribeBrowserErrors()
    {
        var core = browser.ActivePage;
        if (core is null)
            return new LoomoRoomResult(true, "The browser pane has no page in front (nothing to read).");
        var url = core.Source;
        if (!BrowserConsoleLog.IsLocalPage(url, workspace.Folders))
            return new LoomoRoomResult(true,
                "The page in the browser pane is not a local page (localhost, Loomo's files or the workspace). "
                + "Loomo does not read other sites' pages.");
        var entries = BrowserConsoleWatch.LogFor(core).Recent(10);
        if (entries.Count == 0)
            return new LoomoRoomResult(true, $"Page: {url}\nNo errors or warnings recorded since Loomo started watching this page.");
        var lines = new List<string> { $"Page: {url}", "Recent errors and warnings (newest first):" };
        foreach (var entry in entries)
        {
            var where = entry.Line > 0 ? $"{entry.Url}:{entry.Line}" : entry.Url;
            lines.Add($"- [{entry.Kind}] {entry.Text}" + (where.Length > 0 ? $"  ({where})" : ""));
        }
        return new LoomoRoomResult(true, string.Join("\n", lines));
    }

    // ───── 置く道具 ─────

    private async Task<LoomoRoomResult> ShowFileAsync(string path, int line)
    {
        if (WorkspaceLookup.File(workspace, path) is not { } full)
            return new LoomoRoomResult(false, "That file is not in the user's workspace (or does not exist).");
        await panes.KeepFocusAsync(async () =>
        {
            await editors.OpenAtAsync(full, line, 1);
            return true;
        });
        var where = line > 0 ? $"{workspace.ToDisplayPath(full)}:{line}" : workspace.ToDisplayPath(full);
        ToastService.Info($"Claude が {where} をエディタに出しました{HiddenNote(PaneKind.Editor)}");
        return new LoomoRoomResult(true, $"Shown in the editor pane: {where}");
    }

    private async Task<LoomoRoomResult> ShowUrlAsync(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            return new LoomoRoomResult(false, "Only http:// and https:// URLs can be shown.");
        // 人間が見ているページを置き換えない——新しいタブで。
        await panes.KeepFocusAsync(async () =>
        {
            await browser.OpenInBackgroundTabAsync(uri.AbsoluteUri);
            return true;
        });
        ToastService.Info($"Claude が {uri.Host} をブラウザの新しいタブに出しました{HiddenNote(PaneKind.Browser)}");
        return new LoomoRoomResult(true, $"Opened in a new tab of the browser pane: {uri.AbsoluteUri}");
    }

    /// <summary>Claude が Viewer を出す（<c>show_viewer</c>）。フォーカスは奪わず、隠れているペインを出すための並べ替えもしない。</summary>
    private async Task<LoomoRoomResult> ShowViewerAsync(string id)
    {
        var entry = await Task.Run(() => viewerStore.Find(id));
        if (entry.Manifest is not { } manifest)
            return new LoomoRoomResult(false, entry.Error ?? "The viewer could not be read.");
        var viewer = await panes.KeepFocusAsync(() => viewers.ShowAsync(id));
        var hidden = HiddenNote(PaneKind.Viewer);
        if (viewer?.Status == ViewerTabStatus.NeedsApproval)
        {
            ToastService.Info($"Claude が Viewer「{manifest.Title}」を生やしました。Viewer のペインで中身を確かめて許すと開きます{hidden}");
            return new LoomoRoomResult(true,
                $"The viewer \"{manifest.Title}\" is placed in the viewer pane and is waiting for the user's one-time approval of its api and commands. "
                + "It opens as soon as they approve; you do not need to do anything else.");
        }
        if (viewer?.Status != ViewerTabStatus.Running)
            return new LoomoRoomResult(false, viewer?.Error ?? "The viewer could not be shown.");
        ToastService.Info($"Claude が Viewer「{manifest.Title}」を出しました{hidden}");
        return new LoomoRoomResult(true, $"Shown in the viewer pane: {manifest.Title}. Saving files in its folder reloads it.");
    }

    private async Task<LoomoRoomResult> ShowChangesAsync()
    {
        var origin = await Task.Run(() => provenance.Index.LatestRequest());
        if (origin is null)
            return new LoomoRoomResult(false, "No recent request that changed files was found in this workspace.");
        var files = await panes.KeepFocusAsync(() => provenance.ShowRequestDiffAsync(origin, takeFocus: false));
        if (files == 0)
            return new LoomoRoomResult(false, "The changes of the latest request could not be read from the session record.");
        ToastService.Info($"Claude が頼みごとの差分（{files} ファイル）を Diff に出しました");
        return new LoomoRoomResult(true, $"Shown in the diff pane: {files} file(s) changed by the request \"{origin.PromptHead}\".");
    }

    /// <summary>
    /// Claude の <c>open_terminal</c>（§43.6 D の 2 段目）。<b>新しい</b>タブを足し、コマンドがあれば最初のプロンプトのあとに 1 行だけ送る。
    /// <para>人間がいま見ているタブ（Claude と話しているタブのことが多い）を隠さないよう、タブは前に出さず非表示の置き場で起こす
    /// （置き場もペインの中なので、シェルは Loaded で起きる）。ターミナルに出ているタブが 1 つも無いときだけ、隠すものが無いので出す。
    /// ペインが出ていなければ、並べ替えずに断る（配置を変えない・置き場が見た目の木に無くシェルが起きない）。</para>
    /// </summary>
    private async Task<LoomoRoomResult> OpenTerminalAsync(string? directory, string? command, string? name)
    {
        if (WorkspaceLookup.Folder(workspace, directory) is not { } start)
            return new LoomoRoomResult(false, directory is null
                ? "This workspace has no folder to start a terminal in."
                : "That folder is not in the user's workspace (or does not exist).");
        if (!panes.IsShown(PaneKind.Terminal))
            return new LoomoRoomResult(false,
                "The terminal pane is not shown right now, so no tab was opened. Ask the user to show the terminal pane, then try again.");

        var tab = await panes.KeepFocusAsync(() => Task.FromResult(terminals.OpenInBackground(start, name)));
        TerminalTraceLog.Current?.Tab(tab.Id, "claude-open", name);
        var label = name ?? "新しいタブ";
        var where = workspace.ToDisplayPath(start);
        if (command is null)
        {
            ToastService.Info($"Claude がターミナルに「{label}」を開きました（{where}）");
            return new LoomoRoomResult(true, $"Opened a new terminal tab in {start} (not brought to the front).");
        }

        if (!await TerminalPrompt.WaitForFirstAsync(tab, TerminalPromptTimeout))
        {
            ToastService.Error($"Claude が開いたターミナル「{label}」の準備が間に合わなかったので、コマンドは実行しませんでした");
            return new LoomoRoomResult(false,
                $"A new terminal tab was opened in {start}, but its shell did not become ready in time, so the command was not run.");
        }
        if (!tab.View.SendTerminalInput(command + "\r"))
            return new LoomoRoomResult(false, $"A new terminal tab was opened in {start}, but the command could not be sent to it.");
        ToastService.Info($"Claude がターミナルに「{label}」を開いて実行しました: {command}");
        return new LoomoRoomResult(true,
            $"Opened a new terminal tab in {start} and ran: {command} (not brought to the front; its output does not come back to you).");
    }

    /// <summary>
    /// この Loomo の客か（§45.3 P0b・P0c）。環境変数のタブがこの Loomo のものならそれ。無い・違う（常駐で繋ぎ直したタブ・
    /// 別の Loomo のタブ）なら、claude の祖先の PID の中に自分のタブのシェルを探す。シェルの表は並行に書かれる辞書なので、
    /// UI スレッドを待たない。
    /// <para><b>タブのシェルを通らない claude は客にしない</b>——Loomo が裏で起こした claude（Viewer 作りなど）は祖先に Loomo が
    /// 居るが、人間の画面に物を置かせない約束なので断る（橋は「外」と同じく道具の無い一覧を返す）。</para>
    /// </summary>
    private LoomoCaller? Identify(Guid? tab, IReadOnlyList<int> ancestors)
    {
        var ids = terminals.ShellTabIds.ToList();
        if (tab is { } hinted && ids.Contains(hinted))
            return new LoomoCaller(hinted);
        if (ancestors.Count == 0)
            return null;
        var shells = new Dictionary<int, Guid>();
        foreach (var id in ids)
            if (terminals.ShellProcessId(id) is { } shellPid and > 0)
                shells.TryAdd(shellPid, id);
        for (var i = 0; i < ancestors.Count; i++)
            if (shells.TryGetValue(ancestors[i], out var id))
                return new LoomoCaller(id, Nested: CountClaudes(ancestors.Take(i)) >= 2);
        return null;
    }

    /// <summary>シェルより下の祖先のうち claude のプロセスの数（npm で入れた claude は node として動く）。</summary>
    private static int CountClaudes(IEnumerable<int> pids)
    {
        var count = 0;
        foreach (var pid in pids)
        {
            if (IsClaudeProcess(pid))
                count++;
        }
        return count;
    }

    private static bool IsClaudeProcess(int pid)
    {
        try
        {
            using var process = System.Diagnostics.Process.GetProcessById(pid);
            return process.ProcessName is var name
                && (name.Equals("claude", StringComparison.OrdinalIgnoreCase) || name.Equals("node", StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { return false; }
    }

    /// <summary>フック（§45.3 P0a）。承認待ち・セッションの結び付けを UI へ渡す。UserPromptSubmit は知らせを添える。
    /// claude の中から起こされた claude のフックはタブに結ばない（タブのセッションが <c>claude -p</c> のものに替わってしまう）。</summary>
    private Task<JsonObject?> HookAsync(LoomoCaller caller, JsonObject hookEvent)
    {
        var dispatcher = window.Window.Dispatcher;
        var name = (string?)hookEvent["hook_event_name"];
        // ターンの始まりと終わりは、答えを返す仕事（下）とは別に UI へも渡す——ターミナルの札（§15.4）を出す・消す。
        if (name is "UserPromptSubmit" or "Stop" && caller.Tab is { } turnTab && !caller.Nested)
            dispatcher.BeginInvoke(() => hooks.Receive(turnTab, hookEvent));
        if (name == "UserPromptSubmit")
            return Task.FromResult(NoteForPrompt(caller, hookEvent));
        if (name == "Stop")
            return Task.FromResult<JsonObject?>(null);
        if (name == "PreToolUse")
            return UnsavedNoteAsync(hookEvent);
        if (caller.Tab is { } tab && !caller.Nested)
            dispatcher.BeginInvoke(() => hooks.Receive(tab, hookEvent));
        if (name == "SessionStart")
            return Task.FromResult(GuideForSession(caller, hookEvent));
        return Task.FromResult<JsonObject?>(null);
    }

    /// <summary>
    /// ファイルを読む・書く道具の前（PreToolUse）：そのファイルを人が開いていて、まだ保存していなければ Claude に知らせる（§45.5）。
    /// 保存はしない（人の書きかけを勝手に確定させない）。本文の写しは UI で取り、ディスクを読むのと差分は裏で。
    /// 開いていない・保存済みなら何も返さない（道具はふつうに進む）。
    /// </summary>
    private async Task<JsonObject?> UnsavedNoteAsync(JsonObject hookEvent)
    {
        if (ClaudeUnsavedNote.TargetPath(hookEvent) is not { Length: > 0 } path)
            return null;
        var toolName = (string?)hookEvent["tool_name"] ?? "";
        var full = Path.IsPathRooted(path) ? path
            : (string?)hookEvent["cwd"] is { Length: > 0 } cwd ? Path.GetFullPath(Path.Combine(cwd, path)) : path;
        var buffer = await window.Window.Dispatcher.InvokeAsync(() =>
            editors.FindTab(full) is { IsRealized: true } tab && tab.Control.IsModified ? tab.Control.Text : null);
        if (buffer is null)
            return null;
        return await Task.Run(() =>
        {
            string? disk = null;
            try { disk = File.Exists(full) ? File.ReadAllText(full) : null; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            return ClaudeUnsavedNote.Output(ClaudeUnsavedNote.Format(full, toolName, disk, buffer));
        }).ConfigureAwait(false);
    }

    private System.Windows.Threading.Dispatcher UiDispatcher => window.Window.Dispatcher;
    private string ViewerGuideText() => ViewerGuide.Text(viewerStore);
    private Task<LoomoRoomResult> ShowDiffFromClaudeAsync(LoomoCaller? caller, LoomoDiffRequest request)
        => changes.ShowDiffFromClaudeAsync(caller, request);

    private sealed class RoomHost(LoomoMcpFeature feature) : ILoomoRoomHost
    {
        private System.Windows.Threading.Dispatcher Dispatcher => feature.UiDispatcher;
        private Task<T> OnUi<T>(Func<Task<T>> run) => Dispatcher.InvokeAsync(run).Task.Unwrap();

        public Task<LoomoRoomResult> ShowFileAsync(string path, int line) => OnUi(() => feature.ShowFileAsync(path, line));
        public Task<LoomoRoomResult> ShowUrlAsync(string url) => OnUi(() => feature.ShowUrlAsync(url));

        // Viewer（§44.2）：書き方を読む・出す。ファイルを書くのは Claude Code 自身。
        public string ViewerGuide() => feature.ViewerGuideText();

        // 自分のテンプレート（§3）：書き方と一覧を読む。使うのも作るのも Claude Code 自身の道具。
        public string TemplateGuide() => sk0ya.Loomo.App.Services.TemplateGuide.Text();

        public LoomoCaller? Identify(Guid? tab, IReadOnlyList<int> ancestors) => feature.Identify(tab, ancestors);
        public Task<JsonObject?> HookAsync(LoomoCaller caller, JsonObject hookEvent) => feature.HookAsync(caller, hookEvent);
        public Task<LoomoRoomResult> ShowViewerAsync(string id) => OnUi(() => feature.ShowViewerAsync(id));
        public Task<LoomoRoomResult> WhatHumanSeesAsync() => Dispatcher.InvokeAsync(feature.DescribeHumanView).Task;
        public Task<LoomoRoomResult> BrowserErrorsAsync() => Dispatcher.InvokeAsync(feature.DescribeBrowserErrors).Task;
        public Task<LoomoRoomResult> GrabbleNotesAsync() => OnUi(feature.DescribeGrabbleNotesAsync);
        public bool TerminalOutputEnabled => feature.ReadsTerminalOutput;
        public Task<LoomoRoomResult> TerminalOutputAsync(LoomoCaller? caller)
            => Dispatcher.InvokeAsync(() => feature.DescribeTerminalOutput(caller)).Task;

        public Task<LoomoRoomResult> ShowDiffAsync(LoomoCaller? caller, LoomoDiffRequest request)
            => OnUi(() => feature.ShowDiffFromClaudeAsync(caller, request));

        public Task<LoomoRoomResult> OpenTerminalAsync(string? directory, string? command, string? name)
            => OnUi(() => feature.OpenTerminalAsync(directory, command, name));

        public bool ParallelWorkEnabled => feature.ParallelWork;
        public Task<LoomoRoomResult> StartParallelWorkAsync(LoomoCaller? caller, string name, string brief, string? directory)
            => OnUi(() => feature.StartParallelWorkAsync(caller, name, brief, directory));

        public Task<LoomoRoomResult> ShowChangesAsync() => OnUi(feature.ShowChangesAsync);
    }
}
