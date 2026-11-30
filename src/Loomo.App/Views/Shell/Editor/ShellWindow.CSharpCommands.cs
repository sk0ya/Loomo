using sk0ya.Loomo.CSharp.Editor;
using Editor.Core.Lsp;

namespace sk0ya.Loomo.App.Views;

public partial class ShellWindow
{
    private CSharpEditorCommands? _csharpCommands;
    /// <summary>C# 固有の操作の振り分け（<see cref="CSharpEditorCommands"/>）。</summary>
    private CSharpEditorCommands CSharpCommands => _csharpCommands ??= new(
        () => CSharpRefactoring, ChangeSignatureAsync, this, this);

    private VimEditorControl? ActiveCSharpEditor(VimEditorControl? requested = null)
        => CSharpCommands.ActiveEditor(requested);

    private void ExecuteCSharpEditorCommand(string id, VimEditorControl? requested = null)
        => CSharpCommands.Execute(id, requested);

    private CSharpLspFallbackController? _csharpFallbackController;
    private CSharpLspFallbackController CSharpFallbackController
        => _csharpFallbackController ??= new(
            () => _solutionModel?.Current, FindOpenCSharpEditorTexts, ShowRefactorStatus);

    private Task<LspWorkspaceEdit?> RequestCSharpRenameFallbackAsync(
        string path,
        string source,
        int line,
        int character,
        string newName,
        CancellationToken cancellationToken)
        => CSharpFallbackController.ReportAsync(CSharpFallbackController.RenameAsync(
            path, source, line, character, newName, cancellationToken));

    private Task<LspRange?> RequestCSharpPrepareRenameFallbackAsync(
        string path,
        string source,
        int line,
        int character,
        CancellationToken cancellationToken)
        => CSharpFallbackController.PrepareRenameAsync(path, source, line, character, cancellationToken);

    private Task<(string Uri, int Line, int Column)?> RequestCSharpDefinitionFallbackAsync(
        string path, string source, int line, int character, CancellationToken cancellationToken)
        => CSharpFallbackController.ReportAsync(
            CSharpFallbackController.DefinitionAsync(path, source, line, character, cancellationToken));

    private Task<IReadOnlyList<LspLocation>> RequestCSharpReferencesFallbackAsync(
        string path, string source, int line, int character, CancellationToken cancellationToken)
        => CSharpFallbackController.ReportAsync(
            CSharpFallbackController.ReferencesAsync(path, source, line, character, cancellationToken));

    private Task<IReadOnlyList<LspLocation>> RequestCSharpImplementationsFallbackAsync(
        string path, string source, int line, int character, CancellationToken cancellationToken)
        => CSharpFallbackController.ReportAsync(
            CSharpFallbackController.ImplementationsAsync(path, source, line, character, cancellationToken));

    private Task<IReadOnlyList<LspLocation>> RequestCSharpTypeDefinitionFallbackAsync(
        string path, string source, int line, int character, CancellationToken cancellationToken)
        => CSharpFallbackController.ReportAsync(
            CSharpFallbackController.TypeDefinitionAsync(path, source, line, character, cancellationToken));

    private Task<IReadOnlyList<LspLocation>> RequestCSharpDeclarationFallbackAsync(
        string path, string source, int line, int character, CancellationToken cancellationToken)
        => CSharpFallbackController.ReportAsync(
            CSharpFallbackController.DeclarationAsync(path, source, line, character, cancellationToken));
}
