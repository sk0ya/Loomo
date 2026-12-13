using System.IO;
using System.Windows.Threading;
using sk0ya.Loomo.Core.Settings;
using sk0ya.Loomo.Services.ClaudeCode;

namespace sk0ya.Loomo.App.Services;

/// <summary>
/// Claude Code の IDE 連携（§38）。Loomo を VS Code 拡張と同じ口で Claude Code に見せる。
/// <list type="bullet">
/// <item>Loomo のターミナルには <see cref="TerminalEnvironment"/>（<c>CLAUDE_CODE_SSE_PORT</c> など）を渡し、そこで起動した claude が自分から繋いでくる。</item>
/// <item>アクティブなエディタの選択（無ければキャレット）を <c>selection_changed</c> で送る——Claude は
///   「いま人間がどこを見ているか」を頼まれなくても知っている。</item>
/// <item><c>getDiagnostics</c> には問題一覧の全件（表示の絞り込みを通さない）で答える。</item>
/// <item>編集の提案（<c>openDiff</c>）は Diff で見せ、ターミナルペイン上端のバーで受け入れ／却下する。</item>
/// </list>
/// サーバーは別スレッドで動くので、ホストの答えはどれも Dispatcher を通す。タブには部屋の窓口（<see cref="IRoomEditors"/>）からだけ触れる。
/// </summary>
internal sealed class ClaudeIdeIntegration : IDisposable
{
    private static readonly IReadOnlyDictionary<string, string> NoEnvironment = new Dictionary<string, string>();

    private readonly ShellViewModel _vm;
    private readonly LoomoSettings _settings;
    private readonly IWorkspaceService _workspace;
    private readonly IRoomEditors _editors;
    private readonly IRoomDiff _diff;
    private readonly Dispatcher _dispatcher;
    private ClaudeIdeServer? _server;
    private IReadOnlyList<string> _folders = [];
    private DispatcherTimer? _selectionTimer;
    private VimEditorControl? _selectionSource;
    private ClaudeIdeSelection? _lastSelection;

    public ClaudeIdeIntegration(ShellViewModel vm, LoomoSettings settings, IWorkspaceService workspace,
        IRoomEditors editors, IRoomDiff diff, Dispatcher dispatcher)
    {
        _vm = vm;
        _settings = settings;
        _workspace = workspace;
        _editors = editors;
        _diff = diff;
        _dispatcher = dispatcher;
    }

    /// <summary>ターミナルのシェルへ渡す環境変数（サーバーが動いていなければ空）。</summary>
    public IReadOnlyDictionary<string, string> TerminalEnvironment => _server?.TerminalEnvironment ?? NoEnvironment;

    public void Start()
    {
        _vm.ClaudeProposal.ShowDiffRequested += ShowProposalDiff;
        _vm.ClaudeProposal.Accepted += path =>
        {
            // 書くのは Claude（受け入れの返事を受けてから）。少し待ってから開いているタブを読み直す。
            var timer = new DispatcherTimer(DispatcherPriority.Normal, _dispatcher) { Interval = TimeSpan.FromSeconds(1) };
            timer.Tick += async (_, _) =>
            {
                timer.Stop();
                await _editors.ReloadFromDiskAsync([path]);
            };
            timer.Start();
        };
        if (!_settings.ClaudeCodeIdeIntegration)
            return;
        _folders = _workspace.Folders.ToArray();
        _workspace.FoldersChanged += OnFoldersChanged;
        try
        {
            _server = new ClaudeIdeServer(new Host(this), () => _folders);
            _server.ConnectionsChanged += OnConnectionsChanged;
            _server.Start();
            _vm.Tabs.PropertyChanged += OnTabsPropertyChanged;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.WriteLine($"Claude Code の IDE 連携を開始できませんでした: {ex.Message}");
            _server?.Dispose();
            _server = null;
        }
    }

    private void OnFoldersChanged(object? sender, EventArgs e)
    {
        _folders = _workspace.Folders.ToArray();
        _server?.UpdateWorkspaceFolders();
    }

    /// <summary>lock ファイルを消す（残すと claude が死んだポートへ繋ぎに来る）。</summary>
    public void Dispose()
    {
        _workspace.FoldersChanged -= OnFoldersChanged;
        _vm.Tabs.PropertyChanged -= OnTabsPropertyChanged;
        if (_server is not null)
            _server.ConnectionsChanged -= OnConnectionsChanged;
        _selectionTimer?.Stop();
        _server?.Dispose();
        _server = null;
    }

