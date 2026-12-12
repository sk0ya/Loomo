using System.Diagnostics;
using Editor.Core.Lsp;

namespace sk0ya.Loomo.App.Services;

/// <summary>Quick Fix 候補を、いまの本文と同じ版の言語サーバー文書へ問い合わせる。</summary>
internal static class QuickFixRequestController
{
    internal static async Task<IReadOnlyList<LspCodeAction>> RequestAsync(
        VimEditorControl control,
        LspRange range,
        TimeSpan timeout,
        Action<string> log)
    {
        var filePath = control.FilePath ?? "(unknown)";
        var source = control.Text;
        log($"quickfix start file={filePath} range={range.Start.Line}:{range.Start.Character}-{range.End.Line}:{range.End.Character}");
        if (control.LspDocument is not { IsReady: true, IsConnected: true } lspDocument ||
            !string.Equals(lspDocument.Text, source, StringComparison.Ordinal))
            return [];

        IReadOnlyList<LspCodeAction> actions = [];
        var currentLspVersion = lspDocument.Version;
        using var cts = new CancellationTokenSource(timeout);
        var lspClock = Stopwatch.StartNew();
        try
        {
            actions = await lspDocument.RequestCodeActionsAsync(
                range, [LspCodeActionKinds.QuickFix], cts.Token);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { log($"quickfix lsp error file={filePath} message={ex.Message}"); }
        finally
        {
            log($"quickfix lsp file={filePath} elapsed={lspClock.ElapsedMilliseconds}ms actions={actions.Count}");
        }
        // 待っている間に本文や文書が変わっていたら、古い候補を出さない。
        if (!string.Equals(control.Text, source, StringComparison.Ordinal) ||
            lspDocument.Version != currentLspVersion || !ReferenceEquals(control.LspDocument, lspDocument))
            return [];
        return actions;
    }
}
