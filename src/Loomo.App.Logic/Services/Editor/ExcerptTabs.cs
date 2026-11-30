using System.IO;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.Services;

namespace sk0ya.Loomo.App.Services;

/// <summary>
/// 抜粋タブ（§35）。複数のファイルの抜き出しを1つの編集できるタブに並べ、元ファイルへ書き戻す。開く・実体化・保存・閉じる・右クリック。
/// </summary>
internal sealed partial class ExcerptTabs
{
    private readonly RoomTabs _tabs;
    private readonly ShellViewModel _vm;
    private readonly IWorkspaceService _workspace;
    private readonly EditorDocumentEvents _editorDocumentEvents;
    private readonly IRoomEditors editors;
    private readonly IRoomStatus status;
    private readonly IRoomWindow window;

    private readonly IDiffWorkingDocuments DiffWorkingDocuments;
    private readonly EditorService _editor;
    private readonly Action<EditorTab> recordTrail;
    private readonly Func<EditorTab> CreateEditorTab;
    private readonly Func<EditorTab, VimEditorControl> BuildEditorControl;

    /// <param name="diffDocuments">開いている作業中の文書（抜粋の元を、開いていればその本文から読む）。</param>
    /// <param name="recordTrail">抜粋タブを前に出したことを軌跡へ残す。</param>
    /// <param name="createEditorTab">エディタのタブの器を作る（部屋のタブの作り方）。</param>
    /// <param name="buildEditorControl">タブのエディタを作る（部屋のエディタの作り方）。</param>
    public ExcerptTabs(IDiffWorkingDocuments diffDocuments, EditorService editor, Action<EditorTab> recordTrail,
        Func<EditorTab> createEditorTab, Func<EditorTab, VimEditorControl> buildEditorControl, RoomTabs tabs, ShellViewModel vm, IWorkspaceService workspace, EditorDocumentEvents editordocumentevents, IRoomEditors editors, IRoomStatus status, IRoomWindow window)
    {
        DiffWorkingDocuments = diffDocuments;
        _editor = editor;
        this.recordTrail = recordTrail;
        CreateEditorTab = createEditorTab;
        BuildEditorControl = buildEditorControl;
        _tabs = tabs;
        _vm = vm;
        _workspace = workspace;
        _editorDocumentEvents = editordocumentevents;
        this.editors = editors;
        this.status = status;
        this.window = window;
    }

    private System.Windows.Threading.Dispatcher Dispatcher => window.Window.Dispatcher;
    private List<EditorTab> _editorTabs => _tabs.Editors;
    private EditorTab? _activeEditorTab => _tabs.ActiveEditor;
    private Dictionary<Guid, EditorWorkspaceTabs> _editorWorkspaces => _tabs.EditorWorkspaces;
    private Task OpenPathInEditorAsync(string path, int line, int column, bool alignTop = false) => editors.OpenAtAsync(path, line, column, alignTop);
    private void EnsureEditorPaneForOpenedFile(string? path) => editors.EnsurePaneFor(path);
    private void ShowRefactorStatus(string message) => status.Show(message);
    private void ActivateEditorTab(Guid id) { if (_tabs.FindEditor(id) is { } tab) editors.Show(tab); }
    private void CloseEditorTab(Guid id) { if (_tabs.FindEditor(id) is { } tab) editors.Close(tab); }
    private void UpdateEditorTab(EditorTab tab) => editors.Refresh(tab);