    // ── 選択の通知 ───────────────────────────────────────────────

    /// <summary>エディタの選択とキャレットの動きを Claude Code へ知らせるようにする（エディタを作るたびに呼ぶ）。</summary>
    public void WireEditor(VimEditorControl control)
    {
        control.SelectionChanged += (_, _) => ScheduleSelection(control);
        control.CaretMoved += (_, _) => ScheduleSelection(control);
    }

    /// <summary>選択はキー入力ごとに動くので、落ち着いてから（200ms）1回だけ送る。誰も繋いでいなければ何もしない
    /// ——エディタの打鍵の経路に余計な仕事を足さない（§31.15）。</summary>
    private void ScheduleSelection(VimEditorControl? control)
    {
        if (_server is not { ConnectionCount: > 0 })
            return;
        _selectionSource = control;
        if (_selectionTimer is null)
        {
            _selectionTimer = new DispatcherTimer(DispatcherPriority.Normal, _dispatcher) { Interval = TimeSpan.FromMilliseconds(200) };
            _selectionTimer.Tick += (_, _) =>
            {
                _selectionTimer.Stop();
                PublishSelection();
            };
        }
        _selectionTimer.Stop();
        _selectionTimer.Start();
    }

    private void PublishSelection()
    {
        var active = _editors.ActiveTab is { IsRealized: true } tab ? tab.Control : null;
        if (_server is not { } server || (_selectionSource ?? active) is not { } control
            || !ReferenceEquals(active, control)
            || SelectionOf(control) is not { } selection
            || selection == _lastSelection)
            return;
        _lastSelection = selection;
        server.PublishSelection(selection);
    }

