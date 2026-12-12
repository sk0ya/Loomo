using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Editor.Core.Lsp;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.Core.Abstractions;
using sk0ya.Loomo.Core.Tasks;

namespace sk0ya.Loomo.App.ViewModels;

/// <summary>「問題」の1件の重要度（LSP の重要度に対応）。</summary>
public enum ProblemSeverity
{
    Error,
    Warning,
    Information,
    Hint,
}

/// <summary>「問題」の発生源。<see cref="Task"/> は tasks.json のタスク出力に problem matcher を当てたもの（§31.17）。</summary>
public enum ProblemSource { Lsp, Task }

public enum ProblemScope { Workspace, CurrentFile }

/// <summary>「問題」の1件（言語サーバーの診断か、タスクの出力に problem matcher を当てたもの）。</summary>
public sealed class ProblemItemViewModel
{
    public ProblemItemViewModel(string filePath, int line1, int column1, ProblemSeverity severity,
        string code, string message, ProblemSource source,
        int? endLine1 = null, int? endColumn1 = null, bool hasCode = true)
    {
        HasCode = hasCode;
        FilePath = filePath;
        Line1 = line1;
        Column1 = column1;
        Severity = severity;
        Code = code;
        Message = message;
        Source = source;
        EndLine1 = endLine1 ?? line1;
        EndColumn1 = endColumn1 ?? column1;
    }

    public string FilePath { get; }
    /// <summary>1始まりの行/列。</summary>
    public int Line1 { get; }
    public int Column1 { get; }
    public int EndLine1 { get; }
    public int EndColumn1 { get; }
    public ProblemSeverity Severity { get; }
    /// <summary>診断コード（CS1002 / MSB3027 / MC3000 など）。</summary>
    public string Code { get; }
    /// <summary><see cref="Code"/> が診断そのもののコードか（false なら発生源名で埋めた代用）。
    /// 代用のときはコードで同一性を判定できないので、重複排除の鍵にメッセージを足す。</summary>
    public bool HasCode { get; }
    public string Message { get; }
    public ProblemSource Source { get; }
    public string SourceLabel => Source switch
    {
        ProblemSource.Task => "Task",
        _ => "LSP",
    };

    public string FileName => Path.GetFileName(FilePath);
    public string LineColumn => $"{Line1}:{Column1}";
    /// <summary>行のツールチップ（メッセージ全文＋コード＋位置）。</summary>
    public string ToolTipText => $"{Message}\n{SourceLabel} · {Code} · {FileName}:{Line1}:{Column1}";
    /// <summary>右クリックの「同じコードの問題を抜粋タブで開く」の見出し。コードを持たない診断は
    /// 発生源名で同一視すると無関係な診断まで拾うので、同じメッセージのものに絞ると書く。</summary>
    /// <summary>右クリック「Claude Code へ渡す（Main.cs:42）」の括弧の中（§24.112）。</summary>
    public string HandoffLabel => Line1 > 0 ? $"{Path.GetFileName(FilePath)}:{Line1}" : Path.GetFileName(FilePath);

    public string SameCodeExcerptHeader => HasCode
        ? $"{Code} をすべて抜粋タブで開く"
        : "同じメッセージの問題をすべて抜粋タブで開く";
    public string SeverityGlyph => Severity switch
    {
        ProblemSeverity.Error => "✕",
        ProblemSeverity.Warning => "▲",
        ProblemSeverity.Information => "●",
        _ => "·",
    };
}

/// <summary>「問題」ツリーのファイル見出し（SEARCH ペインの結果ツリーと同じファイル別グルーピング）。
/// 配下にそのファイルの診断行を持ち、開閉状態は更新をまたいでパスで引き継がれる。</summary>
public sealed partial class ProblemFileGroup : ObservableObject
{
    public ProblemFileGroup(string filePath, string relativeDir, IReadOnlyList<ProblemItemViewModel> items)
    {
        FilePath = filePath;
        RelativeDir = relativeDir;
        Items = items;
        ErrorCount = items.Count(i => i.Severity == ProblemSeverity.Error);
        WarningCount = items.Count(i => i.Severity == ProblemSeverity.Warning);
        InformationCount = items.Count(i => i.Severity == ProblemSeverity.Information);
        HintCount = items.Count(i => i.Severity == ProblemSeverity.Hint);
    }