    /// <summary>
    /// 抜粋タブ（設計書 §35.3）の入口。参照・grep・診断などの一覧から、該当箇所の前後を1枚のタブに並べて開き、
    /// その場で編集できるようにする。編集は元ファイルのタブへ即座に入る（ファイルの持ち主はタブのまま）。
    /// 抜粋タブそのものは仮想文書なので、保存は「結び付いた元ファイルを保存」。タブの復元は中身ではなく
    /// 範囲（元ファイル＋行）を残し、開いたときに組み直す。
    /// </summary>
    /// <summary>抜粋タブ1枚と、それが属するワークスペースのタブ集合。ワークスペースごとにタブ集合
    /// （<see cref="_editorTabs"/> の中身）が入れ替わるので、別のワークスペースで開いた同名ファイルを
    /// この抜粋に結び付けないよう、いまのタブ集合に属するものだけを動かす。</summary>
    private sealed record ExcerptEntry(ExcerptTabController Controller, List<EditorTab> Owner);

    private readonly Dictionary<Guid, ExcerptEntry> _excerptTabs = new();

    /// <summary>そのタブが抜粋タブか。</summary>
    public bool IsExcerpt(Guid tabId) => _excerptTabs.ContainsKey(tabId);
    private bool _excerptDocumentEventsHooked;

    /// <summary>いまのワークスペースの抜粋タブ。タブが無くなったもの（ワークスペースごと消えた等で
    /// <see cref="CloseEditorTab"/> を通らなかったもの）はここで片付ける。</summary>
    private List<(Guid Id, ExcerptTabController Controller)> LiveExcerptTabs()
    {
        foreach (var (id, entry) in _excerptTabs.ToList())
            if (!entry.Owner.Any(t => t.Id == id))
                DisposeExcerptTab(id);
        return _excerptTabs
            .Where(pair => ReferenceEquals(pair.Value.Owner, _editorTabs))
            .Select(pair => (pair.Key, pair.Value.Controller))
            .ToList();
    }

    /// <summary>一覧の各行（ファイル＋行）を前後2行ずつの抜粋にまとめ、抜粋タブで開く。
    /// <paramref name="note"/> は開いたときの案内に添える一言（入口ごとの事情。外した件数など）。</summary>
    public void OpenExcerptTab(string title, IReadOnlyList<ExcerptRequest> requests, string? note = null)
    {
        var source = new ExcerptSourceReader(DiffWorkingDocuments);
        var existing = requests
            .Where(r => !string.IsNullOrEmpty(r.Path) && source.TryRead(r.Path) is not null)
            .ToList();
        if (existing.Count == 0)
        {
            ShowRefactorStatus("抜粋にできる箇所がありません（ファイルとして開けるものがありません）。");
            return;
        }
        var spans = ExcerptPlanner.Plan(existing, path => source.Read(path).Count);

        var tab = CreateEditorTab();
        tab.VirtualTitle = title;
        _editorTabs.Add(tab);
        _vm.Tabs.AddEditorTab(tab.Id, title, false, false);
        // 問題一覧（IDE ペイン）など、エディタが見えていない所からも開くので、ファイルを開くときと同じく
        // Editor ペインを出す（出さないと、タブだけ増えて何も起きなかったように見える）。
        EnsureEditorPaneForOpenedFile(null);
        ActivateEditorTab(tab.Id);
        var document = AttachExcerptDocument(tab, tab.Control, spans, source, _editorTabs);
        UpdateEditorTab(tab);
        ShowRefactorStatus(
            $"抜粋 {spans.Count} か所（{document.Paths.Count()} ファイル）を開きました。見出し以外の行は、そのまま元のファイルへ入ります。"
            + (note is null ? "" : " " + note));
    }

