using System.IO;
using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.Core.Files;
using sk0ya.Loomo.Core.Markdown;

namespace sk0ya.Loomo.App.Services;

/// <summary>
/// エディタとターミナルの右クリックに足す部屋の項目（選択を送る・場所のリンク・表・パスの書き換え・Git・ブレークポイント・比べる・スクリプトの実行・ブラウザで調べる）と、その実行。
/// </summary>
internal sealed partial class SelectionActions
{
    private readonly RoomTabs _tabs;
    private readonly ShellViewModel _vm;
    private readonly IWorkspaceService _workspace;
    private readonly ClaudeInputSender ClaudeInput;
    private readonly ClaudeProvenanceFeature Provenance;
    private readonly SemanticSelectionFeature SemanticSelection;
    private readonly TerminalSupportViewModel _terminalSupport;
    private readonly IRoomDiff diff;
    private readonly IRoomEditors editors;
    private readonly IRoomPanes panes;
    private readonly IRoomWorkspace room;
    private readonly IRoomWindow window;

    private readonly ISelectionActionsView view;
    private readonly BrowserPaneController BrowserRoom;
    private readonly BrowserSupportFeature BrowserSupport;

    public SelectionActions(ISelectionActionsView view, BrowserPaneController browserRoom, BrowserSupportFeature browserSupport, RoomTabs tabs, ShellViewModel vm, IWorkspaceService workspace, ClaudeInputSender claudeInput, ClaudeProvenanceFeature provenance, SemanticSelectionFeature semanticSelection, TerminalSupportViewModel terminalsupport, IRoomDiff diff, IRoomEditors editors, IRoomPanes panes, IRoomWorkspace room, IRoomWindow window)
    {
        this.view = view;
        BrowserRoom = browserRoom;
        BrowserSupport = browserSupport;
        _tabs = tabs;
        _vm = vm;
        _workspace = workspace;
        ClaudeInput = claudeInput;
        Provenance = provenance;
        SemanticSelection = semanticSelection;
        _terminalSupport = terminalsupport;
        this.diff = diff;
        this.editors = editors;
        this.panes = panes;
        this.room = room;
        this.window = window;
    }

    private List<TerminalTab> _terminalTabs => _tabs.Terminals;
    private EditorTab? _activeEditorTab => _tabs.ActiveEditor;
    private TerminalTab? _activeTerminalTab => _tabs.ActiveTerminal;
    private void SaveActiveWorkspaceSnapshot(bool immediate = false) => room.Save(immediate);
    private Task OpenPathInEditorAsync(string path, int line, int column, bool alignTop = false) => editors.OpenAtAsync(path, line, column, alignTop);
    private void EnsurePaneVisibleOrSwapTopLeft(PaneKind kind) => panes.EnsureVisible(kind);
    private void FocusPane(PaneKind kind) => panes.Focus(kind);
    private void SetPaneVisible(PaneKind kind, bool visible) { if (visible) panes.Show(kind); else panes.Hide(kind); }
    private void ShowDiff(DiffOpenTarget target, bool takeFocus = true) => diff.Show(target, takeFocus);

    public void AddEditorSelectionSendItems(ContextMenu menu, VimEditorControl? control, EditorContextMenuBuildingEventArgs e)
        => SelectionActionMenuBuilder.AddSelectionMenuItems(
            menu, e.SelectedText, e.HasSelection,
            SelectionActionMenuBuilder.BuildEditorSendMenuItem(
                _workspace, e.SelectedText, e.HasSelection, workingDirectory: null,
                currentDocumentPath: control?.FilePath,
                openLocation: location => _ = SendLocationToEditorAsync(location)),
            SelectionActionMenuBuilder.BuildDiffSendMenu(CompareEntries(
                control, SelectionActionPresentation.SelectionSourceLabel(control?.FilePath),
                e.SelectedText, e.HasSelection)),
            text => _ = SearchSelectionInBrowserAsync(text, EditorSearchOrigin(control, text)),
            leadingItems: ClaudeInput.BuildEditorMenuItem(control) is { } claude ? [claude] : null,
            trailingItems: BuildViewerSendMenuItem(e.SelectedText, e.HasSelection, control?.FilePath) is { } viewer ? [viewer] : null);

