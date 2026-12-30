using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using sk0ya.Loomo.Core.Files;
using sk0ya.Loomo.Core.Settings;

namespace sk0ya.Loomo.App.Services;

/// <summary>
/// 出自（§43）の項目を押した回数を日別に数える記録。§43.6 の「測り直し」のための記録点で、
/// 入れてから 2 週間後に「使われているか」を数字で見るために置く（機能そのものの動きには関わらない）。
/// ワークスペースをまたぐ使い方の記録なので、アプリ単位の 1 ファイル（<c>%APPDATA%/Loomo/provenance-usage.json</c>）に持つ。
/// 鍵は押した項目の名前：<c>request.show</c>（頼みごとの本文を出す）・<c>request.places</c>（この頼みごとで変わった場所）・
/// <c>request.copy</c>（全文のコピー）・<c>request.resume</c>（会話の再開）・<c>request.diff</c>・<c>places.jump</c>（場所へ跳ぶ）。
/// 行は「鍵 × 日（ローカルの日付）」で 1 つ。<see cref="MaxDays"/> より古い日の行は保存時に落とす。
/// </summary>
public sealed class ProvenanceUsageLog
{
    /// <summary>覚えておく日数。これより古い日の行は保存時に落とす。</summary>
    public const int MaxDays = 120;

    private const string DayFormat = "yyyy-MM-dd";

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private readonly string? _filePath;
    private readonly Func<DateTime> _now;
    private readonly object _saveGate = new();
    private Task _saving = Task.CompletedTask;
    private List<Entry> _entries;

    /// <summary>ある日にある項目を押した回数。<paramref name="Day"/> は "yyyy-MM-dd"（ローカルの日付）。</summary>
    public sealed record Entry(string Key, string Day, int Count);

    /// <param name="filePath">保存先。null なら保存しない（テスト用）。</param>
    /// <param name="now">ローカル時刻。既定は <see cref="DateTime.Now"/>。</param>
    public ProvenanceUsageLog(string? filePath, Func<DateTime>? now = null)
    {
        _filePath = filePath;
        _now = now ?? (() => DateTime.Now);
        _entries = Load(filePath);
    }

    public static string DefaultPath() => Path.Combine(
        LoomoDataPaths.Roaming, "provenance-usage.json");

    public IReadOnlyList<Entry> Entries => _entries;

    /// <summary>今日のその鍵の回数を 1 増やす（無ければ行を足す）。空の鍵は無視する。保存は背景で行う。</summary>
    public void Record(string key)
    {
        if (string.IsNullOrEmpty(key)) return;
        var today = _now().Date;
        _entries = Counted(_entries, key, today);
        Save(entries => Counted(entries, key, today));
    }

    private static List<Entry> Counted(List<Entry> entries, string key, DateTime today)
    {
        var day = DayOf(today);
        var oldest = DayOf(today.AddDays(-MaxDays));
        var previous = entries.FirstOrDefault(e => e.Key == key && e.Day == day);
        var next = new List<Entry>(entries.Count + 1);
        foreach (var entry in entries)
        {
            // "yyyy-MM-dd" は文字列の順がそのまま日付の順。
            if (string.CompareOrdinal(entry.Day, oldest) < 0) continue;
            next.Add(ReferenceEquals(entry, previous) ? entry with { Count = entry.Count + 1 } : entry);
        }
        if (previous is null) next.Add(new Entry(key, day, 1));
        return next;
    }

    /// <summary>その鍵の全日の合計。</summary>
    public int CountOf(string key) => _entries.Where(e => e.Key == key).Sum(e => e.Count);

    private static string DayOf(DateTime date) => date.ToString(DayFormat, CultureInfo.InvariantCulture);

    /// <summary>同じ 1 回をファイルのいまの中身へも足す（別の Loomo の記録を消さない）。押すたびの書き込みは UI スレッドで待たない。</summary>
    private void Save(Func<List<Entry>, List<Entry>> change)
    {
        if (_filePath is not { } path) return;
        lock (_saveGate)
            _saving = _saving.ContinueWith(_ =>
            {
                try { ExclusiveFile.Update(path, current => JsonSerializer.Serialize(change(Parse(current)), JsonOptions)); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }, TaskScheduler.Default);
    }

    private static List<Entry> Load(string? path)
    {
        try { return Parse(path is null ? null : ExclusiveFile.Read(path)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return new List<Entry>(); }
    }

    private static List<Entry> Parse(string? json)
    {
        if (json is null) return new List<Entry>();
        try
        {
            return (JsonSerializer.Deserialize<List<Entry>>(json, JsonOptions) ?? new List<Entry>())
                .Where(e => e is not null && !string.IsNullOrEmpty(e.Key) && IsDay(e.Day) && e.Count > 0)
                .ToList();
        }
        catch (JsonException) { return new List<Entry>(); }
    }

    private static bool IsDay(string? day)
        => DateTime.TryParseExact(day, DayFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out _);
}