    /// <summary>抜粋の文書を組んでエディタへ載せ、元ファイルのタブと結ぶ（新しく開くときと復元のときの共通部分）。</summary>
    private ExcerptDocument AttachExcerptDocument(
        EditorTab tab, VimEditorControl control, IReadOnlyList<ExcerptSpan> spans,
        ExcerptSourceReader source, List<EditorTab> owner)
    {
        HookExcerptDocumentEvents();
        var syntax = ExcerptSyntax(spans.Select(s => s.Path));
        var prefix = ExcerptCommentPrefix(spans.Select(s => s.Path));
        var document = new ExcerptDocument(spans, source.Read,
            path => $"{prefix}── {_workspace.ToDisplayPath(path)}");
        control.OpenVirtualDocument(tab.VirtualTitle ?? "抜粋", document.Text, syntax);
        // 元ファイルを探す・裏で開くのは Diff の右側と同じ入口（DiffWorkingDocuments）に任せる：
        // ワークスペース切替の途中は開かない・パスの正規化・タブが1つも無いときの選択までそちらが持っている。
        _excerptTabs[tab.Id] = new ExcerptEntry(new ExcerptTabController(
            document, control, DiffWorkingDocuments.Find, DiffWorkingDocuments.Open,
            ExcerptSourceReader.ReadFromDisk, ShowRefactorStatus), owner);
        control.CaretMoved += (_, _) => OnExcerptCaretMoved(tab);
        return document;
    }

    /// <summary>抜粋タブのキャレットの下の、元ファイルの位置（本文の行ならその行・桁、見出しならその抜粋の先頭行）。
    /// 抜粋タブでなければ null。</summary>
    public TrailFilePosition? ExcerptSourcePosition(EditorTab tab)
    {
        if (!tab.IsRealized || !_excerptTabs.TryGetValue(tab.Id, out var entry))
            return null;
        var document = entry.Controller.Document;
        var caret = entry.Controller.View.Caret;
        var info = document.Describe(caret.Line);
        if (info.Excerpt < 0 || info.Excerpt >= document.Excerpts.Count)
            return null;
        var excerpt = document.Excerpts[info.Excerpt];
        return info.Kind == ExcerptLineKind.Content
            ? new TrailFilePosition(excerpt.Path, info.SourceLine, caret.Column)
            : new TrailFilePosition(excerpt.Path, excerpt.Source.Start.Line, 0);
    }

    /// <summary>いまこの元ファイルのエディタへ編集を入れている抜粋タブ（無ければ null）。</summary>
    public EditorTab? ExcerptTabForwardingInto(VimEditorControl source)
    {
        foreach (var (id, entry) in _excerptTabs)
            if (entry.Controller.IsForwarding && entry.Controller.Sources.Contains(source))
                return entry.Owner.FirstOrDefault(t => t.Id == id);
        return null;
    }

    /// <summary>抜粋タブの中で別のファイルの抜粋へ移った：そのファイルへ行ったのと同じなので軌跡に点を打つ（§27）。
    /// 同じファイルの中の移動は、普通のタブと同じく離れるときの位置の上書きに任せる。</summary>
    private void OnExcerptCaretMoved(EditorTab tab)
    {
        if (!ReferenceEquals(_activeEditorTab, tab) || ExcerptSourcePosition(tab) is not { } position)
            return;
        if (!string.Equals(position.Path, _vm.Trail.LatestFileTarget, StringComparison.OrdinalIgnoreCase))
            recordTrail(tab);
    }

    /// <summary>復元待ちの抜粋タブ（§35.3）。開いたとき（実体化）に、保存した範囲から抜粋を組み直す。</summary>
    public EditorTab CreatePendingExcerptTab(ExcerptTabSnapshot snapshot) =>
        new(snapshot.Id == Guid.Empty ? Guid.NewGuid() : snapshot.Id) {
            Realizer = RealizeExcerptTab, PendingExcerpt = snapshot,
            VirtualTitle = string.IsNullOrWhiteSpace(snapshot.Title) ? "抜粋" : snapshot.Title,
        };