    /// <summary>「ペインへ送る ▸ Viewer（名前）」：選んだ文字が、いまあるファイルかフォルダーのパスのときだけ（§44.2）。
    /// 相対パスはそのファイルのあるフォルダー、次にワークスペースから探す。</summary>
    internal MenuItem? BuildViewerSendMenuItem(string selectedText, bool hasSelection, string? currentDocumentPath) {
        if (!hasSelection || string.IsNullOrWhiteSpace(selectedText) || selectedText.Length > 400 || selectedText.Contains('\n'))
            return null;
        var text = selectedText.Trim().Trim('"', '\'', '`');
        string? path = ViewerTargets.Normalize(text);
        if (path is null) {
            var bases = new List<string>();
            if (Path.GetDirectoryName(currentDocumentPath ?? "") is { Length: > 0 } folder)
                bases.Add(folder);
            bases.AddRange(_workspace.Folders);
            path = bases.Select(b => ViewerTargets.Normalize(Path.Combine(b, text)))
                .FirstOrDefault(p => p is not null && (File.Exists(p) || Directory.Exists(p)));
        }
        if (path is null || !(File.Exists(path) || Directory.Exists(path)))
            return null;
        var item = new MenuItem { Header = $"Viewer（{ViewerTargets.NameOf(path)}）", ToolTip = path };
        item.Click += (_, _) => view.OpenPathInViewer(path);
        return item;
    }

    /// <summary>1つの束を足す。中身が1つでも入ったときだけ、束の<b>前</b>に区切り線を1本入れる。
    /// 寄稿側が自分で区切り線を足さなくなるので、「区切り線だけが並ぶ」「末尾が区切り線で終わる」が
    /// 構造的に起きない。</summary>
    internal static void AddMenuGroup(ContextMenu menu, Action<ContextMenu> build)
        => SelectionActionMenuBuilder.AddMenuGroup(menu, build);
    /// <summary>右クリック位置（＝キャレット位置。エディタは右クリックでキャレットを移す）にリンクがあれば
    /// 「別ウィンドウで開く」を足す。URL はブラウザの、ファイルはエディタの切り離しウィンドウで開く
    /// ——素材を別の面へ渡す既存の動線（切り離し）に、本文中のリンクからも入れるようにする。</summary>
    /// <summary>「この場所へのリンクをコピー」（§24.59）。ディスク上のファイルだけ（無題・ライブラリの定義は外から開けない）。</summary>
    public void AddCopyLocationLinkMenuItem(ContextMenu menu, VimEditorControl? control) {
        if (control?.FilePath is not { Length: > 0 } path || MetadataSourceFiles.IsMetadataAsSource(path))
            return;
        var item = new MenuItem { Header = "この場所へのリンクをコピー（Markdown / HTML）" };
        item.Click += (_, _) => CopyLocationLink(control);
        menu.Items.Add(item);
    }

    /// <summary>キャレットの行を指す <c>loomo://</c> のリンクを写す（パレット <c>editor.copyLocationLink</c> と共通）。</summary>
    public void CopyLocationLink(VimEditorControl? control = null) {
        control ??= _activeEditorTab?.Control;
        if (control?.FilePath is not { Length: > 0 } path || MetadataSourceFiles.IsMetadataAsSource(path)) {
            ToastService.Info("ディスク上のファイルを開いているときに使えます");
            return;
        }
        var registered = LoomoLinkClipboard.Copy(_workspace, path, control.Caret.Line + 1, control.Caret.Column + 1);
        ToastService.Info(registered
            ? "この場所へのリンクをコピーしました"
            : "リンクをコピーしました（loomo:// を Windows に登録できなかったので、踏んでも開きません）");
    }

