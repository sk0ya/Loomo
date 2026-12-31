using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace sk0ya.Loomo.App.ViewModels;

/// <summary>
/// Terminal ペインのヘッダーに出す Claude Code の使用量（5時間枠）。ターミナルで Claude Code を回している人が、
/// 画面を切り替えずに「あとどれだけ使えるか」を周辺視野で見られるようにする。詳細（週枠・リセット時刻）はツールチップ。
/// Claude Code にログインしていなければ何も出さない。取得と保存・429 の待ちは <see cref="ClaudeUsageSource"/>。
/// </summary>
public sealed partial class ClaudeUsageViewModel : ObservableObject
{
    /// <summary>取得間隔。使用量は分単位でしか動かないので、これより細かく叩く意味は無い。</summary>
    private static readonly TimeSpan PollInterval = TimeSpan.FromMinutes(3);

    /// <summary>この割合以上で警告色にする。</summary>
    public const double WarningPercent = 80;

    private readonly ClaudeUsageSource _source;
    private readonly DispatcherTimer _timer;
    private int _fetching;

    private ClaudeUsageSnapshot? _snapshot;

    public ClaudeUsageViewModel(ClaudeUsageSource source)
    {
        _source = source;
        _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = PollInterval };
        _timer.Tick += (_, _) => _ = RefreshAsync(force: false);
    }

    /// <summary>ヘッダーに出すか（ログインしていて、一度でも値が取れた）。</summary>
    [ObservableProperty]
    private bool _isVisible;

    /// <summary>ヘッダーの短い表示（例: 「5h 34%」）。</summary>
    [ObservableProperty]
    private string _label = "";

    /// <summary>5時間枠の使用率（0–100）。バーの長さ。</summary>
    [ObservableProperty]
    private double _fiveHourPercent;

    /// <summary>5時間枠か週枠が <see cref="WarningPercent"/> を超えている。</summary>
    [ObservableProperty]
    private bool _isWarning;

    /// <summary>ツールチップの行（5時間枠・週枠）。</summary>
    [ObservableProperty]
    private IReadOnlyList<ClaudeUsageRow> _rows = [];

    /// <summary>ツールチップの末尾（取得時刻と状態）。</summary>
    [ObservableProperty]
    private string _footer = "";

    /// <summary>定期取得を始める。保存してある最後の値をすぐ出し、取得は裏で（断られていても表示は出る）。</summary>
    public void Start()
    {
        if (_timer.IsEnabled) return;
        _timer.Start();
        try { Take(_source.LoadCached()); }
        catch (Exception) { /* 保存が読めなくても取得で埋まる */ }
        _ = RefreshAsync(force: false);
    }

    /// <summary>ツールチップを開く直前に残り時間と経過線を今の時刻で引き直す（取得は3分おきなので、そのままだとずれる）。</summary>
    public void RefreshDetail()
    {
        if (_snapshot is { Usage: { } usage } snapshot) ApplyDetail(snapshot, usage, DateTimeOffset.Now);
    }

    /// <summary>今すぐ取り直す（表示のクリック）。</summary>
    [RelayCommand]
    private Task Refresh() => RefreshAsync(force: true);

    private async Task RefreshAsync(bool force)
    {
        if (Interlocked.Exchange(ref _fetching, 1) == 1) return;
        try
        {
            Take(await Task.Run(() => _source.GetAsync(force, CancellationToken.None)));
        }
        finally
        {
            Interlocked.Exchange(ref _fetching, 0);
        }
    }

    private void Take(ClaudeUsageSnapshot snapshot)
    {
        _snapshot = snapshot;
        IsVisible = snapshot.Usage is not null;
        if (snapshot.Usage is not { } usage) return;
        FiveHourPercent = usage.FiveHour?.Percent ?? 0;
        Label = ClaudeUsageText.FormatLabel(usage);
        IsWarning = FiveHourPercent >= WarningPercent || (usage.SevenDay?.Percent ?? 0) >= WarningPercent;
        ApplyDetail(snapshot, usage, DateTimeOffset.Now);
    }

    private void ApplyDetail(ClaudeUsageSnapshot snapshot, ClaudeUsage usage, DateTimeOffset now)
    {
        Rows = ClaudeUsageText.BuildRows(usage, now);
        Footer = ClaudeUsageText.FormatFooter(snapshot.FetchedAt, snapshot.Problem, snapshot.RetryAt, now);
    }

}

/// <summary>ツールチップの1行。<paramref name="ElapsedPercent"/> は枠の時間がどこまで経ったか（縦線の位置）。</summary>
public sealed record ClaudeUsageRow(
    string Name, double Percent, double? ElapsedPercent, string Remaining, string ResetAt, bool IsWarning)
{
    public bool HasElapsed => ElapsedPercent is not null;
}
