using System.Diagnostics;

namespace sk0ya.Loomo.App.Services;

/// <summary>PDF の中を探す口（<see cref="CoreWebView2.Find"/> の、ここで使う分だけ）。</summary>
internal interface IPdfFindSession
{
    /// <summary>見つかっている一致の数。</summary>
    int MatchCount { get; }
    Task StartAsync(string term, bool caseSensitive);
    void Stop();
}

/// <summary>
/// PDF の中の検索語を塗る。PDF は Chromium 内蔵ビューアの中身でページスクリプトが届かないので、
/// WebView2 の Find API（＝Ctrl+F と同じページ内検索）を既定 UI 非表示で使う。表示面（本体ペイン・切り離した複製）
/// ごとに1つ持つ。
/// <para>
/// <see cref="CoreWebView2Find.StartAsync"/> は非同期なので、打鍵ごとの呼び出しが追い越し合うと「消したはずの語が
/// 塗られたまま」になる——ゲートで直列化し、適用済みの条件と同じ要求は捨てて、最後の要求が必ず勝つようにする。
/// ページを読み直すと Find のセッションも消えるので、そのときは <see cref="Invalidate"/> で適用済みを忘れること。
/// </para>
/// <para>
/// <b>NavigationCompleted の時点では PDF の中身がまだ無い</b>：そこで始めた Find は 0 件で終わり、中身が載っても
/// 数え直さない（実測 2026-12-30。0.2 秒後に始め直すと見つかる）。中身が載った合図は無いので、読み直した後の Find が
/// 0 件なら間を空けて始め直す。一致が出たときと、Find に時間がかかったとき（＝中身を読んだうえで 0 件。1000 ページで
/// 約 10 秒）はそこで終える——一致の無い大きな PDF を何度も読ませない。
/// </para>
/// </summary>
internal sealed class PdfFindHighlighter : IDisposable
{
    /// <summary>早すぎた Find は 0.1 秒以内に 0 件で返る。これより長ければ中身を読んでいる。</summary>
    private static readonly TimeSpan ReadThreshold = TimeSpan.FromMilliseconds(800);

    private static readonly TimeSpan[] RetryDelays =
    [
        TimeSpan.FromMilliseconds(150), TimeSpan.FromMilliseconds(300), TimeSpan.FromMilliseconds(600),
        TimeSpan.FromMilliseconds(1200), TimeSpan.FromMilliseconds(2400),
    ];

    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Func<TimeSpan, Task> _delay;
    private readonly Func<long> _timestamp;
    private string? _appliedTerm;          // 今の文書へ実際に適用済みの条件（null＝不明・未適用）
    private bool _appliedCaseSensitive;
    private bool _documentReady;           // 今の文書の中身が載ったと分かっている（0 件を信じてよい）
    private int _document;                 // 今の文書の番号（読み直すたびに進む）
    private int _request;                  // 最後の要求の番号（やり直しは、次の要求か読み直しが来たらやめる）

    public PdfFindHighlighter() : this(Task.Delay, Stopwatch.GetTimestamp) { }

    /// <summary>待ち方と時計を差し替える（テスト用）。</summary>
    internal PdfFindHighlighter(Func<TimeSpan, Task> delay, Func<long> timestamp)
    {
        _delay = delay;
        _timestamp = timestamp;
    }

    /// <summary>適用済みの条件を忘れる（ページを読み直した後。次の <see cref="ApplyAsync(CoreWebView2, string, bool)"/> は必ず適用し直す）。</summary>
    public void Invalidate()
    {
        _document++;
        _request++;
        _appliedTerm = null;
        _documentReady = false;
    }

    /// <summary>塗る語を合わせる（空なら消す）。Find API はリテラル検索なので、正規表現の語は呼び元が空にして渡すこと。</summary>
    public Task ApplyAsync(CoreWebView2 core, string term, bool caseSensitive)
        => ApplyAsync(new WebViewFindSession(core), term, caseSensitive);

    internal async Task ApplyAsync(IPdfFindSession find, string term, bool caseSensitive)
    {
        var request = ++_request;
        await ApplyOnceAsync(find, term, caseSensitive, request);
        if (term.Length == 0)
            return;

        foreach (var delay in RetryDelays)
        {
            if (_documentReady || request != _request)
                return;
            await _delay(delay);
            if (_documentReady || request != _request)
                return;
            _appliedTerm = null;   // 同じ条件でも始め直す
            await ApplyOnceAsync(find, term, caseSensitive, request);
        }
        if (request == _request)
            _documentReady = true;   // これだけ待って 0 件なら、一致が無い PDF（画像だけのスキャンなど）とみなす
    }

    private async Task ApplyOnceAsync(IPdfFindSession find, string term, bool caseSensitive, int request)
    {
        await _gate.WaitAsync();
        try
        {
            if (request != _request)
                return;   // 待っている間に次の要求が来た
            if (_appliedTerm == term && (term.Length == 0 || _appliedCaseSensitive == caseSensitive))
                return;
            find.Stop();   // セッションが無ければ何もしない（API 仕様）。続けて Start すると前の続きになるので、いつも止めてから始める
            if (term.Length == 0)
            {
                _appliedTerm = "";
                return;
            }
            var document = _document;
            var started = _timestamp();
            await find.StartAsync(term, caseSensitive);
            if (document != _document)
                return;   // 探している間に読み直された：前の文書の結果は覚えない
            _appliedTerm = term;
            _appliedCaseSensitive = caseSensitive;
            if (find.MatchCount > 0 || Stopwatch.GetElapsedTime(started, _timestamp()) >= ReadThreshold)
                _documentReady = true;
        }
        catch
        {
            // Find API 非対応のランタイム等：塗られないだけ。適用済みは不明になるので次回やり直す。
            _appliedTerm = null;
        }
        finally
        {
            _gate.Release();
        }
    }

    public void Dispose()
    {
        _request++;   // 待っているやり直しを止める
        _gate.Dispose();
    }

    private sealed class WebViewFindSession(CoreWebView2 core) : IPdfFindSession
    {
        public int MatchCount => core.Find.MatchCount;

        public void Stop() => core.Find.Stop();

        public async Task StartAsync(string term, bool caseSensitive)
        {
            var options = core.Environment.CreateFindOptions();
            options.FindTerm = term;
            options.IsCaseSensitive = caseSensitive;
            options.ShouldHighlightAllMatches = true;
            options.SuppressDefaultFindDialog = true;   // 自前の検索の画面があるので既定の検索バーは出さない
            await core.Find.StartAsync(options);
        }
    }
}