    public void AddOpenLinkInWindowMenuItem(ContextMenu menu, VimEditorControl? control) {
        if (control is null)
            return;
        var target = SelectionActionTargetResolver.OpenLinkAtCaret(
            _workspace, control.Text, control.Caret.Line, control.Caret.Column, control.FilePath);
        if (SelectionActionMenuBuilder.BuildDetachedWindowLinkMenuItem(
                target, () => view.OpenLinkInDetachedWindow(target)) is { } item)
            menu.Items.Add(item);
    }
    /// <summary>「別ウィンドウで開く」項目の見出し。括弧に宛先（ファイル名／ホスト名）を出して、
    /// どこが開くのかをメニューの時点で見せる。開けない宛先（未解決・フォルダー・mailto: 等）なら null。</summary>
    public static string? DescribeOpenLinkInWindow(LinkOpenTarget target)
        => SelectionActionPresentation.DetachedWindowLinkHeader(target);
    public void AddMarkdownTableMenuItem(ContextMenu menu, VimEditorControl? control) {
        if (control?.FilePath is not { Length: > 0 } path)
            return;
        if (SelectionActionMenuBuilder.BuildMarkdownTableMenuItem(
                path, control.Text, control.Caret.Line,
                () => EditMarkdownTable(control), () => InsertMarkdownTable(control)) is { } item)
            menu.Items.Add(item);
    }
    public void AddMarkdownPathRefactorMenuItem(ContextMenu menu, VimEditorControl? control) {
        if (control?.FilePath is not { Length: > 0 } documentPath)
            return;
        if (SelectionActionMenuBuilder.BuildMarkdownPathRefactorMenuItem(
                _workspace, control.Text, control.Caret.Line, control.Caret.Column, documentPath,
                target => RefactorMarkdownLocalPath(
                    control, documentPath, target.LinkText, target.SourcePath, target.IsDirectory)) is { } item)
            menu.Items.Add(item);
    }

    private void RefactorMarkdownLocalPath(
        VimEditorControl control, string documentPath, string currentDestination,
        string sourcePath, bool isDirectory) {
        var destination = Dialogs.Prompt(
            window.Window,
            "Markdown リンク先の移動",
            "この Markdown ファイルからの相対パスを入力してください。\n実体を移動し、同じ実体を指すリンクをすべて更新します。",
            currentDestination);
        if (destination is null)
            return;

        try {
            var result = MarkdownLocalLinkMoveCoordinator.Move(
                _workspace, documentPath, destination, sourcePath, isDirectory, control.Text,
                updatedText => {
                    control.SetText(updatedText);
                    control.Save(documentPath);
                },
                (from, to, directory) => _vm.FolderTree.NotifyEntryMoved(from, to, directory));
            if (!result.Moved) {
                ToastService.Info("移動先が現在のリンク先と同じです。");
                return;
            }
            ToastService.Success($"リンク先を {result.Destination} へ移動し、参照を更新しました。");
        } catch (Exception ex) {
            ToastService.Error($"リンク先を変更できませんでした: {ex.Message}");
        }
    }

