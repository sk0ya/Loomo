using CommunityToolkit.Mvvm.ComponentModel;
using sk0ya.Loomo.App.Services;

namespace sk0ya.Loomo.App.ViewModels;

/// <summary>この部屋で動いているもの（§24.54）。材料は <see cref="RunningFeature"/> が集めて流し込む。
/// 画面は持たない——全部の部屋のぶんを箱がまとめて見せる（<see cref="RunningBoardViewModel"/>）。</summary>
public sealed partial class RunningViewModel : ObservableObject
{
    /// <summary>「あとで」に回した行（鍵 → その時点の状態の鍵・§24.71）。保存はしない。</summary>
    private readonly Dictionary<string, string> _snoozed = new(StringComparer.Ordinal);

    /// <summary>開始時刻を持たない行を最初に見た時刻。経過はここから数える。</summary>
    private readonly Dictionary<string, DateTime> _firstSeen = new(StringComparer.Ordinal);

    /// <summary>最後に渡された一覧（「あとで」を切り替えたときに並べ直すため）。</summary>
    private IReadOnlyList<RunningEntry> _lastEntries = [];

    /// <summary>並べ終えた一覧（あなたの番 → 実行中 → あとで）。</summary>
    public IReadOnlyList<RunningEntry> Entries { get; private set; } = [];

    /// <summary>箱のタブに出す人の番の数（§21.6.1）。「あとで」と、もう見た「返事待ちかも」は除く。</summary>
    [ObservableProperty] private int _tabAttentionCount;

    /// <summary>作業中の Claude Code が居る（箱のタブの印・§21.6.1）。</summary>
    [ObservableProperty] private bool _isClaudeWorking;

    /// <summary>引き直した一覧を入れる。中身が同じなら何も知らせない。</summary>
    public void Apply(IReadOnlyList<RunningEntry> entries, DateTime nowUtc)
    {
        _lastEntries = entries;
        foreach (var gone in _firstSeen.Keys.Where(k => entries.All(e => e.Key != k)).ToList())
            _firstSeen.Remove(gone);
        var next = RunningEntries.ApplySnooze(entries, _snoozed)
            .Select(e => e.SinceUtc is null ? e with { SinceUtc = FirstSeen(e.Key, nowUtc) } : e)
            .ToList();
        if (next.SequenceEqual(Entries))
            return;
        Entries = next;
        TabAttentionCount = next.Count(e => e is { Tone: RunningEntryTone.Attention, IsSeen: false });
        IsClaudeWorking = next.Any(e => e is { Kind: RunningEntryKind.Claude, CanStop: true, Tone: RunningEntryTone.Normal });
        OnPropertyChanged(nameof(Entries));
    }

    private DateTime FirstSeen(string key, DateTime nowUtc)
        => _firstSeen.TryGetValue(key, out var at) ? at : _firstSeen[key] = nowUtc;

    /// <summary>「あとで」に回す。いまの状態を覚え、それが変わったら自動で戻す。</summary>
    public void Snooze(string key)
    {
        if (_lastEntries.FirstOrDefault(e => e.Key == key) is not { } entry)
            return;
        _snoozed[key] = RunningEntries.SnoozeSignature(entry);
        Apply(_lastEntries, DateTime.UtcNow);
    }

    public void Unsnooze(string key)
    {
        if (_snoozed.Remove(key))
            Apply(_lastEntries, DateTime.UtcNow);
    }
}
