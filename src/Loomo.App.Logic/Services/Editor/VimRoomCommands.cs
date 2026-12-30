using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Threading;
using Editor.Core.Engine;
using Editor.Core.Extensibility;
using Editor.Core.Models;
using sk0ya.Loomo.App.ViewModels;

namespace sk0ya.Loomo.App.Services;

/// <summary>
/// エディタの Vim のコマンドモード（Ex）が部屋へ頼むことの受け口。
/// <list type="bullet">
/// <item>:q :wq :x … は分割を閉じる（分割が無ければタブを閉じる）。:qa :wqa :xa はエディタのタブを全部閉じる（Loomo 本体は終わらない）</item>
/// <item>:ls :b :bn :bd :wa :bufdo :argdo はエディタのタブを相手にする（<see cref="EditorTabWorkbench"/>）</item>
/// <item>:grep :vimgrep と :cn :cp :cc :copen :cfirst :cnfile :colder :cdo … は検索の画面の結果を相手にする</item>
/// <item>:only :resize :wincmd はエディタの分割（PaneSplitView）を、:wincmd h/j/k/l は Ctrl+W h/j/k/l と同じペインの移動</item>
/// <item>:terminal :terms :termnext :termselect :termclose はターミナルペインのタブ</item>
/// <item>:mksession は開いているタブを Vim script に書き出し、:source はそれ（と vimrc の設定）を読み込む</item>
/// </list>
/// location list（:lopen :lnext …）はエディタが今のファイルの診断・:lvimgrep の一致で持つので、ここでは受けない。
/// </summary>
internal sealed class VimRoomCommands
{
    private readonly IWorkspaceService workspace;
    private readonly SearchPanelViewModel search;
    private readonly Func<Guid, bool> isTerminalBusy;
    private readonly UIElement paneHost;
    private readonly IRoomWorkspace room;
    private readonly IRoomWindow window;
    private readonly IRoomEditorViews editors;
    private readonly IRoomTerminals terminals;
    private readonly IRoomPanes panes;
    private readonly IRoomSearch searchScreen;

    /// <param name="isTerminalBusy">そのターミナルのタブで前面のコマンドが動いているか。</param>
    /// <param name="paneHost">ペインを並べている要素（分割の窓の位置を測る基準）。</param>
    public VimRoomCommands(IWorkspaceService workspace, SearchPanelViewModel search, Func<Guid, bool> isTerminalBusy, UIElement paneHost,
        IRoomWorkspace room, IRoomWindow window, IRoomEditorViews editors, IRoomTerminals terminals, IRoomPanes panes, IRoomSearch searchScreen)
    {
        this.workspace = workspace;
        this.search = search;
        this.isTerminalBusy = isTerminalBusy;
        this.paneHost = paneHost;
        this.room = room;
        this.window = window;
        this.editors = editors;
        this.terminals = terminals;
        this.panes = panes;
        this.searchScreen = searchScreen;
    }

    private int IndexOfTab(EditorTab tab)
    {
        var tabs = editors.Tabs;
        for (var i = 0; i < tabs.Count; i++)
            if (ReferenceEquals(tabs[i], tab))
                return i;
        return -1;
    }

