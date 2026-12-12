using Editor.Core.Lsp;
using sk0ya.Loomo.Services.Lsp;
using sk0ya.Loomo.Services.Refactoring;

namespace sk0ya.Loomo.App.Services;

/// <summary>リファクタリングメニューの LSP 候補を取得する。</summary>
internal static class RefactoringRequestController
{
    internal static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(10);

    internal static string NoActionsMessage(
        string? filePath,
        LspManagementService management,
        IReadOnlyList<LspServerRuntimeStatus> serverStatuses)
        => IsLanguageServerReadyFor(filePath, management, serverStatuses) is false
            ? "言語サーバーの準備中です（プロジェクトの読み込みが終わると使えます）"
            : "候補がありません（言語サーバーの解析が終わっていない可能性があります）";

    internal static bool? IsLanguageServerReadyFor(
        string? filePath,
        LspManagementService management,
        IReadOnlyList<LspServerRuntimeStatus> serverStatuses)
    {
        if (string.IsNullOrEmpty(filePath)) return null;
        var extension = LspExtensions.NormalizeExt(Path.GetExtension(filePath));
        if (extension.Length == 0 || management.ResolveServerFor(extension) is not { } server)
            return null;

        var executableName = Path.GetFileNameWithoutExtension(server.Executable);
        var statuses = serverStatuses.Where(status => string.Equals(
            Path.GetFileNameWithoutExtension(status.Executable), executableName,
            StringComparison.OrdinalIgnoreCase));
        var matchingStatus = false;
        var ready = false;
        foreach (var status in statuses)
        {
            matchingStatus = true;
            ready |= status.State == LspServerRuntimeState.Ready;
        }
        return matchingStatus ? ready : null;
    }

    internal static async Task<IReadOnlyList<LspCodeAction>> RequestRefactoringsAsync(
        ILspDocument? document, LspRange? selection, int line, int column)
    {
        if (document is not { IsConnected: true }) return [];
        var range = selection ?? new LspRange(new LspPosition(line, column), new LspPosition(line, column));
        using var cts = new CancellationTokenSource(RequestTimeout);
        try { return await document.RequestCodeActionsAsync(range, RefactoringMenu.RequestKinds, cts.Token); }
        catch { return []; }
    }
}
