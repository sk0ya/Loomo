namespace sk0ya.Loomo.App.Services;

/// <summary>
/// 同じ読み込みのうち、いちばん新しい 1 回だけを生かす。次を始めるか <see cref="Cancel"/> すると、前の回の
/// 印が取り消し済みになる——受け手は <c>await</c> のあとで印を見て、取り消されていれば結果を捨てる。
/// </summary>
public sealed class LatestRun
{
    private CancellationTokenSource _current = new();

    /// <summary>いま生きている回の印（待つ前に取っておき、待ったあとで見る）。</summary>
    public CancellationToken Current => _current.Token;

    /// <summary>前の回を捨てて、新しい回を始める。</summary>
    public CancellationToken Next()
    {
        var next = new CancellationTokenSource();
        Interlocked.Exchange(ref _current, next).Cancel();
        return next.Token;
    }

    /// <summary><paramref name="run"/> を始めて<b>から</b>前の回を取り消す。取り消しに時間がかかる仕事（git のプロセスを木ごと
    /// 止めるなど）では、先に取り消すと、待っている側が「次の回は無い」と見て抜けてしまう。</summary>
    public void Start(Action<CancellationToken> run)
    {
        var next = new CancellationTokenSource();
        var previous = Interlocked.Exchange(ref _current, next);
        run(next.Token);
        previous.Cancel();
    }

    /// <summary>走っている回を捨てる（次は始めない）。</summary>
    public void Cancel() => Next();
}
