using Editor.Core.Lsp;
using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.Core.Tasks;

namespace sk0ya.Loomo.Tests;

/// <summary>問題の集計へ、MSBuild 形式の行（<c>path(line,col): error CODE: msg</c>）を LSP の診断として入れる。
/// テストで問題を並べる近道。</summary>
internal static class ProblemsTestSeed
{
    public static void SeedBuildOutput(this ProblemsViewModel vm, string output)
    {
        var problems = ProblemMatcherEngine.Match(output, [BuiltInProblemMatchers.MsCompile], new ProblemMatchContext("", ""));
        foreach (var file in problems.GroupBy(p => p.FilePath))
            vm.SetLspDiagnostics(new Uri(file.Key).AbsoluteUri, file.Select(p => new LspDiagnostic(
                new LspRange(new LspPosition(p.Line - 1, p.Column - 1), new LspPosition(p.EndLine - 1, p.EndColumn - 1)),
                p.Message, p.Severity == TaskProblemSeverity.Error ? DiagnosticSeverity.Error : DiagnosticSeverity.Warning,
                "build", p.Code)).ToList());
    }
}