    private void RealizeExcerptTab(EditorTab tab)
    {
        var snapshot = tab.PendingExcerpt!;
        var control = BuildEditorControl(tab);
        tab.SetControl(control);
        tab.PendingExcerpt = null;
        // 持ち主は「いまのタブ集合」ではなく、このタブが入っている集合。
        var owner = _editorWorkspaces.Values.Select(w => w.Tabs).FirstOrDefault(tabs => tabs.Contains(tab)) ?? _editorTabs;
        var source = new ExcerptSourceReader(DiffWorkingDocuments);
        // 消えた・読めなくなったファイルの抜粋は外す。範囲は ExcerptDocument がファイルの長さに収める
        // （Loomo の外でファイルが縮んだ場合）。
        var spans = snapshot.Spans
            .Where(s => !string.IsNullOrEmpty(s.Path) && source.TryRead(s.Path) is not null)
            .Select(s => new ExcerptSpan(s.Path, s.StartLine, s.EndLine))
            .ToList();
        if (spans.Count == 0)
        {
            control.OpenVirtualDocument(tab.VirtualTitle ?? "抜粋", "（抜粋の元のファイルが見つかりません）", null);
            return;
        }
        AttachExcerptDocument(tab, control, spans, source, owner);
        control.NavigateTo(Math.Max(0, snapshot.CaretLine), Math.Max(0, snapshot.CaretColumn));
        if (snapshot.ScrollRatio is { } ratio && double.IsFinite(ratio))
            control.Dispatcher.BeginInvoke(
                new Action(() => control.ScrollToVerticalRatio(Math.Clamp(ratio, 0, 1))), DispatcherPriority.Loaded);
    }

    /// <summary>抜粋タブを保存形式へ写す（中身は持たず、いまの範囲だけ）。抜粋タブでなければ null。</summary>
    public ExcerptTabSnapshot? CaptureExcerptTab(EditorTab tab, int tabIndex, bool isActive)
    {
        if (tab.PendingExcerpt is { } pending)
        {
            pending.TabIndex = tabIndex;
            pending.IsActive = isActive;
            return pending;
        }
        if (!tab.IsRealized || !_excerptTabs.TryGetValue(tab.Id, out var entry))
            return null;
        var control = entry.Controller.View;
        return new ExcerptTabSnapshot
        {
            Id = tab.Id,
            Title = tab.VirtualTitle,
            TabIndex = tabIndex,
            IsActive = isActive,
            Spans = entry.Controller.Document.CurrentSpans()
                .Select(s => new ExcerptSpanSnapshot { Path = s.Path, StartLine = s.StartLine, EndLine = s.EndLine })
                .ToList(),
            CaretLine = control.Caret.Line,
            CaretColumn = control.Caret.Column,
            ScrollRatio = control.VerticalScrollRatio,
        };
    }

    /// <summary>元ファイルのタブが開かれた・閉じられたことを抜粋タブへ伝える。開いたときの写し直しは
    /// 後で行う——抜粋タブへの書き込みから裏のタブを開いた場合、まだ抜粋タブの差分通知の最中にいるため。</summary>
    private void HookExcerptDocumentEvents()
    {
        if (_excerptDocumentEventsHooked) return;
        _excerptDocumentEventsHooked = true;
        _editorDocumentEvents.Loaded += control => Dispatcher.BeginInvoke(() =>
        {
            foreach (var (_, excerpt) in LiveExcerptTabs())
                excerpt.OnSourceLoaded(control);
        });
        // 閉じたタブの持ち主はワークスペースを問わない（結び付きを外すだけなので全部へ伝える）。
        _editorDocumentEvents.Closed += control =>
        {
            foreach (var entry in _excerptTabs.Values.ToList())
                entry.Controller.OnSourceClosed(control);
        };
        // 元ファイルのタブ側で保存した：結び付いた元ファイルが全て保存済みになった抜粋タブは保存済みに揃える。
        _editorDocumentEvents.Saved += control =>
        {
            foreach (var (id, excerpt) in LiveExcerptTabs())
                if (excerpt.Sources.Contains(control))
                    SyncExcerptSavedState(id, excerpt);
        };
    }

