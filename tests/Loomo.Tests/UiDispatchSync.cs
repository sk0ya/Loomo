using System.Windows;
using System.Windows.Threading;

namespace sk0ya.Loomo.Tests;

/// <summary><c>UiDispatch.Post</c> が送った処理を待つ。
/// <para><c>UiDispatch.Post</c> は、プロセスに WPF の <see cref="Application"/> が在ってそのディスパッチャが別スレッドで回っていると、
/// その場で実行せずに <c>BeginInvoke</c> で送る。テストは並列に走るので、別のテストが STA ホストを立てている瞬間だけ
/// 処理が後回しになり、直後の Assert が前の状態を見て時々落ちる（2026-12-13：
/// <c>GitCompareByRepositoryTests</c> で 3 回に 1 回）。<c>UiDispatch.Post</c> の後で状態を読むテストは、読む前にこれを呼ぶ。</para></summary>
internal static class UiDispatchSync
{
    public static void Flush()
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.HasShutdownStarted || dispatcher.HasShutdownFinished || dispatcher.CheckAccess())
            return; // UiDispatch.Post はその場で実行している
        try
        {
            // 送られた処理（既定の優先度）より低い優先度で空の処理を待てば、先に送られたものは済んでいる。
            dispatcher.Invoke(static () => { }, DispatcherPriority.Background, CancellationToken.None, TimeSpan.FromSeconds(10));
        }
        catch (OperationCanceledException)
        {
            // 待っている間にディスパッチャが畳まれた。送られた処理はもう走らない——後の Assert がそれを報告する。
        }
    }
}
