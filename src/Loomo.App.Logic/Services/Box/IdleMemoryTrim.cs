using System.Windows.Threading;

namespace sk0ya.Loomo.App.Services;

/// <summary>
/// 箱が一段落したら、ヒープを一度だけ片付けて空きを OS へ返す（§31.22）。箱は起動でごみを作ったあとほとんど何も確保しないので、
/// 任せておくと次の GC がいつまでも来ず、起動のときに広げたヒープを抱えたままになる。
/// <para>頼まれてから <paramref name="quiet"/> のあいだ次の頼みが無く、<paramref name="isBusy"/> でもないときに走る。
/// 一覧や設定を開いている最中は、閉じるまで待つ。</para>
/// </summary>
internal sealed class IdleMemoryTrim
{
    private readonly DispatcherTimer _timer;

    public IdleMemoryTrim(TimeSpan quiet, Func<bool> isBusy, Action? collect = null)
    {
        collect ??= Collect;
        _timer = new DispatcherTimer(DispatcherPriority.ApplicationIdle) { Interval = quiet };
        _timer.Tick += (_, _) =>
        {
            if (isBusy())
                return;
            _timer.Stop();
            collect();
        };
    }

    public void Request()
    {
        _timer.Stop();
        _timer.Start();
    }

    private static void Collect()
    {
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
        StartupProfiler.Mark("箱のヒープを片付けた");
    }
}