    public string FilePath { get; }
    public string FileName => Path.GetFileName(FilePath);
    /// <summary>ワークスペース相対のディレクトリ（表示用。ルート直下は空、マルチルート時はフォルダー名前置）。</summary>
    public string RelativeDir { get; }
    public IReadOnlyList<ProblemItemViewModel> Items { get; }
    public int ErrorCount { get; }
    public int WarningCount { get; }
    public int InformationCount { get; }
    public int HintCount { get; }
    public bool HasErrors => ErrorCount > 0;
    public bool HasWarnings => WarningCount > 0;
    public bool HasInformation => InformationCount > 0;
    public bool HasHints => HintCount > 0;

    [ObservableProperty] private bool _isExpanded = true;
}

/// <summary>部屋の問題の集計。タスクと LSP の診断を 1 つに束ね、ファイル別（<see cref="Groups"/>）にも持つ。
/// 一覧の画面は 2026-12-12 に IDE ペインごと外した。読むのはエディタの印・ツリーの問題数・次の問題へ（F8）・
/// 抜粋タブ・Claude Code の getDiagnostics。</summary>
public sealed partial class ProblemsViewModel : ObservableObject
{
    private readonly IWorkspaceService? _workspace;
    private readonly Dictionary<string, IReadOnlyList<ProblemItemViewModel>> _lspItems =
        new(System.StringComparer.OrdinalIgnoreCase);
    /// <summary>タスクの問題（§31.17）。鍵はタスク（フォルダー＋ラベル）で、同じタスクを走らせ直すと丸ごと差し替わる
    /// ——別のタスクの結果は残す（lint を走らせただけで直前のビルドの問題が消えないように）。</summary>
    private readonly Dictionary<string, IReadOnlyList<ProblemItemViewModel>> _taskItems =
        new(System.StringComparer.OrdinalIgnoreCase);
    private string? _navigationKey;

    public ProblemsViewModel(IWorkspaceService? workspace = null) => _workspace = workspace;

    /// <summary>ファイル別のツリー（エラーを含むファイルが先、次いでファイル名順。配下は行順）。
    /// 更新時はコレクションを一括交換し、1000件でもUIへAdd通知を1000回送らない。</summary>
    private ObservableCollection<ProblemFileGroup> _groups = new();
    public ObservableCollection<ProblemFileGroup> Groups
    {
        get => _groups;
        private set => SetProperty(ref _groups, value);
    }

    [ObservableProperty] private bool _hasItems;
    [ObservableProperty] private int _errorCount;
    [ObservableProperty] private int _warningCount;
    [ObservableProperty] private bool _showErrors = true;
    [ObservableProperty] private bool _showWarnings = true;
    [ObservableProperty] private bool _showInformation = true;
    [ObservableProperty] private bool _showHints = true;
    [ObservableProperty] private bool _showLsp = true;
    [ObservableProperty] private bool _showTask = true;
    [ObservableProperty] private ProblemScope _scope;
    [ObservableProperty] private string? _currentFilePath;

    partial void OnShowErrorsChanged(bool value) => Rebuild();
    partial void OnShowWarningsChanged(bool value) => Rebuild();
    partial void OnShowInformationChanged(bool value) => Rebuild();
    partial void OnShowHintsChanged(bool value) => Rebuild();
    partial void OnShowLspChanged(bool value) => Rebuild();
    partial void OnShowTaskChanged(bool value) => Rebuild();
    partial void OnScopeChanged(ProblemScope value) => Rebuild();
    partial void OnCurrentFilePathChanged(string? value)
    {
        if (Scope == ProblemScope.CurrentFile) Rebuild();
    }

    /// <summary>行クリック（または Enter）でその位置へジャンプする要求。ShellWindow が購読する。</summary>
    public event Action<ProblemItemViewModel>? OpenRequested;
    /// <summary>該当位置を開き、Editor所有のCode Action候補UIを表示する要求。</summary>
    public event Action<ProblemItemViewModel>? QuickFixRequested;

    [RelayCommand]
    private void Open(ProblemItemViewModel? item)
    {
        if (item is null) return;
        _navigationKey = NavigationKey(item);
        OpenRequested?.Invoke(item);
    }

