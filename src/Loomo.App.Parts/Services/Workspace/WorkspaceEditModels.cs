namespace sk0ya.Loomo.App.Services;

/// <summary>WorkspaceEdit の成功・失敗を区別する。成功時の <see cref="HistoryEntry"/> は、その適用だけを
/// 取り消すための手がかり（<see cref="WorkspaceEditTransactionCoordinator.Revert"/>）。記録するものが
/// 無かった適用では null。</summary>
internal readonly record struct WorkspaceEditOutcome(string? Error, object? HistoryEntry = null)
{
    internal static WorkspaceEditOutcome Ok(object? historyEntry = null) => new((string?)null, historyEntry);
    internal static WorkspaceEditOutcome Fail(string error) => new(error);

    internal string? Describe(string what) =>
        Error is { } error ? $"「{what}」を適用できませんでした: {error}" : null;
}

/// <summary>
/// エディタ側で既に書き換え済みの現在文書（編集前後の全文）。適用後の undo/redo の snapshot に使う。
/// </summary>
public sealed record WorkspaceEditCurrentDocument(string Path, string OriginalText, string UpdatedText);