    /// <summary>エディタの Ex コマンドが部屋へ頼むことを受ける。</summary>
    public void Wire(VimEditorControl control) {
        control.Workbench = new EditorTabWorkbench(this, control);
        control.WindowCloseRequested += async (_, e) => await OnVimWindowCloseAsync(control, e);
        control.QuitRequested += async (_, e) => await OnVimQuitAllAsync(e);
        control.WindowCommandRequested += (_, e) => OnVimWindowCommand(control, e);
        control.WindowNavRequested += (_, e) => OnVimWindowNav(e.Dir);
        control.GrepRequested += (_, e) => StartVimGrep(control, e.Pattern, e.FileGlob, e.IgnoreCase);
        control.ProjectReplaceRequested += (_, e) => StartVimProjectReplace(control, e);
        control.QuickfixReplaceRequested += (_, replacement) => PrefillQuickfixReplace(replacement);
        control.QuickfixOpenRequested += (_, _) => ShowSearchPaneForQuickfix();
        control.QuickfixCloseRequested += (_, _) => searchScreen.Hide();
        control.QuickfixNextRequested += (_, count) => StepQuickfix(control, count);
        control.QuickfixPrevRequested += (_, count) => StepQuickfix(control, -count);
        control.QuickfixGotoRequested += (_, index) => GotoQuickfix(control, index);
        control.ListCommandRequested += async (_, e) => await OnVimListCommandAsync(control, e);
        control.TerminalRequested += async (_, command) => await OpenTerminalFromVimAsync(control, command);
        control.TerminalCommandRequested += async (_, e) => await OnVimTerminalCommandAsync(control, e);
        control.MkSessionRequested += (_, path) => WriteVimSession(control, path);
        control.SourceRequested += async (_, path) => await SourceVimFileAsync(control, path);
    }

    private EditorTab? EditorTabOf(VimEditorControl control)
        => editors.Tabs.FirstOrDefault(t => t.IsRealized && ReferenceEquals(t.Control, control));

    // ── :q :wq :x / :qa :wqa :xa ─────────────────────────────────────

    private async Task OnVimWindowCloseAsync(VimEditorControl control, WindowCloseRequestedEventArgs e) {
        // 閉じるのは、そのエディタが今の打鍵の後始末（コマンドラインを消す・Normal へ戻る）を終えてから
        await Dispatcher.Yield(DispatcherPriority.Background);
        // :wq / :x は保存を頼んだ直後に来る。走っている保存に相乗りして、書けてから閉じる。
        if (e.AfterWrite && !await editors.SaveControlAsync(control))
            return;
        if (EditorTabOf(control) is not { } tab)
            return;
        if ((editors.Views?.LeafCount ?? 0) > 1 && editors.Views!.FocusedTabId == tab.Id) {
            editors.CloseView();
            return;
        }
        editors.Close(tab);
    }

    private Task? _vimSaveAll;

    private async Task OnVimQuitAllAsync(QuitRequestedEventArgs e) {
        await Dispatcher.Yield(DispatcherPriority.Background);
        if (e.AfterWrite && _vimSaveAll is { } saving) {
            try { await saving; }
            catch (Exception ex) {
                ToastService.Error($"保存に失敗したのでタブを閉じませんでした: {ex.Message}");
                return;
            }
        }
        CloseAllEditorTabs();
    }

    private void CloseAllEditorTabs() {
        foreach (var tab in editors.Tabs.ToList())
            editors.Close(tab);
    }

    // ── 窓（エディタの分割） ─────────────────────────────────────────

    private const double VimLinePixels = 20;   // :resize N の 1 行・1 桁の大きさ（だいたい）
    private const double VimColumnPixels = 9;

