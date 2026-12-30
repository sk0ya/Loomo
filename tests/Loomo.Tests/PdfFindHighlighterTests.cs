using System.Diagnostics;
using sk0ya.Loomo.App.Services;

namespace sk0ya.Loomo.Tests;

/// <summary>PDF の検索語の塗り：中身が載る前に始めた Find（0 件）を始め直す・無駄に始め直さない・最後の語が勝つ。</summary>
public sealed class PdfFindHighlighterTests
{
    private sealed class FakeFind : IPdfFindSession
    {
        public List<string> Started { get; } = new();
        public Func<string, int> Count { get; set; } = _ => 0;
        public Func<string, Task> OnStart { get; set; } = _ => Task.CompletedTask;
        public int MatchCount { get; private set; }

        public async Task StartAsync(string term, bool caseSensitive)
        {
            Started.Add(term);
            await OnStart(term);
            MatchCount = Count(term);
        }

        public void Stop() => MatchCount = 0;
    }

    private long _now;
    private Func<TimeSpan, Task> _delay = _ => Task.CompletedTask;

    private PdfFindHighlighter Create() => new(d => _delay(d), () => _now);

    [Fact]
    public async Task 開いた直後に0件なら_中身が載るまで始め直して塗る()
    {
        var find = new FakeFind();
        find.Count = _ => find.Started.Count >= 3 ? 5 : 0;   // 3 回目で中身が載っている
        using var sut = Create();
        sut.Invalidate();

        await sut.ApplyAsync(find, "needle", false);

        Assert.Equal(3, find.Started.Count);
        Assert.Equal(5, find.MatchCount);
    }

    [Fact]
    public async Task 一致の無いPDFは決まった回数でやめ_次の語からは1回で信じる()
    {
        var find = new FakeFind();
        using var sut = Create();
        sut.Invalidate();

        await sut.ApplyAsync(find, "none", false);
        Assert.Equal(6, find.Started.Count);

        await sut.ApplyAsync(find, "other", false);
        Assert.Equal(7, find.Started.Count);
    }

    [Fact]
    public async Task 時間をかけて0件だった大きなPDFは読み直さない()
    {
        var find = new FakeFind { OnStart = _ => { _now += Stopwatch.Frequency * 10; return Task.CompletedTask; } };
        using var sut = Create();
        sut.Invalidate();

        await sut.ApplyAsync(find, "none", false);

        Assert.Single(find.Started);
    }

    [Fact]
    public async Task 待っている間に語が変わったら古い語では始め直さない()
    {
        var find = new FakeFind { Count = term => term == "new" ? 1 : 0 };
        var waiting = new TaskCompletionSource();
        _delay = _ => waiting.Task;
        using var sut = Create();
        sut.Invalidate();

        var old = sut.ApplyAsync(find, "old", false);
        await sut.ApplyAsync(find, "new", false);
        waiting.SetResult();
        await old;

        Assert.Equal(new[] { "old", "new" }, find.Started);
    }

    [Fact]
    public async Task 待っている間に語を消したら塗り直さない()
    {
        var find = new FakeFind();
        var waiting = new TaskCompletionSource();
        _delay = _ => waiting.Task;
        using var sut = Create();
        sut.Invalidate();

        var old = sut.ApplyAsync(find, "old", false);
        await sut.ApplyAsync(find, "", false);
        waiting.SetResult();
        await old;

        Assert.Equal(new[] { "old" }, find.Started);
    }

    [Fact]
    public async Task 探している間に読み直されたら_同じ語でも始め直す()
    {
        var searching = new TaskCompletionSource();
        var find = new FakeFind { Count = _ => 1 };
        find.OnStart = _ => find.Started.Count == 1 ? searching.Task : Task.CompletedTask;
        using var sut = Create();
        sut.Invalidate();

        var first = sut.ApplyAsync(find, "needle", false);
        sut.Invalidate();
        var second = sut.ApplyAsync(find, "needle", false);
        searching.SetResult();
        await Task.WhenAll(first, second);

        Assert.Equal(2, find.Started.Count);
    }

    [Fact]
    public async Task 探している間に同じ語の要求が重なっても_読み直さない()
    {
        var searching = new TaskCompletionSource();
        var find = new FakeFind { Count = _ => 1, OnStart = _ => searching.Task };
        using var sut = Create();
        sut.Invalidate();

        var first = sut.ApplyAsync(find, "needle", false);
        var second = sut.ApplyAsync(find, "needle", false);
        searching.SetResult();
        await Task.WhenAll(first, second);

        Assert.Single(find.Started);
    }

    [Fact]
    public async Task 片づけた後は始め直さない()
    {
        var find = new FakeFind();
        var waiting = new TaskCompletionSource();
        _delay = _ => waiting.Task;
        var sut = Create();
        sut.Invalidate();

        var running = sut.ApplyAsync(find, "needle", false);
        sut.Dispose();
        waiting.SetResult();
        await running;

        Assert.Single(find.Started);
    }
}
