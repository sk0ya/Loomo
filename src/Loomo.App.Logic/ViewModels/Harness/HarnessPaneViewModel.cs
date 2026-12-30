using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.Core.Abstractions;
using sk0ya.Loomo.Core.Harness;
using sk0ya.Loomo.Services;
using sk0ya.Loomo.Core.Files;

namespace sk0ya.Loomo.App.ViewModels;

/// <summary>エディタで開いてほしいファイルと行（1始まり、0 なら先頭）。</summary>
public sealed record HarnessOpenRequest(string Path, int Line);

/// <summary>
/// ハーネス（Terminal ペインの右側の「分析」「構成」、§37）。しばらく Claude Code を使った人が「最近の使い方で直すべきところ」を
/// 知って直す場所。会話の記録を Claude Code に読ませ、書かれた要改善箇所を並べ、直してもらうか見送るかを選ぶ。
/// <para>直し所の推測をペインの規則ではしない（§37.5）。ペインが持つのは依頼・結果・選択だけ（<c>…Review.cs</c>）。</para>
/// <para>記録の解析は重いので、初めて見えたとき・期間を変えたとき・更新を押したときだけ走る。記録フォルダーは
/// 監視しない——Claude Code はターンごとに追記するので、監視すると作業中ずっと再解析が走る（§37.8）。</para>
/// </summary>
public sealed partial class HarnessPaneViewModel : ObservableObject
{
    public const int TabAnalysis = 0;
    public const int TabConfig = 1;

    /// <summary>保存する形での「構成」の番号。以前は「実行」1・「構成」2・「版の比較」3 だった——保存済みの値を読み違えないよう、そのまま使う。</summary>
    private const int SavedTabConfig = 2;

    private readonly HarnessAnalyzer _analyzer;
    private readonly IWorkspaceService _workspace;
    private readonly HarnessReviewStore _store;
    private CancellationTokenSource? _loadCts;
    private HarnessSnapshot? _snapshot;
    private bool _loaded;
    private bool _stale = true;

    /// <param name="store">依頼と結果の置き場。省くと Loomo のデータフォルダー。</param>
    public HarnessPaneViewModel(HarnessAnalyzer analyzer, IWorkspaceService workspace, HarnessReviewStore? store = null)
    {
        _analyzer = analyzer;
        _workspace = workspace;
        _store = store ?? new HarnessReviewStore(LoomoDataPaths.Roaming);
        // ワークスペースが変われば記録の出どころも変わる。見えていれば読み直し、見えていなければ次に見えたとき。
        _workspace.FoldersChanged += (_, _) => QueueRefresh();
        ConfigView = new System.Windows.Data.ListCollectionView(ConfigRows);
        ConfigView.GroupDescriptions.Add(new System.Windows.Data.PropertyGroupDescription(nameof(HarnessConfigRow.ScopeLabel)));
    }

    private bool _refreshQueued;

    /// <summary>
    /// 読み直しを1回にまとめて予約する。ワークスペースの切替では LoadRoot・追加フォルダーごとの FoldersChanged と
    /// <see cref="Restore"/> が同じ流れで続けて来るので、その都度読むと記録の走査が重ねて走る。
    /// </summary>
    private void QueueRefresh()
    {
        _stale = true;
        if (_refreshQueued || Application.Current?.Dispatcher is not { } dispatcher)
            return;
        _refreshQueued = true;
        dispatcher.BeginInvoke(() =>
        {
            _refreshQueued = false;
            if (_loaded && _stale)
                _ = RefreshAsync();
        });
    }

