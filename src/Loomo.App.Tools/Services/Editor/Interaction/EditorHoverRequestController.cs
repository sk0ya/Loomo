namespace sk0ya.Loomo.App.Services;

/// <summary>hoverの要求順序を管理し、LSPへ問い合わせる。</summary>
internal sealed class EditorHoverRequestController
{
    private long _requestId;

    public long BeginRequest() => Interlocked.Increment(ref _requestId);

    public bool IsCurrent(long requestId)
        => Volatile.Read(ref _requestId) == requestId;

    public async Task<string?> RequestTextAsync(Func<Task<string?>>? requestLsp)
    {
        if (requestLsp is null) return null;
        try
        {
            var value = await requestLsp();
            return string.IsNullOrWhiteSpace(value) ? null : value;
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch
        {
            // LSPが応えないときは「説明が無い」として扱う。
            return null;
        }
    }
}
