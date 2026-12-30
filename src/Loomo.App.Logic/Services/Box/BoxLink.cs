namespace sk0ya.Loomo.App.Services;

/// <summary>部屋から箱への送り口。知らせは送った順に届ける（全画面の始めと終わりが入れ替わらない）。どのスレッドからでも呼べる。</summary>
internal sealed class BoxLink(int box)
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(4);
    private readonly object _gate = new();
    private Task _tail = Task.CompletedTask;

    public int ProcessId => box;

    /// <summary>知らせる。答えは待たない（箱が居なくなっていれば捨てる）。</summary>
    public void Tell(string op, string? payload = null)
    {
        lock (_gate)
            _tail = _tail.ContinueWith(_ => AskAsync(op, payload), TaskScheduler.Default).Unwrap();
    }

    public Task<InstanceRelay.Reply?> AskAsync(string op, string? payload = null, TimeSpan? timeout = null)
        => InstanceRelay.SendAsync(InstanceRelay.PipeName(box), new InstanceRelay.Message(op, Payload: payload), timeout ?? Timeout);

    /// <summary>窓を出す前に、置く場所を聞く。箱の支度が終わるまで待つ。答えが無ければ null（ふつうの窓として開く）。</summary>
    public RoomPlace? AskPlace()
        => BoxOps.Read<RoomPlace>(Task.Run(() => AskAsync(BoxOps.Place,
            Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture), TimeSpan.FromSeconds(25))).GetAwaiter().GetResult()?.Payload);
}