    private void OnVimWindowCommand(VimEditorControl control, WindowCommandRequestedEvent e) {
        var views = editors.Views;
        bool split = (views?.LeafCount ?? 0) > 1;
        bool done = e.Kind switch {
            WindowCommandKind.Close => split && CloseFocusedEditorViewport(),
            WindowCommandKind.Only => views?.CloseOthers() == true && AfterViewportChange(),
            WindowCommandKind.Equalize => split && Run(() => views!.Equalize()),
            WindowCommandKind.PreviousWindow => views?.FocusPreviousViewport() == true,
            WindowCommandKind.TopWindow => views?.FocusEdgeViewport(first: true) == true,
            WindowCommandKind.BottomWindow => views?.FocusEdgeViewport(first: false) == true,
            WindowCommandKind.Exchange => views?.ExchangeWithNext() == true && AfterViewportChange(),
            WindowCommandKind.Rotate => views?.Rotate(e.Count < 0 ? -1 : 1) == true && AfterViewportChange(),
            WindowCommandKind.IncreaseHeight => views?.Resize(SplitKind.Rows, e.Count * VimLinePixels, null) == true,
            WindowCommandKind.DecreaseHeight => views?.Resize(SplitKind.Rows, -e.Count * VimLinePixels, null) == true,
            WindowCommandKind.IncreaseWidth => views?.Resize(SplitKind.Columns, e.Count * VimColumnPixels, null) == true,
            WindowCommandKind.DecreaseWidth => views?.Resize(SplitKind.Columns, -e.Count * VimColumnPixels, null) == true,
            WindowCommandKind.SetHeight => views?.Resize(SplitKind.Rows, 0, e.Count * VimLinePixels) == true,
            WindowCommandKind.SetWidth => views?.Resize(SplitKind.Columns, 0, e.Count * VimColumnPixels) == true,
            _ => false,
        };
        if (done) {
            room.Save();
            return;
        }
        control.ShowStatusMessage(e.Kind switch {
            WindowCommandKind.Close => "E444: Cannot close last window（分割が 1 つだけです。タブを閉じるのは :q）",
            WindowCommandKind.MoveToNewTab => "E: Loomo のエディタにはタブページが無いので、窓を別のタブへは移せません",
            WindowCommandKind.Only => "Already only one window",
            _ => "E: 分割がないので、この窓の操作はできません",
        });
    }

    private bool CloseFocusedEditorViewport() {
        editors.CloseView();
        return true;
    }

    private bool AfterViewportChange() {
        if (editors.Views?.FocusedTabId is { } id && editors.Tabs.FirstOrDefault(t => t.Id == id) is { } tab)
            editors.Activate(tab);
        return true;
    }

    private static bool Run(Action action) {
        action();
        return true;
    }

    private void OnVimWindowNav(WindowNavDir dir) {
        switch (dir) {
            case WindowNavDir.Left: panes.FocusToward(DropZone.Left); break;
            case WindowNavDir.Right: panes.FocusToward(DropZone.Right); break;
            case WindowNavDir.Up: panes.FocusToward(DropZone.Above); break;
            case WindowNavDir.Down: panes.FocusToward(DropZone.Below); break;
            case WindowNavDir.Next: FocusNextEditorViewport(+1); break;
            case WindowNavDir.Prev: FocusNextEditorViewport(-1); break;
        }
    }

    private void FocusNextEditorViewport(int step) {
        if (editors.Views is not { LeafCount: > 1 } views)
            return;
        var ids = views.ViewportRects(paneHost).Select(r => r.Id).ToList();
        int index = views.FocusedViewportId is { } current ? ids.IndexOf(current) : -1;
        views.FocusViewport(ids[((index + step) % ids.Count + ids.Count) % ids.Count]);
        AfterViewportChange();
    }

    // ── quickfix ＝ 検索の画面の結果 ──────────────────────────────────

    private int _quickfixIndex = -1;

    private List<SearchMatchItem> QuickfixItems() {
        var items = new List<SearchMatchItem>();
        void Walk(IEnumerable<object> nodes) {
            foreach (var node in nodes) {
                switch (node) {
                    case SearchFileGroup group: items.AddRange(group.Matches.Where(m => !m.IsTerminal && !search.IsOutside(m))); break;
                    case SearchFolderNode folder: Walk(folder.Children); break;
                }
            }
        }
        Walk(search.DisplayedResults);
        return items;
    }

    private void ShowSearchPaneForQuickfix() => searchScreen.Show();

