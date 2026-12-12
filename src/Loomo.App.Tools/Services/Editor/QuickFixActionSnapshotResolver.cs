namespace sk0ya.Loomo.App.Services;

/// <summary>Quick Fix の適用に使う、候補を返した言語サーバー文書の版を解決する。</summary>
internal static class QuickFixActionSnapshotResolver
{
    internal static QuickFixActionSnapshot? Resolve(VimEditorControl control, string text)
        => control.LspDocument is { IsReady: true, IsConnected: true } document &&
           string.Equals(document.Text, text, StringComparison.Ordinal)
            ? new(document.Version)
            : null;
}

internal sealed record QuickFixActionSnapshot(int? LanguageServerVersion);
