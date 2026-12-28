using sk0ya.Loomo.Services.ClaudeCode;

namespace sk0ya.Loomo.App.Services;

/// <summary>
/// ターンの終わりの返事を読み、書き出し（§24.122）と、人の答えを待っているか（§38.12）を <see cref="PaneActivityTracker"/> に覚えさせる。
/// 書き出しはすぐ、判定は数秒あとに届く。その間に次の頼みごと・次のターン・終了が来たら捨てる。UI スレッドで使う。
/// </summary>
/// <param name="judge">返事の全文 → 人が答える問い（要らなければ null）。</param>
internal sealed class ClaudeReplyReader(
    PaneActivityTracker tracker, Func<Guid, bool> tabExists, Func<string, CancellationToken, Task<string?>> judge) : IDisposable
{
    private readonly Dictionary<Guid, CancellationTokenSource> _reading = new();

    /// <summary>そのタブの返事の書き出しか、答えを待っているかが変わった。</summary>
    public event Action<Guid>? Changed;

    /// <summary>ターンが終わった。フックの入力に本文があればそれを、無ければ記録の末尾を読む。</summary>
    public async Task ReadAsync(Guid tabId, string? message, string? transcriptPath)
    {
        Cancel(tabId);
        var source = _reading[tabId] = new CancellationTokenSource();
        var cancel = source.Token;
        try
        {
            var (text, preview) = await Task.Run(() =>
            {
                var read = ClaudeLastReply.ReadText(message, transcriptPath);
                return (read, ClaudeLastReply.FromText(read));
            }, cancel);
            if (cancel.IsCancellationRequested || !tabExists(tabId))
                return;
            if (tracker.SetAgentReply(tabId, preview))
                Changed?.Invoke(tabId);
            if (text is null || preview is null)
                return;
            var question = await judge(text, cancel);
            // claude を抜けると見張りが返事を消す。遅れて届いた判定で生き返らせない。
            if (question is null || cancel.IsCancellationRequested || !tabExists(tabId) || tracker.AgentReplyOf(tabId) != preview)
                return;
            if (tracker.SetAgentReply(tabId, preview with { Question = question }))
                Changed?.Invoke(tabId);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            // 判じられなくても「終わった」までは出ている。
            System.Diagnostics.Trace.WriteLine($"Claude の返事を読めませんでした: {ex.Message}");
        }
        finally
        {
            if (_reading.TryGetValue(tabId, out var current) && current == source)
                _reading.Remove(tabId);
            source.Dispose();
        }
    }

    /// <summary>次の頼みごと・別の会話：覚えている返事を消し、読みかけも止める。</summary>
    public void Forget(Guid tabId)
    {
        Cancel(tabId);
        if (tracker.SetAgentReply(tabId, null))
            Changed?.Invoke(tabId);
    }

    public void Dispose()
    {
        foreach (var tabId in _reading.Keys.ToList())
            Cancel(tabId);
    }

    private void Cancel(Guid tabId)
    {
        if (_reading.Remove(tabId, out var source))
            source.Cancel();
    }
}