    /// <summary>:grep / :vimgrep — 検索の画面でワークスペースを検索し、終わったら最初の一致へ。前の結果はタブに残す（:colder で戻れる）。</summary>
    private void StartVimGrep(VimEditorControl control, string pattern, string? fileGlob, bool ignoreCase) {
        var panel = search;
        panel.PinResults();
        panel.ShowLive();
        panel.Place = null;
        var dotnet = VimPattern.ToDotNet(pattern, out var caseOverride);
        panel.Scope = SearchScope.Text;
        panel.UseRegex = true;
        panel.CaseSensitive = !(caseOverride ?? ignoreCase);
        panel.IncludeGlob = fileGlob switch {
            null => "",
            "%" => Path.GetFileName(control.FilePath ?? ""),
            _ => fileGlob,
        };
        panel.Query = dotnet;
        _quickfixIndex = -1;
        ShowSearchPaneForQuickfix();
        control.ShowStatusMessage($":grep {pattern} — 探しています");
        _ = JumpToFirstQuickfixWhenDoneAsync(control, dotnet);
    }

    // 検索が終わったら最初の一致へ（Vim の :grep と同じ）。別の検索に変わっていたら何もしない。
    private async Task JumpToFirstQuickfixWhenDoneAsync(VimEditorControl control, string query) {
        var panel = search;
        var deadline = DateTime.UtcNow.AddSeconds(30);
        await Task.Delay(250);   // 入力をまとめる待ち（160ms）より長く
        while (panel.IsBusy && DateTime.UtcNow < deadline)
            await Task.Delay(100);
        if (panel.Query != query)
            return;
        if (QuickfixItems().Count == 0) {
            control.ShowStatusMessage($"E480: No match: {query}");
            return;
        }
        GotoQuickfix(control, 0);
    }

    private void GotoQuickfix(VimEditorControl control, int index) {
        var items = QuickfixItems();
        if (items.Count == 0) {
            control.ShowStatusMessage("E42: No Errors（検索の結果がありません。:grep で探せます）");
            return;
        }
        if (index < 0) index = Math.Max(0, _quickfixIndex);
        if (index >= items.Count) {
            control.ShowStatusMessage("E553: No more items");
            return;
        }
        _quickfixIndex = index;
        var item = items[index];
        search.Activate(item);
        ShowQuickfixPosition(index, items.Count, item);
    }

    private void ShowQuickfixPosition(int index, int count, SearchMatchItem item) {
        var message = $"({index + 1} of {count}): {item.RelativePath}:{item.Line} {item.LineText.Trim()}";
        window.Window.Dispatcher.BeginInvoke(() => editors.ActiveTab?.Control.ShowStatusMessage(message), DispatcherPriority.Background);
    }

    private void StepQuickfix(VimEditorControl control, int delta) {
        var items = QuickfixItems();
        if (items.Count == 0) {
            GotoQuickfix(control, 0);
            return;
        }
        int start = _quickfixIndex < 0 ? (delta > 0 ? -1 : items.Count) : _quickfixIndex;
        int target = start + delta;
        if (target < 0 || target >= items.Count) {
            control.ShowStatusMessage("E553: No more items");
            return;
        }
        GotoQuickfix(control, target);
    }

    private void StepQuickfixFile(VimEditorControl control, int direction, int count) {
        var items = QuickfixItems();
        if (items.Count == 0) {
            GotoQuickfix(control, 0);
            return;
        }
        int index = Math.Max(0, _quickfixIndex);
        for (int n = 0; n < count; n++) {
            var file = items[index].FullPath;
            int i = index;
            if (direction > 0) {
                while (i < items.Count && items[i].FullPath == file) i++;
                if (i >= items.Count) { control.ShowStatusMessage("E553: No more items"); return; }
            } else {
                while (i >= 0 && items[i].FullPath == file) i--;   // :cpfile は前のファイルの最後の一致へ
                if (i < 0) { control.ShowStatusMessage("E553: No more items"); return; }
            }
            index = i;
        }
        GotoQuickfix(control, index);
    }