    [RelayCommand]
    private void QuickFix(ProblemItemViewModel? item)
    {
        if (item is null) return;
        _navigationKey = NavigationKey(item);
        QuickFixRequested?.Invoke(item);
    }

    /// <summary>抜粋タブ（§35.3）で開く要求。ShellWindow が購読して <c>OpenExcerptTab</c> へ渡す。</summary>
    public event Action<ProblemExcerptPlan>? ExcerptRequested;

    /// <summary>表示中の問題すべてを抜粋タブで開く（フィルター・範囲は一覧に見えているとおり）。</summary>
    [RelayCommand]
    private void OpenDisplayedAsExcerpts() => RequestExcerpt(PlanDisplayedExcerpts());

    /// <summary>ファイル見出し（または診断行の属するファイル）の問題を抜粋タブで開く。</summary>
    [RelayCommand]
    private void OpenFileAsExcerpts(object? target)
    {
        if (PlanFileExcerpts(target) is { } plan) RequestExcerpt(plan);
    }

    /// <summary>選んだ問題と同じコードの問題すべてを抜粋タブで開く。</summary>
    [RelayCommand]
    private void OpenSameCodeAsExcerpts(ProblemItemViewModel? item)
    {
        if (item is not null) RequestExcerpt(PlanSameCodeExcerpts(item));
    }

    private void RequestExcerpt(ProblemExcerptPlan plan) => ExcerptRequested?.Invoke(plan);

    internal ProblemExcerptPlan PlanDisplayedExcerpts() => ProblemExcerpts.Displayed(Groups, IsInWorkspace);

    internal ProblemExcerptPlan? PlanFileExcerpts(object? target)
    {
        var group = target switch
        {
            ProblemFileGroup g => g,
            ProblemItemViewModel item => Groups.FirstOrDefault(g =>
                string.Equals(g.FilePath, item.FilePath, System.StringComparison.OrdinalIgnoreCase)),
            _ => null,
        };
        return group is null ? null : ProblemExcerpts.ForFile(group, IsInWorkspace);
    }

    /// <summary>同じコードの問題は、範囲（現在のファイル）だけは外して集める——「全ファイルの CS8618」を
    /// 見たいときに範囲が現在のファイルのままだと1ファイル分しか出ない。重要度・発生源のフィルターは守る。</summary>
    internal ProblemExcerptPlan PlanSameCodeExcerpts(ProblemItemViewModel item)
        => ProblemExcerpts.SameCode(item,
            GroupByFile(CollectVisible(applyScope: false)).SelectMany(g => g.Items), IsInWorkspace);

    private bool IsInWorkspace(string path) => _workspace is null || _workspace.Contains(path);

    [RelayCommand]
    private void Next() => Move(1);

    [RelayCommand]
    private void Previous() => Move(-1);

    private void Move(int delta)
    {
        var items = Groups.SelectMany(g => g.Items).ToList();
        if (items.Count == 0) return;
        var current = _navigationKey is null ? -1 : items.FindIndex(i => NavigationKey(i) == _navigationKey);
        var next = current < 0
            ? (delta > 0 ? 0 : items.Count - 1)
            : (current + delta + items.Count) % items.Count;
        Open(items[next]);
    }

    private static string NavigationKey(ProblemItemViewModel item) =>
        $"{item.FilePath}|{item.Line1}|{item.Column1}|{item.EndLine1}|{item.EndColumn1}|{item.Severity}|{item.Code}|{item.Message}";

    /// <summary>タスク1回分の問題を、そのタスクの前回分と丸ごと差し替える（0件なら消す＝きれいになった）。
    /// <paramref name="taskKey"/> はタスクの同一性（フォルダー＋ラベル）。</summary>
    public void SetTaskProblems(string taskKey, IReadOnlyList<TaskProblem> problems)
    {
        var items = problems.Select(ToProblemItem).ToList();
        if (items.Count == 0)
        {
            if (!_taskItems.Remove(taskKey)) return;
        }
        else
        {
            _taskItems[taskKey] = items;
        }
        Rebuild();
    }