    private void EditMarkdownTable(VimEditorControl control) {
        if (!MarkdownTableDocumentEditor.TryFindAtCaret(
                control.Text, control.Caret.Line, out var region))
            return;
        var edited = view.EditMarkdownTable(region);
        if (edited is null)
            return;   // キャンセル
        control.SetText(MarkdownTableDocumentEditor.ReplaceTable(control.Text, region, edited));
    }
    private void InsertMarkdownTable(VimEditorControl control) {
        var edited = view.InsertMarkdownTable();
        if (edited is null)
            return;   // キャンセル
        var updatedText = MarkdownTableDocumentEditor.InsertTable(
            control.Text, control.Caret.Line, edited);
        if (updatedText is null)
            return;   // 何も入力せずに閉じた
        control.SetText(updatedText);
    }
    public void AddGitMenuItems(ContextMenu menu, VimEditorControl? control) {
        if (control?.FilePath is not { Length: > 0 } path || !_vm.FolderTree.IsGitRepository)
            return;
        var git = SelectionActionMenuBuilder.BuildGitMenuItem(
            () => _ = ShowGitHistoryAsync(path), () => control.ExecuteCommand("Gblame"),
            LineHistoryMenuEntry(control, path));
        // パッチのファイルなら、そのまま作業ツリーへ当てる口（§24.38.1）。保存してある内容を当てる。
        if (Path.GetExtension(path) is var ext
            && (ext.Equals(".patch", StringComparison.OrdinalIgnoreCase) || ext.Equals(".diff", StringComparison.OrdinalIgnoreCase))) {
            var apply = new MenuItem { Header = "このパッチを作業ツリーへ当てる", IsEnabled = !control.IsModified,
                ToolTip = control.IsModified ? "保存してから当ててください（保存してある内容を当てます）" : null };
            apply.Click += (_, _) => _ = _vm.GitPanel.ApplyPatchFileAsync(path);
            git.Items.Add(apply);
        }
        menu.Items.Add(git);
    }
    /// <summary>「選んだ行の履歴」（§24.38）の見出しと動作。行番号は保存してある版のものとして git に渡すので、
    /// 未保存の編集があるときは出さない（編集で行がずれていれば、別の行の履歴を見せてしまう）。</summary>
    private (string Label, Action Show)? LineHistoryMenuEntry(VimEditorControl control, string path) {
        if (control.IsModified)
            return null;
        var (start0, end0) = control.HasSelection && control.SelectionAsLspRange() is { } selection
            ? ClaudeCodeReference.LinesOfSelection(selection.Start.Line, selection.End.Line, selection.End.Character)
            : (control.Caret.Line, control.Caret.Line);
        var label = start0 == end0 ? $"この行（{start0 + 1}）の履歴を表示" : $"選んだ行（{start0 + 1}〜{end0 + 1}）の履歴を表示";
        return (label, () => _ = ShowGitHistoryAsync(path, lineRange: (start0 + 1, end0 + 1)));
    }
    public void AddBlameCommitMenuItems(ContextMenu menu, VimEditorControl control, Editor.Controls.Git.EditorBlameLine blame) {
        if (sk0ya.Loomo.Services.ClaudeBlame.IsClaude(blame)) {
            Provenance.AddBlameMenuItems(menu, control, blame);
            return;
        }
        SelectionActionMenuBuilder.AddBlameCommitMenuItems(
            menu, blame.CommitHash, () => ShowBlameCommitDiff(control, blame), () => {
            if (control.FilePath is { Length: > 0 } p)
                _ = ShowGitHistoryAsync(p, blame.CommitHash);
        },
        // :Gblame はトグル。このメニューは blame カラム上でしか出ないので、実行すれば必ず閉じる側に倒れる。
        () => control.ExecuteCommand("Gblame"),
        CopyBlameCommitLinkAction(control.FilePath, blame.CommitHash),
        // 最近コミットした行で、書いた頼みごとが分かっているもの（§43.6 A2a）。コミットの項目はそのまま、後ろに足す。
        Provenance.Index.ForCommitLine(control.FilePath, blame.CommitHash, blame.OriginalLine) is { } write
            ? more => {
                more.Items.Add(new Separator());
                Provenance.AddRequestMenuItems(more, write, withShow: true);
            }
            : null);
    }
    /// <summary>blame の行のコミットへのリンクを写す動作（§24.74）。リポジトリはファイルから上へ .git を探して決める
    /// （Git ペインが対象にしているリポジトリとは限らない）。未コミットの行・リポジトリの外では出さない。</summary>
    private Action? CopyBlameCommitLinkAction(string? filePath, string? commitHash) {
        if (filePath is not { Length: > 0 } || commitHash is null || !LoomoLink.IsCommitHash(commitHash) || commitHash.All(c => c == '0'))
            return null;
        for (var dir = Path.GetDirectoryName(filePath); dir is not null; dir = Path.GetDirectoryName(dir)) {
            var dotGit = Path.Combine(dir, ".git");
            if (!Directory.Exists(dotGit) && !File.Exists(dotGit))
                continue;
            var repository = dir;
            return () => ToastService.Info(LoomoLinkClipboard.CopyCommit(_workspace, repository, commitHash, null)
                ? "このコミットへのリンクをコピーしました"
                : "リンクをコピーしました（loomo:// を Windows に登録できなかったので、踏んでも開きません）");
        }
        return null;
    }
    public void ShowBlameCommitDiff(VimEditorControl control, Editor.Controls.Git.EditorBlameLine blame) {
        if (sk0ya.Loomo.Services.ClaudeBlame.IsClaude(blame)) {
            Provenance.ShowBlameRequest(blame);
            return;
        }
        if (blame.CommitHash is not { Length: > 0 } hash) return;
        ShowDiff(new DiffOpenTarget.CommitFile(
            hash, $"コミット {DiffOpenTarget.Short(hash)}", control.FilePath, blame.OriginalLine));
    }
    public async Task ShowGitHistoryAsync(string fullPath, string? commitHash = null, (int Start, int End)? lineRange = null) {
        await _vm.GitSession.ShowPathHistoryAsync(Path.GetFullPath(fullPath), commitHash, lineRange);
        EnsurePaneVisibleOrSwapTopLeft(PaneKind.Git);
        FocusPane(PaneKind.Git);
    }
    /// <summary>デバッグ操作は「デバッグ」サブメニュー1つに畳む（停止中は4項目まで増えるため）。
    /// <b>デバッガの管轄拡張子のファイルにだけ</b>出す——以前は拡張子を問わず出していたので、
    /// .md や .json を右クリックしても「ブレークポイントの条件を編集…」が並んでいた。</summary>
    public void AddDebugMenuItems(ContextMenu menu, VimEditorControl? control) {
        if (control?.FilePath is not { Length: > 0 } path || !DebugSourcePolicy.IsDebuggableSource(path)) return;
        var manager = view.DebugManagerFor(path);
        var line0 = control.Caret.Line;
        menu.Items.Add(SelectionActionMenuBuilder.BuildDebugMenuItem(
            manager, path, line0, () => EditBreakpointCondition(path, line0)));
    }
    private void EditBreakpointCondition(string path, int line0) {
        var bps = view.DebugManagerFor(path).Breakpoints;
        var current = bps.FindBreakpoint(path, line0)?.Condition ?? "";
        var input = Dialogs.Prompt(window.Window, "ブレークポイントの条件", "条件式（真のとき停止。例: i > 5）。空にすると条件を解除します。", current, allowEmpty: true);
        if (input is null) return;  // キャンセル
        bps.EnsureBreakpoint(path, line0).Condition = input.Trim();
    }
    public void AddTerminalSelectionMenuItems(object? sender, TerminalContextMenuBuildingEventArgs e)
        => AddMenuGroup(e.Menu, menu => SelectionActionMenuBuilder.AddSelectionMenuItems(
            menu, e.SelectedText, e.HasSelection,
            SelectionActionMenuBuilder.BuildEditorSendMenuItem(
                _workspace, e.SelectedText, e.HasSelection,
                (sender as TerminalTabView)?.WorkingDirectory, currentDocumentPath: null,
                openLocation: location => _ = SendLocationToEditorAsync(location)),
            SelectionActionMenuBuilder.BuildDiffSendMenu(
                CompareEntries(control: null, "ターミナルの選択", e.SelectedText, e.HasSelection)),
            text => _ = SearchSelectionInBrowserAsync(text,
                _terminalTabs.FirstOrDefault(t => ReferenceEquals(t.View, sender)) is { } tab
                    ? new BrowserSearchOrigin.Terminal(text, tab.Id) : null),
            leadingItems: ClaudeInput.BuildTerminalMenuItem(e.SelectedText, e.HasSelection, _terminalSupport.ReportNotice) is { } claude ? [claude] : null,
            trailingItems: BuildViewerSendMenuItem(e.SelectedText, e.HasSelection,
                (sender as TerminalTabView)?.WorkingDirectory is { Length: > 0 } cwd ? Path.Combine(cwd, "_") : null) is { } viewer ? [viewer] : null));
    private async Task SendLocationToEditorAsync(SourceLocation location) {
        await OpenPathInEditorAsync(location.Path, location.Line, location.Column);
        FocusPane(PaneKind.Editor);
    }
    /// <summary>この右クリックで Diff へ送れる相手を並べる（選択範囲／ファイル全体／保存済みの内容）。</summary>
    private IReadOnlyList<SelectionCompareMenuEntry> CompareEntries(
        VimEditorControl? control, string sourceLabel, string selectedText, bool hasSelection) {
        var path = control?.FilePath ?? "";
        var presentations = SelectionActionPresentation.CompareEntries(
            sourceLabel, selectedText, hasSelection, control is not null, path, control?.IsModified == true);
        return presentations.Select(presentation => new SelectionCompareMenuEntry(
            presentation.Label,
            presentation.ToolTip,
            () => RunCompareEntry(presentation, control, path, selectedText))).ToList();
    }
    private void RunCompareEntry(
        SelectionComparePresentation presentation, VimEditorControl? control, string path, string selectedText) {
        ShowDiffResolution(DiffComparisonSourceResolver.FromSelection(
            presentation, selectedText, control, path, ClipboardText.TryGet));
    }
    /// <summary>エクスプローラーからの比較要求：ファイル同士、またはファイルとクリップボードを Diff ペインへ。
    /// 2ファイルのときは右（新側）を比較の出どころにして、行から飛ぶ先を「新しい方」に揃える。</summary>
    public void CompareFilesInDiff(FileCompareRequest request) {
        if (request.RightPath is { } right && Directory.Exists(request.LeftPath) && Directory.Exists(right)) {
            _ = CompareFoldersInDiffAsync(request.LeftPath, right);
            return;
        }
        ShowDiffResolution(DiffComparisonSourceResolver.FromFiles(
            request.LeftPath, request.RightPath, ClipboardText.TryGet));
    }
    /// <summary>フォルダー同士の比較（§24.5.3）。読むのは裏で、結果は違うファイルを1件ずつ比較のストックへ積む。</summary>
    private async Task CompareFoldersInDiffAsync(string left, string right) {
        FolderComparisonResult result;
        try {
            result = await Task.Run(() => FolderComparison.Build(left, right));
        } catch (Exception ex) {
            ToastService.Error($"フォルダーを比較できませんでした: {ex.Message}");
            return;
        }
        var summary = FolderComparison.Summarize(result);
        if (result.TooManyFiles) {
            ToastService.Warning(summary);
            return;
        }
        if (result.Comparisons.Count == 0) {
            ToastService.Info(result.Skipped.Count == 0 && !result.Truncated && result.Moved.Count == 0
                ? $"2つのフォルダーの中身は同じです（{result.Identical} 件）。" : summary);
            return;
        }
        ShowDiff(new DiffOpenTarget.ComparisonSet(result.Comparisons, Path.GetFileName(left), Path.GetFileName(right)));
        ToastService.Info(summary);
    }
    private void ShowDiffResolution(DiffComparisonResolution resolution) {
        if (resolution.ErrorMessage is { } error) {
            ToastService.Error(error);
            return;
        }
        if (resolution.Comparison is { } comparison)
            CompareInDiff(comparison);
    }
    /// <summary>比較を差分の行き先へ渡す（「〜へ送る」の共通の締め）。ペインが出ていればペインへ、
    /// 隠れていれば別ウィンドウへ——判断は <see cref="ShowDiff"/> ひとつが持つ。</summary>
    private void CompareInDiff(DiffComparison comparison)
        => ShowDiff(new DiffOpenTarget.Comparison(comparison));
    public void AddRunScriptMenuItem(ContextMenu menu, VimEditorControl? control) {
        if (control?.FilePath is not { Length: > 0 } path || !SelectionActionPolicy.IsRunnableScript(path))
            return;
        menu.Items.Add(SelectionActionMenuBuilder.BuildRunScriptMenuItem(
            path, _activeTerminalTab is not null, () => RunScriptInTerminal(control, path)));
    }
    private void RunScriptInTerminal(VimEditorControl control, string path) {
        if (control.IsModified) {
            try {
                control.Save(path);
            } catch (Exception ex) {
                ToastService.Error($"保存に失敗したため実行を中止しました: {ex.Message}");
                return;
            }
        }
        if (_activeTerminalTab?.View is not { } view)
            return;
        SetPaneVisible(PaneKind.Terminal, true);
        _ = view.RunCommandAsync($"& {FileDragDrop.PowerShellQuote(path)}", CancellationToken.None);
        FocusPane(PaneKind.Terminal);
    }
    /// <summary>選んだ語を内蔵ブラウザで調べる。できたタブに<b>調べ始めた場所</b>を付ける（§41.12）——ブラウザサポートが
    /// 「戻る」と、ページのコードを「そこへ貼る」を出す。</summary>
    private async Task SearchSelectionInBrowserAsync(string selectedText, BrowserSearchOrigin? origin) {
        if (SelectionActionPresentation.BrowserSearchTarget(selectedText) is not { } target)
            return;
        EnsurePaneVisibleOrSwapTopLeft(PaneKind.Browser);
        var tab = BrowserRoom.CreateBrowserTab(target.Url, requestedTitle: target.Title);
        tab.SearchOrigin = origin;
        await BrowserRoom.EnsureBrowserRealizedAsync(tab);
        SaveActiveWorkspaceSnapshot();
        BrowserSupport.RequestBrowserSupportRefresh(force: true);
    }

    /// <summary>エディタの選んだ所を出所にする。戻れるのはディスク上のファイルだけ（無題・ライブラリの定義は外す）。</summary>
    private static BrowserSearchOrigin? EditorSearchOrigin(VimEditorControl? control, string query) {
        if (control?.FilePath is not { Length: > 0 } path || MetadataSourceFiles.IsMetadataAsSource(path))
            return null;
        if (control.HasSelection && control.SelectionAsLspRange() is { } selection) {
            var (start0, end0) = ClaudeCodeReference.LinesOfSelection(selection.Start.Line, selection.End.Line, selection.End.Character);
            return new BrowserSearchOrigin.Editor(query, path, start0, start0 == selection.Start.Line ? selection.Start.Character : 0, end0);
        }
        return new BrowserSearchOrigin.Editor(query, path, control.Caret.Line, control.Caret.Column, control.Caret.Line);
    }
}