    private async Task OnVimListCommandAsync(VimEditorControl control, ListCommandRequestedEvent e) {
        var items = QuickfixItems();
        switch (e.Kind) {
            case ListCommandKind.First: GotoQuickfix(control, 0); break;
            case ListCommandKind.Last: GotoQuickfix(control, Math.Max(0, items.Count - 1)); break;
            case ListCommandKind.NextFile: StepQuickfixFile(control, +1, e.Count); break;
            case ListCommandKind.PreviousFile: StepQuickfixFile(control, -1, e.Count); break;
            case ListCommandKind.Older or ListCommandKind.Newer: StepSearchResultTab(control, e.Kind == ListCommandKind.Older ? 1 : -1, e.Count); break;
            case ListCommandKind.Do or ListCommandKind.FileDo: await RunInQuickfixAsync(control, e.Argument ?? "", perFile: e.Kind == ListCommandKind.FileDo); break;
        }
    }

    // :colder / :cnewer — 検索の画面のタブ（今の検索 → 残したタブを新しい順）を行き来する
    private void StepSearchResultTab(VimEditorControl control, int olderSteps, int count) {
        var panel = search;
        var stack = new List<Guid?> { null };
        stack.AddRange(panel.PinnedTabs.Reverse().Select(t => (Guid?)t.Id));
        var current = panel.TabStrip.FirstOrDefault(t => t.IsActive)?.TabId;
        int index = stack.IndexOf(current);
        int target = index + olderSteps * Math.Max(1, count);
        if (target < 0 || target >= stack.Count) {
            control.ShowStatusMessage(olderSteps > 0 ? "E380: At bottom of quickfix stack" : "E381: At top of quickfix stack");
            return;
        }
        if (stack[target] is { } id) panel.ShowTab(id);
        else panel.ShowLive();
        _quickfixIndex = -1;
        ShowSearchPaneForQuickfix();
        control.ShowStatusMessage($"error list {stack.Count - target} of {stack.Count}; {QuickfixItems().Count} items");
    }

    // :cdo {cmd} / :cfdo {cmd} — 結果（ファイル）を順に開いて、そのエディタで {cmd} を実行する
    private async Task RunInQuickfixAsync(VimEditorControl control, string command, bool perFile) {
        var items = QuickfixItems();
        if (items.Count == 0) {
            control.ShowStatusMessage("E42: No Errors");
            return;
        }
        var targets = perFile
            ? items.GroupBy(i => i.FullPath, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).ToList()
            // 同じファイルの中は下から：行を足す・消すコマンドでも、まだの一致の行がずれない
            : items.GroupBy(i => i.FullPath, StringComparer.OrdinalIgnoreCase)
                .SelectMany(g => g.OrderByDescending(i => i.Line).ThenByDescending(i => i.Column)).ToList();
        foreach (var item in targets) {
            await editors.OpenAtAsync(item.FullPath, item.Line, item.Column);
            if (editors.ActiveTab is not { } tab ||
                !string.Equals(tab.PeekFilePath, item.FullPath, StringComparison.OrdinalIgnoreCase))
                continue;
            tab.Control.ExecuteCommand(command);
        }
        editors.ActiveTab?.Control.ShowStatusMessage($"{targets.Count} {(perFile ? "ファイル" : "か所")}で :{command} を実行しました");
    }

    // :greplace /pat/rep/ — 検索の画面に検索と置換を入れておく（書き換えは人が「すべて置換」で確かめてから）
    private void StartVimProjectReplace(VimEditorControl control, ProjectReplaceRequestedEventArgs e) {
        StartVimGrep(control, e.Pattern, e.FileGlob, e.IgnoreCase);
        PrefillQuickfixReplace(e.Replacement);
    }

    private void PrefillQuickfixReplace(string replacement) {
        var panel = search;
        panel.ReplaceText = ToDotNetReplacement(replacement);
        panel.IsReplaceVisible = true;
        ShowSearchPaneForQuickfix();
        editors.ActiveTab?.Control.ShowStatusMessage("置換は検索の画面で確かめてから「すべて置換」で確定してください");
    }