    /// <summary>コードを拾わない matcher（gcc 等）は、LSP と同じく発生源名（matcher の owner）で代用する。</summary>
    internal static ProblemItemViewModel ToProblemItem(TaskProblem problem)
        => new(problem.FilePath, problem.Line, problem.Column,
            problem.Severity switch
            {
                TaskProblemSeverity.Error => ProblemSeverity.Error,
                TaskProblemSeverity.Warning => ProblemSeverity.Warning,
                TaskProblemSeverity.Information => ProblemSeverity.Information,
                _ => ProblemSeverity.Hint,
            },
            problem.Code ?? problem.Owner, problem.Message, ProblemSource.Task,
            problem.EndLine, problem.EndColumn, hasCode: problem.Code is not null);

    /// <summary>ワークスペース切替で、前のワークスペースのタスク結果を捨てる。</summary>
    public void ClearTaskProblems()
    {
        if (_taskItems.Count == 0) return;
        _taskItems.Clear();
        Rebuild();
    }

    public void SetLspDiagnostics(string uri, IReadOnlyList<LspDiagnostic> diagnostics)
    {
        if (!TryGetFilePath(uri, out var filePath)) return;
        var items = diagnostics
            .Select(d => new ProblemItemViewModel(filePath, d.Range.Start.Line + 1, d.Range.Start.Character + 1,
                ToProblemSeverity(d.Severity),
                string.IsNullOrWhiteSpace(d.Code) ? (string.IsNullOrWhiteSpace(d.Source) ? "LSP" : d.Source!) : d.Code!,
                d.Message, ProblemSource.Lsp, d.Range.End.Line + 1, d.Range.End.Character + 1,
                hasCode: !string.IsNullOrWhiteSpace(d.Code)))
            .ToList();
        if (items.Count == 0) _lspItems.Remove(filePath); else _lspItems[filePath] = items;
        Rebuild();
    }

    public void ClearLspDiagnostics()
    {
        if (_lspItems.Count == 0) return;
        _lspItems.Clear();
        Rebuild();
    }

    private void Rebuild()
    {
        var expanded = Groups.ToDictionary(g => g.FilePath, g => g.IsExpanded, System.StringComparer.OrdinalIgnoreCase);
        var replacement = new ObservableCollection<ProblemFileGroup>();
        foreach (var (filePath, fileItems) in GroupByFile(CollectVisible(applyScope: true)))
        {
            var g = new ProblemFileGroup(filePath, ToRelativeDir(filePath), fileItems);
            if (expanded.TryGetValue(g.FilePath, out var e)) g.IsExpanded = e;
            replacement.Add(g);
        }
        Groups = replacement;

        HasItems = Groups.Count > 0;
        ErrorCount = Groups.Sum(g => g.ErrorCount);
        WarningCount = Groups.Sum(g => g.WarningCount);
        InformationCount = Groups.Sum(g => g.InformationCount);
        HintCount = Groups.Sum(g => g.HintCount);
        Changed?.Invoke();
    }

    /// <summary>中身が組み直されたとき（ツリーとタブの印・§24.33 が数え直す合図。表示の絞り込みの変更でも来る）。</summary>
    public event Action? Changed;

    /// <summary>全発生源を合わせ、フィルターを通して重複を除いた問題。<paramref name="applyScope"/> が false なら
    /// 範囲（現在のファイル）だけは見ない（同じコードの問題を全ファイルから集めるとき用）。</summary>
    private List<ProblemItemViewModel> CollectVisible(bool applyScope)
        // 発生源フィルターを重複排除より先に適用する。同じ診断が Task/LSP の双方にあるとき、
        // 片方を隠しただけで代表に選ばれた項目と一緒にもう片方まで消してはならない。
        => Deduplicate(AllSources().Where(i => IsVisible(i, applyScope)));

    /// <summary>表示の絞り込み（重大度・発生源・範囲）を通さない全件。人間の見え方の好みとは関係なく
    /// 問題を知りたい相手（Claude Code の <c>getDiagnostics</c>、§38）向け。</summary>
    public IReadOnlyList<ProblemItemViewModel> AllProblems() => Deduplicate(AllSources());

    private IEnumerable<ProblemItemViewModel> AllSources()
        => _taskItems.Values.SelectMany(x => x)
            .Concat(_lspItems.Values.SelectMany(x => x));

