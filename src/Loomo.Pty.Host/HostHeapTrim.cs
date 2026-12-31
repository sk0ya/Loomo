namespace sk0ya.Loomo.Pty.Host;

/// <summary>
/// 出力の取り込みで出たごみを、落ち着いたところで片付けて OS へ返す（§34.17）。ホストは出力が止まるとほとんど何も確保しないので、
/// 任せておくと次の GC がいつまでも来ず、いちばん忙しかったときの大きさのまま何日も居座る（1 万行ためた 4 タブで 159MB のうち
/// 80MB がごみだった）。
/// <para>セッションからの知らせは受けず、確保した量だけを見る：前に片付けてから <see cref="WorthwhileBytes"/> 以上確保していて、
/// 確保が <see cref="Quiet"/> 止まったら 1 回集める。Claude Code が動いている間のように出力が途切れないときも、
/// <see cref="Longest"/> に 1 回は集める。</para>
/// </summary>
internal sealed class HostHeapTrim(Action? collect = null)
{
    /// <summary>これだけ確保するまでは集めない（打鍵のたびに止めない）。</summary>
    internal const long WorthwhileBytes = 4 * 1024 * 1024;
    /// <summary>見回りの間にこれ以下しか確保していなければ、静かと見なす。</summary>
    internal const long IdleBytes = 256 * 1024;
    internal static readonly TimeSpan Quiet = TimeSpan.FromSeconds(5);
    internal static readonly TimeSpan Longest = TimeSpan.FromMinutes(1);

    private readonly Action _collect = collect ?? Collect;
    private long _allocatedAtTrim;
    private long _allocatedLastSeen;
    private DateTime? _trimmedUtc;
    private DateTime _busyUtc;

    /// <summary>見回り。数秒ごとに同じスレッドから呼ぶ。</summary>
    public void Tick() => Tick(DateTime.UtcNow, GC.GetTotalAllocatedBytes());

    internal void Tick(DateTime nowUtc, long allocatedBytes)
    {
        _trimmedUtc ??= nowUtc;
        if (allocatedBytes - _allocatedLastSeen > IdleBytes)
            _busyUtc = nowUtc;
        _allocatedLastSeen = allocatedBytes;
        if (allocatedBytes - _allocatedAtTrim < WorthwhileBytes)
            return;
        if (nowUtc - _busyUtc < Quiet && nowUtc - _trimmedUtc < Longest)
            return;
        _collect();
        _allocatedAtTrim = allocatedBytes;
        _trimmedUtc = nowUtc;
    }

    private static void Collect() =>
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
}