    // Vim の置換（\1 &）を検索の画面の置換（.NET の $1 $0）へ
    private static string ToDotNetReplacement(string vim) {
        var sb = new StringBuilder();
        for (int i = 0; i < vim.Length; i++) {
            char c = vim[i];
            if (c == '$') { sb.Append("$$"); continue; }
            if (c == '&') { sb.Append("$0"); continue; }
            if (c == '\\' && i + 1 < vim.Length) {
                char n = vim[++i];
                sb.Append(n switch {
                    >= '0' and <= '9' => "${" + n + "}",
                    't' => "\t",
                    'r' or 'n' => "\n",
                    _ => n.ToString(),
                });
                continue;
            }
            sb.Append(c);
        }
        return sb.ToString();
    }

    // ── ターミナル ──────────────────────────────────────────────────

    private static readonly TimeSpan VimTerminalPromptTimeout = TimeSpan.FromSeconds(20);

    /// <summary>:terminal [cmd] — 新しいターミナルのタブを開いて前に出す（人が打ったので）。cmd があれば最初のプロンプトの後に 1 行送る。</summary>
    private async Task OpenTerminalFromVimAsync(VimEditorControl control, string? command) {
        var start = control.WorkingDirectory is { } wd && Directory.Exists(wd)
            ? wd
            : workspace.FolderForOrPrimary(control.FilePath ?? "") ?? workspace.PrimaryFolder;
        if (start is null || !Directory.Exists(start)) {
            control.ShowStatusMessage("E: ターミナルを開くフォルダーがありません");
            return;
        }
        panes.EnsureVisible(PaneKind.Terminal);
        var tab = terminals.OpenAt(start);
        if (command is null)
            return;
        if (!await TerminalPrompt.WaitForFirstAsync(tab, VimTerminalPromptTimeout)) {
            ToastService.Error($"ターミナルの準備が間に合わなかったので、コマンドは送りませんでした: {command}");
            return;
        }
        tab.View.SendTerminalInput(command + "\r");
    }

    private async Task OnVimTerminalCommandAsync(VimEditorControl control, TerminalCommandRequestedEvent e) {
        var tabs = terminals.Tabs.ToList();
        if (tabs.Count == 0 && e.Kind != TerminalCommandKind.List) {
            control.ShowStatusMessage("E: ターミナルのタブがありません（:terminal で開けます）");
            return;
        }
        int current = terminals.ActiveTab is { } active ? tabs.FindIndex(t => t.Id == active.Id) : -1;
        switch (e.Kind) {
            case TerminalCommandKind.List: {
                if (tabs.Count == 0) { control.ShowStatusMessage("ターミナルのタブはありません"); return; }
                var lines = tabs.Select((t, i) =>
                    $"{i + 1,3} {(i == current ? "%a" : "  ")} {t.CustomName ?? t.View.HeaderTitle}{(isTerminalBusy(t.Id) ? "  （実行中）" : "")}");
                control.ShowStatusMessage(string.Join("\n", lines));
                return;
            }
            case TerminalCommandKind.Next or TerminalCommandKind.Previous: {
                int step = e.Kind == TerminalCommandKind.Next ? 1 : -1;
                var next = tabs[((Math.Max(0, current) + step) % tabs.Count + tabs.Count) % tabs.Count];
                panes.EnsureVisible(PaneKind.Terminal);
                terminals.Activate(next.Id, focus: false);
                return;
            }
            case TerminalCommandKind.Select: {
                int n = e.TerminalNumber ?? 0;
                if (n < 1 || n > tabs.Count) { control.ShowStatusMessage($"E: ターミナル {n} はありません"); return; }
                panes.EnsureVisible(PaneKind.Terminal);
                terminals.Activate(tabs[n - 1].Id);
                return;
            }
            case TerminalCommandKind.Close: {
                var target = e.TerminalNumber is { } number
                    ? (number >= 1 && number <= tabs.Count ? tabs[number - 1] : null)
                    : terminals.ActiveTab;
                if (target is null) { control.ShowStatusMessage("E: そのターミナルはありません"); return; }
                if (!e.Force && isTerminalBusy(target.Id)) {
                    control.ShowStatusMessage("E: そのターミナルではコマンドが動いています（閉じるなら :termclose!）");
                    return;
                }
                await terminals.CloseAsync(target.Id);
                return;
            }
        }
    }

