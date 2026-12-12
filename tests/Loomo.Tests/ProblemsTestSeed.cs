using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.Core.Tasks;

namespace sk0ya.Loomo.Tests;

/// <summary>問題の集計へ、MSBuild 形式の出力（<c>path(line,col): error CODE: msg</c>）をタスクの問題として入れる。
/// テストで問題を並べる近道（タスクの <c>$msCompile</c> と同じ読み方）。</summary>
internal static class ProblemsTestSeed
{
    public static void SeedBuildOutput(this ProblemsViewModel vm, string output, string? baseDir = null, string taskKey = "build")
        => vm.SetTaskProblems(taskKey, ProblemMatcherEngine.Match(
            output, [BuiltInProblemMatchers.MsCompile],
            new ProblemMatchContext(baseDir ?? "", baseDir ?? ""), rejoinSoftWraps: false));
}
