using CommunityToolkit.Mvvm.Input;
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

/// <summary>「問題」の1件（言語サーバーの診断か、タスクの出力に problem matcher を当てたもの）。</summary>
public sealed class ProblemItemViewModel(string filePath, int line1, int column1, ProblemSeverity severity,
    string code, string message, ProblemSource source, int? endLine1 = null, int? endColumn1 = null, bool hasCode = true)
{
    public string FilePath => filePath;
    /// <summary>1始まりの行/列。</summary>
    public int Line1 => line1;
    public int Column1 => column1;
    public int EndLine1 => endLine1 ?? line1;
    public int EndColumn1 => endColumn1 ?? column1;
    public ProblemSeverity Severity => severity;
    /// <summary>診断コード（CS1002 / MSB3027 / MC3000 など）。</summary>
    public string Code => code;
    /// <summary><see cref="Code"/> が診断そのもののコードか（false なら発生源名で埋めた代用）。
    /// 代用のときはコードで同一性を判定できないので、重複排除の鍵にメッセージを足す。</summary>
    public bool HasCode => hasCode;
    public string Message => message;
    public ProblemSource Source => source;
    public string SourceLabel => source == ProblemSource.Task ? "Task" : "LSP";
}

/// <summary>1 つのファイルの問題（行順）。</summary>
public sealed record ProblemFileGroup(string FilePath, IReadOnlyList<ProblemItemViewModel> Items)
{
    public string FileName => Path.GetFileName(FilePath);
}

/// <summary>部屋の問題の集計。タスクと LSP の診断を 1 つに束ねる。一覧の画面は 2026-12-12 に IDE ペインごと外した。
/// 読むのはエディタの印・ツリーの問題数・次の問題へ（F8）・抜粋タブ・Claude Code の getDiagnostics。</summary>
public sealed partial class ProblemsViewModel(IWorkspaceService? workspace = null)
{
    private readonly Dictionary<string, IReadOnlyList<ProblemItemViewModel>> _lspItems = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>タスクの問題（§31.17）。鍵はタスク（フォルダー＋ラベル）で、同じタスクを走らせ直すと丸ごと差し替わる
    /// ——別のタスクの結果は残す（lint を走らせただけで直前のビルドの問題が消えないように）。</summary>
    private readonly Dictionary<string, IReadOnlyList<ProblemItemViewModel>> _taskItems = new(StringComparer.OrdinalIgnoreCase);
    private string? _navigationKey;

    /// <summary>ファイル別の並び：エラーを含むファイルが先、次いでファイル名順。ファイル内は行・列順。</summary>
    public IReadOnlyList<ProblemFileGroup> Groups => AllProblems()
        .GroupBy(i => i.FilePath, StringComparer.OrdinalIgnoreCase)
        .Select(g => new ProblemFileGroup(g.Key, g.OrderBy(i => i.Line1).ThenBy(i => i.Column1).ToList()))
        .OrderByDescending(g => g.Items.Any(i => i.Severity == ProblemSeverity.Error))
        .ThenBy(g => g.FileName, StringComparer.OrdinalIgnoreCase)
        .ToList();

    /// <summary>その位置へジャンプする要求。</summary>
    public event Action<ProblemItemViewModel>? OpenRequested;
    /// <summary>抜粋タブ（§35.3）で開く要求。</summary>
    public event Action<ProblemExcerptPlan>? ExcerptRequested;

    /// <summary>問題すべてを抜粋タブで開く。</summary>
    [RelayCommand]
    private void OpenAsExcerpts() => ExcerptRequested?.Invoke(PlanExcerpts());

    internal ProblemExcerptPlan PlanExcerpts()
        => ProblemExcerpts.Plan(Groups.SelectMany(g => g.Items), path => workspace is null || workspace.Contains(path));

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
        _navigationKey = NavigationKey(items[next]);
        OpenRequested?.Invoke(items[next]);
    }

    private static string NavigationKey(ProblemItemViewModel item) =>
        $"{item.FilePath}|{item.Line1}|{item.Column1}|{item.EndLine1}|{item.EndColumn1}|{item.Severity}|{item.Code}|{item.Message}";

    /// <summary>タスク1回分の問題を、そのタスクの前回分と丸ごと差し替える（0件なら消す＝きれいになった）。
    /// <paramref name="taskKey"/> はタスクの同一性（フォルダー＋ラベル）。</summary>
    public void SetTaskProblems(string taskKey, IReadOnlyList<TaskProblem> problems)
    {
        if (problems.Count > 0) _taskItems[taskKey] = problems.Select(ToProblemItem).ToList();
        else if (!_taskItems.Remove(taskKey)) return;
        Changed?.Invoke();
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
        Changed?.Invoke();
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
        Changed?.Invoke();
    }

    public void ClearLspDiagnostics()
    {
        if (_lspItems.Count == 0) return;
        _lspItems.Clear();
        Changed?.Invoke();
    }

    /// <summary>中身が変わったとき（ツリーとタブの印・§24.33 が数え直す合図）。</summary>
    public event Action? Changed;

    /// <summary>全発生源を合わせ、重複を除いた問題。</summary>
    public IReadOnlyList<ProblemItemViewModel> AllProblems()
        => Deduplicate(_taskItems.Values.SelectMany(x => x).Concat(_lspItems.Values.SelectMany(x => x)));

    private static List<ProblemItemViewModel> Deduplicate(IEnumerable<ProblemItemViewModel> items)
    {
        return items
            // severity／message は除外する。Analyzer の設定やローカライズが一時的に異なっても、
            // 同じ ID・位置の診断を二重表示せず、正本を残す。
            // タスクの出力は終端rangeを持たないことがあるので、終端位置はキーに含めない。
            // ただしコードを持たない診断（Code が発生源名の代用）は ID で区別できないので、
            // 同じ位置の別々の診断が消えないようメッセージまで鍵に含める。
            .GroupBy(i => i.HasCode
                    ? $"{i.FilePath}|{i.Line1}|{i.Column1}|{i.Code}"
                    : $"{i.FilePath}|{i.Line1}|{i.Column1}|{i.Code}|{i.Message}",
                StringComparer.OrdinalIgnoreCase)
            .Select(g => g.OrderBy(i => i.Source == ProblemSource.Task ? 0 : 1).First())   // タスクはコマンドの実行結果なので、エディタ由来の写しより正本に近い
            .ToList();
    }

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
}