    private static List<ProblemItemViewModel> Deduplicate(IEnumerable<ProblemItemViewModel> items)
    {
        return items
            // severity／message は除外する。Analyzer の設定やローカライズが一時的に異なっても、
            // 同じ ID・位置の診断を二重表示せず、SourcePriorityの正本を残す。
            // タスクの出力は終端rangeを持たないことがあるので、終端位置はキーに含めない。
            // ただしコードを持たない診断（Code が発生源名の代用）は ID で区別できないので、
            // 同じ位置の別々の診断が消えないようメッセージまで鍵に含める。
            .GroupBy(i => i.HasCode
                    ? $"{i.FilePath}|{i.Line1}|{i.Column1}|{i.Code}"
                    : $"{i.FilePath}|{i.Line1}|{i.Column1}|{i.Code}|{i.Message}",
                System.StringComparer.OrdinalIgnoreCase)
            .Select(g => g.OrderBy(SourcePriority).First())
            .ToList();
    }

    /// <summary>ツリーの並び：エラーを含むファイルが先、次いでファイル名順。ファイル内は行・列順。</summary>
    private static IEnumerable<(string FilePath, List<ProblemItemViewModel> Items)> GroupByFile(
        IEnumerable<ProblemItemViewModel> items)
        => items
            .GroupBy(i => i.FilePath, System.StringComparer.OrdinalIgnoreCase)
            .Select(g => (FilePath: g.Key, Items: g.OrderBy(i => i.Line1).ThenBy(i => i.Column1).ToList()))
            .OrderByDescending(g => g.Items.Any(i => i.Severity == ProblemSeverity.Error))
            .ThenBy(g => Path.GetFileName(g.FilePath), System.StringComparer.OrdinalIgnoreCase);

    private bool IsVisible(ProblemItemViewModel item, bool applyScope)
    {
        if (item.Severity == ProblemSeverity.Error && !ShowErrors) return false;
        if (item.Severity == ProblemSeverity.Warning && !ShowWarnings) return false;
        if (item.Severity == ProblemSeverity.Information && !ShowInformation) return false;
        if (item.Severity == ProblemSeverity.Hint && !ShowHints) return false;
        if (item.Source == ProblemSource.Lsp && !ShowLsp) return false;
        if (item.Source == ProblemSource.Task && !ShowTask) return false;
        return !applyScope || Scope != ProblemScope.CurrentFile ||
            (!string.IsNullOrWhiteSpace(CurrentFilePath) &&
             string.Equals(Path.GetFullPath(item.FilePath), Path.GetFullPath(CurrentFilePath),
                 System.StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>同じ診断が両方にあるときの代表。タスクはコマンドの実行結果なので、エディタ由来の写しより正本に近い。</summary>
    private static int SourcePriority(ProblemItemViewModel item) => item.Source switch
    {
        ProblemSource.Task => 0,
        _ => 1,
    };

    [ObservableProperty] private int _informationCount;
    [ObservableProperty] private int _hintCount;

    private static ProblemSeverity ToProblemSeverity(DiagnosticSeverity severity)
        => severity switch
        {
            DiagnosticSeverity.Error => ProblemSeverity.Error,
            DiagnosticSeverity.Warning => ProblemSeverity.Warning,
            DiagnosticSeverity.Information => ProblemSeverity.Information,
            _ => ProblemSeverity.Hint,
        };

    private static bool TryGetFilePath(string uri, out string filePath)
    {
        filePath = "";
        // Uri.LocalPath 直読みは不可（tsserver 系の "file:///c%3A/…" が "/c:/…" になる）。
        var local = LspUri.TryToLocalPath(uri);
        if (local is null) return false;
        filePath = Path.GetFullPath(local);
        return true;
    }

    /// <summary>見出しに添えるワークスペース相対ディレクトリ。ルート直下は空、マルチルート時は
    /// 「フォルダー名/相対パス」（SEARCH の結果ツリーと同じ表記）。ワークスペース外はフルパスのまま。</summary>
    private string ToRelativeDir(string filePath)
    {
        var dir = Path.GetDirectoryName(filePath) ?? "";
        // 表記の規則は WorkspacePaths が正本（SEARCH の結果ツリーと同じ）。以前ここは
        // 区切り文字を付けずに前方一致していたので、C:\work\app2 を C:\work\app 配下と誤認していた。
        return _workspace is null ? dir : _workspace.ToDisplayPath(dir);
    }
}
