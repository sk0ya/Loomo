using System;
using System.Diagnostics;
using System.Threading;

namespace sk0ya.Loomo.Services.Terminal;

/// <summary>
/// 1 つのタブを前に出した直後のスクロールが遅れたとき、どこで遅れたかを <see cref="TerminalTraceLog"/> へ残す（設計 §34.14）。
/// 前に出してから <see cref="WatchMs"/> の間のホイールだけを見て、<see cref="SlowMs"/> 以上かかった所があるときだけ書く。測るのは 3 つ：
/// <list type="bullet">
/// <item><b>late</b>：ホイールが起きてから Loomo が受け取るまで（UI スレッドが塞がっていると延びる）。</item>
/// <item><b>reply</b>：マウス報告をアプリへ送ってから、画面を描き直すひとかたまりが返るまで（アプリか常駐ホストが遅いと延びる）。</item>
/// <item><b>draw</b>：それが届いてから描き終えるまで（描画か UI スレッドが遅いと延びる）。</item>
/// </list>
/// 受け取りは UI、送りは書き手、出力は読み手のスレッドから呼ばれる。
/// </summary>
/// <param name="afterDraw">渡した処理を、いま届いた出力を描き終えた後に UI スレッドで呼ぶ。</param>
public sealed class TerminalScrollTrace(Guid tab, TerminalTraceLog log, Action<Action> afterDraw)
{
    internal const long WatchMs = 10_000;
    internal const long SlowMs = 300;
    /// <summary>これ以上の文字が一度に届いたら、スクロールの描き直しとみなす。Claude Code の実測で、作業中の印だけの描き直しは
    /// 140 文字まで、1 目盛りのスクロールは 1,600 文字以上。</summary>
    internal const int RedrawLength = 600;
    private const long LateCooldownMs = 1_000;

    private readonly object _gate = new();
    private long? _shown;
    private long _nextLate;
    // 返事を待っているホイール（同じ向きの続き）。
    private bool _waiting;
    private byte _direction;
    private long _first, _last;
    private int _wheels;
    private long _pool;   // 待つ間に見た、スレッドプールの待ち行列の最大（裏の仕事が立て込んでいたか）

    private static long Now => Stopwatch.GetTimestamp() * 1000 / Stopwatch.Frequency;

    /// <summary>タブが見えるようになった。</summary>
    public void Shown() => Shown(Now);
    /// <summary>ホイールを受け取った。<paramref name="lateMs"/> は起きてから届くまで。</summary>
    public void WheelArrived(long lateMs) => WheelArrived(lateMs, Now);
    /// <summary>端末へ入力を送る。ホイールの報告（SGR の 64・65）だけを見る。</summary>
    internal void Sent(ReadOnlySpan<byte> input) => Sent(input, Now);
    /// <summary>出力がひとかたまり届いた。中身は受け取らない。</summary>
    internal void Output(int length) => Output(length, Now, () => Now);

    internal void Shown(long now)
    {
        lock (_gate)
        {
            _shown = now;
            _waiting = false;
        }
    }

    internal void WheelArrived(long lateMs, long now)
    {
        lock (_gate)
        {
            if (lateMs < SlowMs || now < _nextLate || SinceShown(now - lateMs) is not { } since) return;
            _nextLate = now + LateCooldownMs;   // 溜まった分が続けて届くので、いちばん待った先頭だけ
            log.Scroll(tab, "scroll-late", since, late: lateMs);
        }
    }

    internal void Sent(ReadOnlySpan<byte> input, long now)
    {
        if (!input.StartsWith("\e[<64;"u8) && !input.StartsWith("\e[<65;"u8)) return;
        lock (_gate)
        {
            GiveUpIfOld(now);
            // 端まで来て返事の無い回転の後に逆へ回したら、そこから測り直す。
            if (!_waiting || _direction != input[4])
            {
                if (SinceShown(now) is null) return;
                _waiting = true;
                _direction = input[4];
                _first = now;
                _wheels = 0;
                _pool = 0;
            }
            _last = now;
            _pool = Math.Max(_pool, ThreadPool.PendingWorkItemCount);
            _wheels++;
        }
    }

    internal void Output(int length, long now, Func<long> clock)
    {
        long since, reply, sinceLast, pool;
        int wheels;
        lock (_gate)
        {
            if (!_waiting) return;
            _pool = Math.Max(_pool, ThreadPool.PendingWorkItemCount);
            if (length < RedrawLength)
            {
                GiveUpIfOld(now);
                return;
            }
            _waiting = false;
            since = SinceShown(_first) ?? 0;
            (reply, sinceLast, wheels, pool) = (now - _first, now - _last, _wheels, _pool);
        }
        afterDraw(() =>
        {
            var draw = clock() - now;
            if (reply >= SlowMs || draw >= SlowMs)
                log.Scroll(tab, "scroll", since, reply: reply, sinceLast: sinceLast, wheels: wheels, draw: draw, pool: pool);
        });
    }

    /// <summary>返事が来ないまま見張りの長さを過ぎた（会話の端で動かなかったときもここへ来る）。</summary>
    private void GiveUpIfOld(long now)
    {
        if (!_waiting || now - _first < WatchMs) return;
        _waiting = false;
        log.Scroll(tab, "scroll-no-reply", SinceShown(_first) ?? 0, sinceLast: now - _last, wheels: _wheels, pool: _pool);
    }

    private long? SinceShown(long time)
        => _shown is { } shown && time - shown is >= 0 and <= WatchMs ? time - shown : null;
}