    /// <summary>前面のエディタのタブが替わったら、キャレットが動かなくてもいまの場所を送る
    /// （送るのが選択とキャレットの動きだけだと、タブを替えただけでは Claude の文脈が前のファイルのままになる）。</summary>
    private void OnTabsPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(TabsViewModel.ActiveEditorTab))
            ScheduleSelection(null);
    }

    /// <summary>claude が繋いできたら、いまの場所を一度送る。誰も繋いでいない間は選択を覚えないので、
    /// これが無いと繋いだ直後の Claude は人が何を開いているかを知らない。呼ばれるのはサーバーのスレッド。</summary>
    private void OnConnectionsChanged(object? sender, EventArgs e)
    {
        if (_server is not { ConnectionCount: > 0 })
            return;
        _ = _dispatcher.InvokeAsync(() =>
        {
            _lastSelection = null;
            ScheduleSelection(null);
        });
    }

    private static ClaudeIdeSelection? SelectionOf(VimEditorControl control)
    {
        if (control.FilePath is not { Length: > 0 } path)
            return null;
        if (control.HasSelection && control.SelectionAsLspRange() is { } range)
            return new ClaudeIdeSelection(path, control.SelectedText,
                range.Start.Line, range.Start.Character, range.End.Line, range.End.Character);
        var caret = control.Caret;
        return new ClaudeIdeSelection(path, "", caret.Line, caret.Column, caret.Line, caret.Column);
    }

    // ── 編集の提案 ───────────────────────────────────────────────

    private void ShowProposalDiff(string path, string contents)
    {
        var name = Path.GetFileName(path);
        var current = _editors.FindTab(path) is { IsRealized: true } tab
            ? tab.Control.Text
            : File.Exists(path) ? ReadTextOrEmpty(path) : "";
        _diff.Show(new DiffOpenTarget.Comparison(new DiffComparison(
            $"いま: {name}", current, $"Claude の提案: {name}", contents, path)));
    }

    private static string ReadTextOrEmpty(string path)
    {
        try { return File.ReadAllText(path); }
        catch (IOException) { return ""; }
        catch (UnauthorizedAccessException) { return ""; }
    }

    /// <summary>Claude Code からの問い合わせに答える。呼ばれるのはサーバーのスレッドなので、すべて UI へ渡す。</summary>
    private sealed class Host(ClaudeIdeIntegration owner) : IClaudeIdeHost
    {
        private IRoomEditors Editors => owner._editors;
        private Task<T> OnUi<T>(Func<T> read) => owner._dispatcher.InvokeAsync(read).Task;
        private Task<T> OnUi<T>(Func<Task<T>> run) => owner._dispatcher.InvokeAsync(run).Task.Unwrap();

        public Task<ClaudeIdeSelection?> GetCurrentSelectionAsync() => OnUi(() =>
            Editors.ActiveTab is { IsRealized: true } tab ? SelectionOf(tab.Control) : null);

        public Task<IReadOnlyList<ClaudeIdeEditor>> GetOpenEditorsAsync() => OnUi<IReadOnlyList<ClaudeIdeEditor>>(() =>
            Editors.Tabs
                .Where(tab => tab.PeekFilePath is { Length: > 0 })
                .Select(tab => new ClaudeIdeEditor(tab.PeekFilePath!, ReferenceEquals(tab, Editors.ActiveTab),
                    tab.IsRealized && tab.Control.IsModified))
                .ToList());

        public Task<IReadOnlyList<ClaudeIdeFileDiagnostics>> GetDiagnosticsAsync(string? filePath)
            => OnUi<IReadOnlyList<ClaudeIdeFileDiagnostics>>(() =>
                owner._vm.Problems.AllProblems()
                    .Where(item => filePath is null || FilePathRelations.AreEqual(item.FilePath, filePath))
                    .GroupBy(item => item.FilePath, StringComparer.OrdinalIgnoreCase)
                    .Select(group => new ClaudeIdeFileDiagnostics(group.Key, group
                        .OrderBy(item => item.Line1).ThenBy(item => item.Column1)
                        .Select(ToDiagnostic).ToList()))
                    .ToList());

        private static ClaudeIdeDiagnostic ToDiagnostic(ProblemItemViewModel item)
        {
            var startLine = Math.Max(0, item.Line1 - 1);
            var startColumn = Math.Max(0, item.Column1 - 1);
            var endLine = item.EndLine1 > 0 ? item.EndLine1 - 1 : startLine;
            var endColumn = item.EndColumn1 > 0 ? item.EndColumn1 - 1 : startColumn;
            return new ClaudeIdeDiagnostic(item.Message, item.Severity switch
            {
                ProblemSeverity.Error => ClaudeIdeSeverity.Error,
                ProblemSeverity.Warning => ClaudeIdeSeverity.Warning,
                ProblemSeverity.Information => ClaudeIdeSeverity.Info,
                _ => ClaudeIdeSeverity.Hint,
            }, startLine, startColumn, endLine, endColumn, item.SourceLabel, item.HasCode ? item.Code : null);
        }

        public Task OpenFileAsync(string filePath, string? startText, string? endText) => OnUi(async () =>
        {
            await Editors.OpenFileAsync(filePath);
            if (string.IsNullOrEmpty(startText) || Editors.ActiveTab is not { IsRealized: true } tab
                || !FilePathRelations.AreEqual(tab.PeekFilePath ?? "", filePath))
                return true;
            var text = tab.Control.Text;
            var start = text.IndexOf(startText, StringComparison.Ordinal);
            if (start < 0)
                return true;
            var end = start + startText.Length;
            if (!string.IsNullOrEmpty(endText) && text.IndexOf(endText, end, StringComparison.Ordinal) is var found and >= 0)
                end = found + endText.Length;
            var (startLine, startColumn) = LineColumnOf(text, start);
            var (endLine, endColumn) = LineColumnOf(text, end);
            tab.Control.SelectRange(startLine, startColumn, endLine, endColumn);
            return true;
        });

        public Task<bool?> IsDirtyAsync(string filePath) => OnUi<bool?>(() =>
            Editors.FindTab(filePath) is { } tab ? tab.IsRealized && tab.Control.IsModified : null);

        public Task<bool> SaveAsync(string filePath) => OnUi(async () =>
        {
            if (Editors.FindTab(filePath) is not { IsRealized: true } tab)
                return false;
            await Editors.SaveAsync(tab);
            return true;
        });

        public Task<ClaudeIdeDiffDecision> ShowProposedEditAsync(
            string tabName, string filePath, string newContents, CancellationToken cancellationToken)
            => OnUi(() => owner._vm.ClaudeProposal.Enqueue(tabName, filePath, newContents, cancellationToken));

        private static (int Line, int Column) LineColumnOf(string text, int offset)
        {
            var line = 0;
            var lineStart = 0;
            for (var i = 0; i < offset && i < text.Length; i++)
            {
                if (text[i] == '\n')
                {
                    line++;
                    lineStart = i + 1;
                }
            }
            return (line, offset - lineStart);
        }
    }
}
