using System.Diagnostics;
using System.Windows.Threading;

namespace RoomBox;

/// <summary>追従のずれと、箱の UI スレッドが止まった時間を裏のスレッドで測る。
/// <para>ずれ＝動かしている間の、部屋の縁と箱の縁の間隔が最初からどれだけ変わったか（px）。位置と大きさだけを見るので、
/// 部屋が新しい大きさで描き終えるまでの遅れは入らない（それは画面を撮って見る）。</para></summary>
internal sealed class Meter
{
    private readonly IntPtr _box;
    private volatile IntPtr[] _rooms = [];
    private volatile bool _measuring;
    private long _beat = Stopwatch.GetTimestamp();
    private Native.Rect[] _rest = [];
    private int _samples, _off, _max;
    private long _sum;
    private Native.Rect _start;
    private int _travel;
    private double _offMs, _longestMs;
    private readonly object _gate = new();

    public Meter(IntPtr box, Dispatcher dispatcher)
    {
        _box = box;
        var timer = new DispatcherTimer(DispatcherPriority.Send, dispatcher) { Interval = TimeSpan.FromMilliseconds(15) };
        timer.Tick += (_, _) => Interlocked.Exchange(ref _beat, Stopwatch.GetTimestamp());
        timer.Start();
        Native.timeBeginPeriod(1);
        new Thread(Run) { IsBackground = true, Priority = ThreadPriority.AboveNormal }.Start();
    }

    public void Track(IntPtr[] rooms) => _rooms = rooms;

    public void Begin()
    {
        lock (_gate)
        {
            _rest = Gaps();
            Native.GetWindowRect(_box, out _start);
            _travel = 0;
            (_samples, _off, _max, _sum, _offMs, _longestMs) = (0, 0, 0, 0, 0, 0);
            _measuring = true;
        }
    }

    public void End(Fit fit, bool poll)
    {
        lock (_gate)
        {
            _measuring = false;
            Log.Write("follow", new
            {
                fit = fit.ToString(), poll, boxTravelPx = _travel, samples = _samples, maxPx = _max,
                meanPx = _samples == 0 ? 0 : Math.Round((double)_sum / _samples, 2),
                offPercent = _samples == 0 ? 0 : 100 * _off / _samples, longestOffMs = Math.Round(_longestMs, 1),
            });
        }
    }

    /// <summary>箱の縁から部屋の縁までの間隔。内側の縁（分割の境目）は箱と一緒に動かないので 0 にして除く。</summary>
    private Native.Rect[] Gaps()
    {
        var rooms = _rooms;
        Native.GetWindowRect(_box, out var b);
        var gaps = new Native.Rect[rooms.Length];
        for (var i = 0; i < rooms.Length; i++)
        {
            Native.GetWindowRect(rooms[i], out var r);
            gaps[i] = new(i == 0 ? r.Left - b.Left : 0, r.Top - b.Top, i == rooms.Length - 1 ? b.Right - r.Right : 0, b.Bottom - r.Bottom);
        }
        return gaps;
    }

    private void Run()
    {
        var last = Stopwatch.GetTimestamp();
        var stalled = false;
        while (true)
        {
            Thread.Sleep(1);
            var now = Stopwatch.GetTimestamp();
            var step = (now - last) * 1000.0 / Stopwatch.Frequency;
            last = now;
            var silent = (now - Interlocked.Read(ref _beat)) * 1000.0 / Stopwatch.Frequency;
            if (silent > 200 && !stalled) { stalled = true; Log.Write("box-stalled", new { }); }
            else if (silent < 100 && stalled) { stalled = false; Log.Write("box-resumed", new { }); }
            if (!_measuring) continue;
            lock (_gate)
            {
                if (!_measuring) continue;
                var gaps = Gaps();
                if (gaps.Length != _rest.Length) continue;
                var error = 0;
                for (var i = 0; i < gaps.Length; i++)
                    error = Math.Max(error, Math.Max(
                        Math.Max(Math.Abs(gaps[i].Left - _rest[i].Left), Math.Abs(gaps[i].Top - _rest[i].Top)),
                        Math.Max(Math.Abs(gaps[i].Right - _rest[i].Right), Math.Abs(gaps[i].Bottom - _rest[i].Bottom))));
                Native.GetWindowRect(_box, out var at);
                _travel = Math.Max(_travel, Math.Max(Math.Abs(at.Left - _start.Left), Math.Abs(at.Right - _start.Right)));
                _samples++;
                _sum += error;
                _max = Math.Max(_max, error);
                if (error > 1) { _off++; _offMs += step; _longestMs = Math.Max(_longestMs, _offMs); }
                else _offMs = 0;
            }
        }
    }
}
