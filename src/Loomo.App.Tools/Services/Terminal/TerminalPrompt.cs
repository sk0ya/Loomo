namespace sk0ya.Loomo.App.Services;

/// <summary>ターミナルのタブのシェルの様子を待つ。</summary>
internal static class TerminalPrompt
{
    /// <summary>シェル統合の最初のプロンプト（OSC 133;A）を待つ。シェル統合が無いシェルでは来ないので時間で諦める。</summary>
    public static async Task<bool> WaitForFirstAsync(TerminalTab tab, TimeSpan timeout)
    {
        var ready = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnActivity(object? sender, ShellCommandActivityEventArgs e)
        {
            if (e.Phase == ShellCommandPhase.PromptStart)
                ready.TrySetResult(true);
        }
        tab.View.ShellCommandActivity += OnActivity;
        try
        {
            var finished = await Task.WhenAny(ready.Task, Task.Delay(timeout));
            return finished == ready.Task;
        }
        finally
        {
            tab.View.ShellCommandActivity -= OnActivity;
        }
    }
}