    public IReadOnlyList<HarnessPeriodOption> PeriodOptions { get; } =
    [
        new(7, "7日"), new(30, "30日"), new(90, "90日"), new(365, "1年"),
    ];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAnalysisTab), nameof(IsConfigTab))]
    private int _selectedTab;
    public bool IsAnalysisTab => SelectedTab == TabAnalysis;
    public bool IsConfigTab => SelectedTab == TabConfig;
    [ObservableProperty] private HarnessPeriodOption? _selectedPeriod;
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AnalyzeCommand))]
    private bool _isLoading;
    [ObservableProperty] private string _statusText = "";
    [ObservableProperty] private string _emptyMessage = "";

    // ===== 構成 =====
    public ObservableCollection<HarnessConfigRow> ConfigRows { get; } = new();
    /// <summary>構成タブの一覧（効く範囲＝このワークスペース／ユーザー全体で見出しを分ける）。</summary>
    public System.ComponentModel.ICollectionView ConfigView { get; }
    [ObservableProperty] private HarnessConfigRow? _selectedConfig;
    [ObservableProperty] private string _configNote = "";

    /// <summary>エディタで開く（ShellWindow が受ける）。</summary>
    public event EventHandler<HarnessOpenRequest>? OpenRequested;

    /// <summary>直した変更を Diff に出してほしい（§37.5）。</summary>
    public event EventHandler<DiffOpenTarget>? ChangesRequested;

    /// <summary>タブ・期間が変わった（ワークスペースへ保存する合図）。</summary>
    public event EventHandler? StateChanged;

    /// <summary>ペインが初めて見えたとき（またはワークスペースが変わってから最初に見えたとき）に読む。</summary>
    public void EnsureLoaded()
    {
        _loaded = true;
        if (_stale)
            _ = RefreshAsync();
    }

    public HarnessPaneSnapshot Capture() => new()
    {
        SelectedTab = SelectedTab == TabConfig ? SavedTabConfig : TabAnalysis,
        PeriodDays = (SelectedPeriod ?? DefaultPeriod).Days,
    };

    public void Restore(HarnessPaneSnapshot? snapshot)
    {
        _restoring = true;
        try
        {
            SelectedTab = snapshot?.SelectedTab == SavedTabConfig ? TabConfig : TabAnalysis;
            SelectedPeriod = PeriodOptions.FirstOrDefault(p => p.Days == snapshot?.PeriodDays) ?? DefaultPeriod;
        }
        finally
        {
            _restoring = false;
        }
        QueueRefresh();
    }

    private bool _restoring;

    private HarnessPeriodOption DefaultPeriod => PeriodOptions[1];

    partial void OnSelectedTabChanged(int value)
    {
        if (!_restoring)
            StateChanged?.Invoke(this, EventArgs.Empty);
    }

    partial void OnSelectedPeriodChanged(HarnessPeriodOption? value)
    {
        if (_restoring)
            return;
        StateChanged?.Invoke(this, EventArgs.Empty);
        if (_loaded)
            _ = RefreshAsync();
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        _stale = false;
        // 前回の結果はすぐ読めるので、時間のかかる記録の解析を待たずに出す。
        await LoadReviewAsync();
        await LoadAsync();
        await RebuildReviewRowsAsync();   // 根拠の会話に題が付く
    }

    private async Task LoadAsync()
    {
        _loadCts?.Cancel();
        var cts = _loadCts = new CancellationTokenSource();
        IsLoading = true;
        StatusText = "記録を読んでいます…";
        var progress = new Progress<(int Done, int Total)>(p =>
        {
            if (!cts.IsCancellationRequested && p.Total > 0)
                StatusText = $"記録を読んでいます… {p.Done}/{p.Total}";
        });
        try
        {
            var period = TimeSpan.FromDays((SelectedPeriod ?? DefaultPeriod).Days);
            var snapshot = await _analyzer.AnalyzeAsync(period, progress, cts.Token);
            if (cts.IsCancellationRequested)
                return;
            Apply(snapshot);
            StatusText = "";
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            StatusText = $"読めませんでした: {ex.Message}";
        }
        finally
        {
            if (ReferenceEquals(_loadCts, cts))
                IsLoading = false;
        }
    }

    private void Apply(HarnessSnapshot snapshot)
    {
        _snapshot = snapshot;
        EmptyMessage = snapshot.TranscriptDirectories.Count == 0
            ? "このワークスペースで起動した Claude Code の記録が見つかりません（~/.claude/projects）。"
            : snapshot.Runs.Count == 0 ? "この期間の記録がありません。期間を広げてください。" : "";

        ApplyConfig(snapshot);
        AnalyzeCommand.NotifyCanExecuteChanged();
    }

    // ===== 構成タブ =====

    private void ApplyConfig(HarnessSnapshot snapshot)
    {
        var previous = SelectedConfig?.Key;
        ConfigRows.Clear();
        // 強制の段を先頭に（見出しは最初に現れた順に並ぶ）。
        foreach (var row in EnforcementRows(snapshot))
            ConfigRows.Add(row);
        // 開きに来ることが多いもの（指示・設定）を先に、ワークスペースのものをユーザー全体のものより先に並べる。
        // Hook は設定ファイルの中身なので行を分けず、その設定ファイルの行に「hooks: …」として添える（同じファイルが3行並ばない）。
        var hooksByFile = snapshot.Definition.Components.Where(c => c.Kind == HarnessComponentKind.Hook)
            .GroupBy(c => c.Path, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Select(c => HookEvent(c.Name)).ToList(), StringComparer.OrdinalIgnoreCase);
        foreach (var component in snapshot.Definition.Components
                     .Where(c => c.Kind != HarnessComponentKind.Hook)
                     .OrderBy(c => c.UserScope).ThenBy(c => ConfigRank(c.Kind)))
        {
            var usage = component.Kind == HarnessComponentKind.Settings && hooksByFile.TryGetValue(component.Path, out var hooks)
                ? "hooks: " + string.Join(", ", hooks)
                : UsageOf(component, snapshot.Runs);
            ConfigRows.Add(new HarnessConfigRow(component, usage, DisplayPath(component.Path)));
        }
        ConfigNote = "Claude Code が読む指示・設定・Skill など（設定されているもの）と、期間内の使用（観測）。";
        SelectedConfig = ConfigRows.FirstOrDefault(r => r.Key == previous);
    }

    /// <summary>強制の段（§37.12）：設定された hooks・deny・ask と、記録の跡との突き合わせ。決まらない跡は1行にまとめる。</summary>
    private IEnumerable<HarnessConfigRow> EnforcementRows(HarnessSnapshot snapshot)
    {
        var enforcements = snapshot.Definition.Enforcements;
        var usage = HarnessEnforcementMatch.Count(enforcements, snapshot.Runs);
        if (enforcements.Count == 0)
            yield return new HarnessConfigRow("enforcement:none", "", "設定ファイルに hooks・deny・ask は無い", "", "", null, 0,
                "守らせたいこと（してはいけない操作・編集後の検証）は .claude/settings.json の hooks か permissions.deny に書ける");
        foreach (var e in enforcements)
        {
            var place = DisplayPath(e.SettingsPath) + (e.Line is { } line ? $":{line}" : "");
            yield return new HarnessConfigRow(e.Id, HarnessEnforcementText.KindLabel(e.Kind), HarnessEnforcementText.Name(e),
                HarnessEnforcementText.Usage(e, usage.For(e)),
                e.Kind == HarnessEnforcementKind.Hook ? $"{e.Rule} — {place}" : place,
                e.SettingsPath, e.Line ?? 0,
                e.Kind == HarnessEnforcementKind.Hook ? $"{e.Rule}\n{e.SettingsPath}" : e.SettingsPath);
        }
        if (usage.Unattributed.Count > 0)
        {
            var first = usage.Unattributed[0];
            yield return new HarnessConfigRow("enforcement:unattributed", "フック", "どの設定か特定できない跡",
                string.Join("・", usage.Unattributed.GroupBy(o => o.KindLabel).Select(g => $"{g.Key} {g.Count()}")),
                "プラグインのフック・同じ呼び出しに掛かる複数のフック（開くと最初の跡の記録）",
                first.TranscriptPath, first.LineNumber,
                string.Join("\n", usage.Unattributed.GroupBy(o => (o.SourceLabel, o.KindLabel)).OrderByDescending(g => g.Count())
                    .Take(10).Select(g => $"{g.Key.SourceLabel}が{g.Key.KindLabel} {g.Count()} 回")));
        }
    }

    /// <summary>Hook の構成要素名「Notification（settings.json）」からイベント名だけを取る。</summary>
    private static string HookEvent(string name) => name.IndexOf('（') is var i and > 0 ? name[..i] : name;

    private static int ConfigRank(HarnessComponentKind kind) => kind switch
    {
        HarnessComponentKind.Instructions => 0,
        HarnessComponentKind.Settings => 1,
        HarnessComponentKind.Hook => 2,
        _ => 3,
    };

    /// <summary>構成要素の使用（観測）。Skill／サブエージェントだけは呼ばれた回数が記録に残る。</summary>
    private static string UsageOf(HarnessComponent component, IReadOnlyList<HarnessRun> runs) => component.Kind switch
    {
        HarnessComponentKind.Skill => CountLabel(runs.Sum(r => r.SkillsUsed.Count(s => s.Equals(component.Name, StringComparison.OrdinalIgnoreCase)))),
        HarnessComponentKind.Agent when component.Path.Contains(Path.DirectorySeparatorChar + ".claude" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
            => CountLabel(runs.Sum(r => r.AgentsUsed.Count(a => a.Equals(component.Name, StringComparison.OrdinalIgnoreCase)))),
        HarnessComponentKind.Instructions => string.Join("・", new[]
            {
                component.AlwaysLoaded ? "毎回読まれる" : null,
                component.Lines is { } lines ? $"{lines} 行" : null,
            }.Where(p => p is not null)),
        _ => "",
    };

    private static string CountLabel(int count) => count == 0 ? "観測なし" : $"{count}回";

    [RelayCommand]
    private void OpenConfig(HarnessConfigRow? row)
    {
        if ((row ?? SelectedConfig) is { OpenPath: { } path } target && File.Exists(path))
            OpenRequested?.Invoke(this, new HarnessOpenRequest(path, target.OpenLine));
    }

    // ===== 共通 =====

    private static readonly string UserProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    /// <summary>ワークスペースの中はフォルダー基準、ホームの下（<c>~/.claude</c> 等）は <c>~</c> で縮めて出す。</summary>
    private string DisplayPath(string path)
    {
        if (_workspace.Contains(path))
            return _workspace.ToDisplayPath(path);
        // 区切りは / に揃える（日本語フォントでは \ が ¥ に見えるうえ、ワークスペース側の表示とも揃う）。
        if (UserProfile.Length > 0 && path.StartsWith(UserProfile + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            return "~" + path[UserProfile.Length..].Replace('\\', '/');
        return path;
    }
}