    /// <summary>抜粋タブの未保存の印を、結び付いた元ファイルの状態に揃える（抜粋タブ自身は保存するものを持たない）。</summary>
    private void SyncExcerptSavedState(Guid id, ExcerptTabController excerpt)
    {
        if (excerpt.Sources.Any(c => c.IsModified)) return;
        excerpt.View.MarkSaved();
        if (_editorTabs.FirstOrDefault(t => t.Id == id) is { } tab)
            UpdateEditorTab(tab);
    }

    /// <summary>そのエディタを持つタブの表示（未保存の印）を更新する。裏のタブは保存しても印が残るため。</summary>
    private void UpdateEditorTabFor(VimEditorControl control)
    {
        if (_editorTabs.FirstOrDefault(t => t.IsRealized && ReferenceEquals(t.Control, control)) is { } tab)
            UpdateEditorTab(tab);
    }

    /// <summary>抜粋タブを閉じる前の後始末（<see cref="CloseEditorTab"/> から）。</summary>
    public void DisposeExcerptTab(Guid id)
    {
        if (_excerptTabs.Remove(id, out var entry))
            entry.Controller.Dispose();
    }

    /// <summary>抜粋タブでの Ctrl+S：結び付いた元ファイルのうち、未保存のものを保存する。</summary>
    public async Task<bool> TrySaveExcerptTabAsync(EditorTab tab)
    {
        if (!_excerptTabs.TryGetValue(tab.Id, out var entry)) return false;
        var excerpt = entry.Controller;
        var modified = excerpt.Sources.Where(c => c.IsModified && c.FilePath is { Length: > 0 }).ToList();
        foreach (var control in modified)
        {
            await _editor.SaveFileAsync(control);
            UpdateEditorTabFor(control);
        }
        SyncExcerptSavedState(tab.Id, excerpt);
        ShowRefactorStatus(modified.Count == 0
            ? "抜粋の元のファイルに未保存の変更はありません。"
            : $"抜粋の元のファイル {modified.Count} 件を保存しました。");
        return true;
    }

    /// <summary>右クリック：抜粋タブなら「元のファイルのこの行を開く」。</summary>
    public void AddExcerptMenuItems(ContextMenu menu, VimEditorControl? control)
    {
        if (control is null) return;
        var tab = _editorTabs.FirstOrDefault(t => t.IsRealized && ReferenceEquals(t.Control, control));
        if (tab is null || ExcerptSourcePosition(tab) is not { } target) return;
        var item = new MenuItem { Header = "元のファイルのこの行を開く" };
        item.Click += (_, _) => _ = OpenPathInEditorAsync(target.Path, target.Line + 1, target.Column + 1);
        menu.Items.Add(item);
    }

    /// <summary>全部が同じ言語ならその色付けを使う。混ざっていれば色付けしない（見出しが別言語の構文で崩れるより良い）。</summary>
    private static string? ExcerptSyntax(IEnumerable<string> paths)
    {
        var languages = paths.Select(DiffEditorLanguage.For).Distinct().ToList();
        return languages.Count == 1 ? languages[0] : null;
    }

    /// <summary>見出し行をその言語のコメントに見せる接頭辞（色付けでコメントとして沈むように）。</summary>
    private static string ExcerptCommentPrefix(IEnumerable<string> paths)
    {
        var extensions = paths.Select(p => Path.GetExtension(p).ToLowerInvariant()).Distinct().ToList();
        if (extensions.Count != 1) return "";
        return extensions[0] switch
        {
            ".cs" or ".ts" or ".tsx" or ".js" or ".jsx" or ".mjs" or ".cjs" or ".java" or ".go" or ".rs" or
            ".c" or ".h" or ".cpp" or ".hpp" or ".cc" or ".kt" or ".swift" or ".dart" or ".scala" or ".fs" => "// ",
            ".py" or ".ps1" or ".psm1" or ".sh" or ".bash" or ".rb" or ".yml" or ".yaml" or ".toml" or ".r" => "# ",
            ".sql" or ".lua" => "-- ",
            _ => "",
        };
    }
}
