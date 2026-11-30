using Editor.Core.Lsp;

namespace sk0ya.Loomo.App.Services;

internal enum EditorDiagnosticOrigin
{
    LanguageServer,
    Compiler,
    StyleCop,
}

internal sealed record EditorDiagnosticEntry(
    EditorDiagnosticOrigin Origin,
    LspDiagnostic Diagnostic);
