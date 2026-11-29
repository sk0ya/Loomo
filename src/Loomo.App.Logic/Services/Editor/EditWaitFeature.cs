using System.Windows.Threading;
using sk0ya.Loomo.Services.ClaudeCode;

namespace sk0ya.Loomo.App.Services;

/// <summary>
/// ターミナルの <c>EDITOR</c> を部屋のエディタにする（<c>code --wait</c> 相当、§38.5）。
/// Claude Code の Ctrl+G（プロンプトを外部エディタで書く）や <c>git commit</c> がファイルを開くと、Loomo のエディタの
/// タブになり、そのタブを閉じたら呼び出し元へ戻る。<c>EDITOR</c>／<c>VISUAL</c> は、Loomo を起動した環境に
/// 既に設定があれば上書きしない（人が選んだエディタが優先）。
/// </summary>
internal sealed class EditWaitFeature(IRoomEditors editors, IRoomPanes panes, Dispatcher dispatcher) : IDisposable
{
    private readonly Dictionary<string, List<TaskCompletionSource>> _waiters = new(StringComparer.OrdinalIgnoreCase);
    private LoomoEditBridge? _bridge;
    private string? _editorShim;

    public void Start()
    {
        try
        {
            _editorShim = LoomoEditBridge.InstallScripts();
            _bridge = new LoomoEditBridge(path => dispatcher.InvokeAsync(() => OpenAndWaitForCloseAsync(path)).Task.Unwrap());
            _bridge.Start();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.WriteLine($"EDITOR の受け口を開けませんでした: {ex.Message}");
            _bridge = null;
        }
    }

    public void Dispose()
    {
        _bridge?.Dispose();
        foreach (var waiters in _waiters.Values)
            foreach (var waiter in waiters)
                waiter.TrySetResult();   // 閉じるなら待っている側を放す（メモ帳へは落ちない。書いた分はディスクにある）
        _waiters.Clear();
    }

    /// <summary>ターミナルへ渡す EDITOR 関係の環境変数を足す。</summary>
    public void AddEnvironment(Dictionary<string, string> environment)
    {
        if (_bridge is null || _editorShim is null)
            return;
        environment["LOOMO_EDIT_PIPE"] = _bridge.PipeName;
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("EDITOR")))
            environment["EDITOR"] = _editorShim;
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("VISUAL")))
            environment["VISUAL"] = _editorShim;
    }

    private async Task OpenAndWaitForCloseAsync(string path)
    {
        var waiter = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!_waiters.TryGetValue(path, out var list))
            _waiters[path] = list = [];
        list.Add(waiter);
        panes.EnsureVisible(PaneKind.Editor);
        await editors.OpenFileAsync(path);
        panes.Focus(PaneKind.Editor);
        if (editors.ActiveTab is { IsRealized: true } tab && FilePathRelations.AreEqual(tab.PeekFilePath ?? "", path))
            tab.Control.ShowStatusMessage("書き終えたら保存してタブを閉じる（:wq）と、呼び出し元（Claude Code・git など）へ戻ります");
        await waiter.Task;
    }

    /// <summary>そのファイルを EDITOR として開いて、閉じるのを待っている呼び出し元（git commit・Claude Code の Ctrl+G）があるか。
    /// あれば、勝手に閉じたり棚へ下げたりしない（閉じると呼び出し元が終わってしまう）。</summary>
    public bool IsWaiting(string path) => _waiters.Keys.Any(waiting => FilePathRelations.AreEqual(waiting, path));

    /// <summary>エディタのタブが閉じた。そのファイルを待っている EDITOR 呼び出しを放す。</summary>
    public void TabClosed(string closedPath)
    {
        if (_waiters.Count == 0)
            return;
        var key = _waiters.Keys.FirstOrDefault(path => FilePathRelations.AreEqual(path, closedPath));
        if (key is null || !_waiters.Remove(key, out var waiters))
            return;
        foreach (var waiter in waiters)
            waiter.TrySetResult();
        // タブを外し終えて次のタブが前に出たあとで、呼び出し元のターミナルへ戻す。
        dispatcher.BeginInvoke(() => panes.Focus(PaneKind.Terminal), DispatcherPriority.Background);
    }
}
