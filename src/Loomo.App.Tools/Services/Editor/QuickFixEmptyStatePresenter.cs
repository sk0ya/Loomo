using sk0ya.Loomo.Services.Lsp;

namespace sk0ya.Loomo.App.Services;

/// <summary>Quick Fix候補が無い理由を、LSPの準備状態から表示文へ変換する。</summary>
internal static class QuickFixEmptyStatePresenter
{
    internal static string Describe(
        string? filePath,
        LspManagementService management,
        IReadOnlyList<LspServerRuntimeStatus> serverStatuses)
    {
        if (RefactoringRequestController.IsLanguageServerReadyFor(
                filePath, management, serverStatuses) is false)
            return "言語サーバーの準備中です（プロジェクトの読み込みが終わると使えます）";
        return "この位置に適用できる修正はありません";
    }
}