    // ── :mksession / :source ─────────────────────────────────────────

    private void WriteVimSession(VimEditorControl control, string path) {
        var files = editors.Tabs.Where(t => t.PeekFilePath is { Length: > 0 } && !t.PeekIsVirtual).ToList();
        var sb = new StringBuilder();
        sb.AppendLine("\" Vim session file — Loomo のエディタのタブ");
        sb.AppendLine("\" :source でこのタブを開き直す");
        for (int i = 0; i < files.Count; i++) {
            var tab = files[i];
            var file = tab.PeekFilePath!;
            sb.AppendLine($"{(i == 0 ? "edit" : "tabedit")} {(file.Contains(' ') ? $"\"{file}\"" : file)}");
            if (tab.IsRealized) {
                var cursor = tab.Control.Engine.Cursor;
                sb.AppendLine($"call cursor({cursor.Line + 1}, {cursor.Column + 1})");
            }
        }
        if (editors.ActiveTab is { } active && files.FindIndex(t => t.Id == active.Id) is var activeIndex and > 0)
            sb.AppendLine($"tabnext {activeIndex + 1}");
        try {
            File.WriteAllText(path, sb.ToString());
            control.ShowStatusMessage($"\"{path}\" に {files.Count} 個のタブを書き出しました");
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            control.ShowStatusMessage($"E: {path} に書けませんでした: {ex.Message}");
        }
    }

    private static readonly Regex SessionOpenLine = new(@"^(?:e|edit|tabe|tabedit|tabnew)\s+(?<path>.+)$", RegexOptions.Compiled);
    private static readonly Regex SessionCursorLine = new(@"^call\s+cursor\(\s*(?<l>\d+)\s*,\s*(?<c>\d+)\s*\)$", RegexOptions.Compiled);

    /// <summary>:source — 設定（:set :map :hi …）はこのエディタへ効かせ、ファイルを開く行（:mksession の出力）はタブで開く。</summary>
    private async Task SourceVimFileAsync(VimEditorControl control, string path) {
        if (!control.SourceScript(path))
            return;
        string[] lines;
        try { lines = await File.ReadAllLinesAsync(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return; }
        int opened = 0;
        foreach (var raw in lines) {
            var line = raw.Trim();
            if (SessionOpenLine.Match(line) is { Success: true } open) {
                var file = open.Groups["path"].Value.Trim().Trim('"');
                if (!Path.IsPathRooted(file))
                    file = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(path) ?? "", file));
                if (!File.Exists(file))
                    continue;
                await editors.OpenFileAsync(file);
                opened++;
            } else if (SessionCursorLine.Match(line) is { Success: true } cursor && opened > 0) {
                editors.ActiveTab?.Control.NavigateTo(int.Parse(cursor.Groups["l"].Value) - 1, int.Parse(cursor.Groups["c"].Value) - 1);
            }
        }
        if (opened > 0)
            editors.ActiveTab?.Control.ShowStatusMessage($"\"{Path.GetFileName(path)}\" から {opened} 個のファイルを開きました");
    }

    // ── :cd の基点 ──────────────────────────────────────────────────

    // 自分で入れた作業フォルダー。:cd で人が変えたもの（ここと違う値）は上書きしない。
    private readonly ConditionalWeakTable<VimEditorControl, string> _autoWorkingDirectory = new();

    /// <summary>エディタの作業フォルダー（:e :w :r の相対パス・:! の起点）を、そのファイルが入っているワークスペースのフォルダーへ。</summary>
    public void SyncWorkingDirectory(EditorTab tab) {
        if (!tab.IsRealized)
            return;
        var control = tab.Control;
        var folder = workspace.FolderForOrPrimary(control.FilePath ?? "");
        if (folder is null)
            return;
        bool userChanged = control.WorkingDirectory is { } current &&
            (!_autoWorkingDirectory.TryGetValue(control, out var auto) || !string.Equals(auto, current, StringComparison.OrdinalIgnoreCase));
        if (userChanged)
            return;
        control.WorkingDirectory = folder;
        _autoWorkingDirectory.AddOrUpdate(control, folder);
    }

    // ── :ls :b :bn :bd :wa :bufdo ＝ エディタのタブ ───────────────────────

    private sealed class EditorTabWorkbench(VimRoomCommands shell, VimEditorControl owner) : IEditorWorkbench {
        public IReadOnlyList<WorkbenchBuffer> Buffers {
            get {
                var tabs = shell.editors.Tabs;
                var current = shell.EditorTabOf(owner);
                var alternate = tabs.Where(t => !ReferenceEquals(t, current))
                    .OrderByDescending(t => t.LastSeenUtc).FirstOrDefault();
                return tabs.Select((t, i) => new WorkbenchBuffer(
                    i + 1,
                    t.PeekTitleSource is { Length: > 0 } title ? Path.GetFileName(title) : "[No Name]",
                    t.PeekIsVirtual ? null : t.PeekFilePath,
                    t.PeekIsModified,
                    ReferenceEquals(t, current),
                    ReferenceEquals(t, alternate),
                    t.IsRealized ? t.Control.Engine.Cursor.Line + 1 : 0)).ToList();
            }
        }

        private EditorTab? TabAt(int number) =>
            number >= 1 && number <= shell.editors.Tabs.Count ? shell.editors.Tabs[number - 1] : null;

        public string? ActivateBuffer(int number) {
            if (TabAt(number) is not { } tab)
                return $"E86: Buffer {number} does not exist";
            shell.editors.Show(tab);
            return null;
        }

        public string? NewBuffer() {
            _ = shell.editors.OpenNewAsync(null);
            return null;
        }

        public string? CloseBuffer(int? number, bool force) {
            var tab = number is { } n ? TabAt(n) : shell.EditorTabOf(owner);
            if (tab is null)
                return $"E516: No buffers were deleted";
            if (!force && tab.PeekIsModified)
                return $"E89: No write since last change for buffer {shell.IndexOfTab(tab) + 1} (add ! to override)";
            shell.editors.Close(tab);
            return null;
        }

        public string? SaveAll(bool onlyModified) {
            var dirty = shell.editors.Tabs.Where(t => t.PeekIsModified && !t.PeekIsVirtual).ToList();
            if (dirty.FirstOrDefault(t => string.IsNullOrEmpty(t.PeekFilePath)) is { } untitled)
                return $"E141: No file name for buffer {shell.IndexOfTab(untitled) + 1}";
            shell._vimSaveAll = Task.WhenAll(dirty.Select(t => shell.editors.SaveControlAsync(t.Control)));
            return null;
        }

        public string? CloseAll(bool force, bool afterWrite) {
            if (!force && shell.editors.Tabs.FirstOrDefault(t => t.PeekIsModified) is { } dirty)
                return $"E162: No write since last change for buffer \"{Path.GetFileName(dirty.PeekFilePath ?? "[No Name]")}\"";
            shell.CloseAllEditorTabs();
            return null;
        }

        public string? RunInBuffers(IReadOnlyList<string>? paths, string command) {
            _ = RunAsync();
            return null;

            async Task RunAsync() {
                var targets = paths is null
                    ? shell.editors.Tabs.Where(t => t.PeekFilePath is { Length: > 0 }).Select(t => t.PeekFilePath!).ToList()
                    : paths.ToList();
                foreach (var path in targets) {
                    await shell.editors.OpenFileAsync(path);
                    if (shell.editors.ActiveTab is { } tab &&
                        string.Equals(tab.PeekFilePath, path, StringComparison.OrdinalIgnoreCase))
                        tab.Control.ExecuteCommand(command);
                }
                shell.editors.ActiveTab?.Control.ShowStatusMessage($"{targets.Count} 個のファイルで :{command} を実行しました");
            }
        }
    }
}
