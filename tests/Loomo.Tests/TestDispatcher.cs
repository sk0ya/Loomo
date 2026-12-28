using System.Runtime.ExceptionServices;
using System.Windows.Threading;

namespace sk0ya.Loomo.Tests;

/// <summary>
/// 本番と同じく、<c>await</c> の続きが UI スレッド（dispatcher）へ順に回る中でテストを走らせる。dispatcher が無いと続きは
/// プールで割り込み、<c>FolderTreeViewModel</c> のように UI スレッドだけで書き換える前提のものを同時に触る——フォルダーを足した
/// 直後のツリーが、足す前の読み込みの続きで上書きされる（2026-12-28 に、プールで 6,775 回中 105 回・dispatcher で 5,885 回中 0 回）。
/// </summary>
internal static class TestDispatcher
{
    public static void Run(Func<Task> body)
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
            var frame = new DispatcherFrame();
            dispatcher.BeginInvoke(new Action(async () =>
            {
                try { await body(); }
                catch (Exception exception) { error = exception; }
                finally { frame.Continue = false; }
            }));
            Dispatcher.PushFrame(frame);
            dispatcher.InvokeShutdown();
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error is not null)
            ExceptionDispatchInfo.Capture(error).Throw();
    }
}
