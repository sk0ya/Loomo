using sk0ya.Loomo.Core.Tasks;
using Xunit;

namespace sk0ya.Loomo.Tests;

/// <summary>組み込み problem matcher の照合（MSBuild / tsc / eslint stylish・compact / gcc）、可視ターミナルの折り返しの継ぎ直し、パスの解決。</summary>
public class ProblemMatcherTests
{
    private const string Ws = @"C:\work\app";

    private static ProblemMatchContext Context(string? cwd = null, Func<string, bool>? exists = null)
        => new(Ws, cwd ?? Ws, exists ?? (_ => false));

    // ===== 組み込み matcher =====

    [Fact]
    public void MsCompile_reads_classic_node_prefixed_indented_and_fatal_lines()
    {
        var output = string.Join("\r\n",
            "  復元対象のプロジェクトを決定しています...",
            @"C:\work\app\src\A.cs(12,34): error CS1002: ; expected [C:\work\app\src\App.csproj]",
            @"  3>C:\work\app\src\B.cs(5,1): warning CS0219: The variable 'x' is assigned [C:\work\app\src\App.csproj]",
            @"    C:\work\app\src\C.cs(7,2,7,9): error CS0103: The name 'y' does not exist",
            @"C:\work\app\src\D.cs(1,1): fatal error CS0001: boom",
            "ビルドに失敗しました。",
            @"C:\work\app\src\A.cs(12,34): error CS1002: ; expected [C:\work\app\src\App.csproj]");   // サマリの再掲

        var problems = ProblemMatcherEngine.Match(output, [BuiltInProblemMatchers.MsCompile], Context());

        Assert.Equal(4, problems.Count);
        Assert.Equal(@"C:\work\app\src\A.cs", problems[0].FilePath);
        Assert.Equal("; expected", problems[0].Message);   // 末尾の [proj] は落とす
        Assert.Equal("CS1002", problems[0].Code);
        Assert.Equal(TaskProblemSeverity.Warning, problems[1].Severity);
        Assert.Equal(@"C:\work\app\src\B.cs", problems[1].FilePath);
        Assert.Equal((7, 2, 7, 9), (problems[2].Line, problems[2].Column, problems[2].EndLine, problems[2].EndColumn));
        Assert.Equal(TaskProblemSeverity.Error, problems[3].Severity);
    }

    [Fact]
    public void MsCompile_handles_parentheses_in_path()
    {
        var problem = Assert.Single(ProblemMatcherEngine.Match(
            @"C:\Program Files (x86)\x\A.cs(3,4): error CS1001: Identifier expected",
            [BuiltInProblemMatchers.MsCompile], Context()));

        Assert.Equal(@"C:\Program Files (x86)\x\A.cs", problem.FilePath);
        Assert.Equal((3, 4), (problem.Line, problem.Column));
    }

    [Fact]
    public void Tsc_reads_both_formats_relative_to_task_cwd()
    {
        var output = string.Join("\n",
            "src/a.ts(7,5): error TS2322: Type 'string' is not assignable to type 'number'.",
            "src/b.ts:3:1 - warning TS6133: 'x' is declared but its value is never read.",
            "",
            "Found 2 errors.");

        var problems = ProblemMatcherEngine.Match(output, [BuiltInProblemMatchers.Tsc], Context(cwd: @"C:\work\app\web"));

        Assert.Equal(2, problems.Count);
        Assert.Equal(@"C:\work\app\web\src\a.ts", problems[0].FilePath);
        Assert.Equal("TS2322", problems[0].Code);
        Assert.Equal((7, 5), (problems[0].Line, problems[0].Column));
        Assert.Equal(@"C:\work\app\web\src\b.ts", problems[1].FilePath);
        Assert.Equal(TaskProblemSeverity.Warning, problems[1].Severity);
    }

    [Fact]
    public void EslintStylish_reads_multiline_groups_per_file()
    {
        var output = string.Join("\n",
            "",
            @"C:\work\app\src\a.js",
            "   3:7   error    'x' is assigned a value but never used  no-unused-vars",
            "  10:1   warning  Unexpected console statement            no-console",
            "",
            @"C:\work\app\src\b.js",
            "  1:15  error  Missing semicolon  semi",
            "",
            "✖ 3 problems (2 errors, 1 warning)",
            "  1 error and 0 warnings potentially fixable with the `--fix` option.");

        var problems = ProblemMatcherEngine.Match(output, [BuiltInProblemMatchers.EslintStylish], Context());

        Assert.Equal(3, problems.Count);
        Assert.All(problems.Take(2), p => Assert.Equal(@"C:\work\app\src\a.js", p.FilePath));
        Assert.Equal((3, 7), (problems[0].Line, problems[0].Column));
        Assert.Equal("'x' is assigned a value but never used", problems[0].Message);
        Assert.Equal("no-unused-vars", problems[0].Code);
        Assert.Equal(TaskProblemSeverity.Warning, problems[1].Severity);
        Assert.Equal("no-console", problems[1].Code);
        Assert.Equal(@"C:\work\app\src\b.js", problems[2].FilePath);
        Assert.Equal("semi", problems[2].Code);
    }

    [Fact]
    public void EslintStylish_relative_paths_are_autodetected()
    {
        var output = "src/a.js\n  2:1  error  Bad  rule";
        var problem = Assert.Single(ProblemMatcherEngine.Match(output, [BuiltInProblemMatchers.EslintStylish],
            Context(cwd: @"C:\work\app\web", exists: p => p == @"C:\work\app\web\src\a.js")));

        // 基準（ワークスペース）で見つからず、作業フォルダーで見つかった方を採る。
        Assert.Equal(@"C:\work\app\web\src\a.js", problem.FilePath);
    }

    [Fact]
    public void EslintCompact_reads_line()
    {
        var problem = Assert.Single(ProblemMatcherEngine.Match(
            @"C:\work\app\a.js: line 4, col 2, Warning - Unexpected var (no-var)",
            [BuiltInProblemMatchers.EslintCompact], Context()));

        Assert.Equal((4, 2), (problem.Line, problem.Column));
        Assert.Equal(TaskProblemSeverity.Warning, problem.Severity);
        Assert.Equal("no-var", problem.Code);
        Assert.Equal("Unexpected var", problem.Message);
    }

    [Fact]
    public void Gcc_reads_windows_paths_notes_and_missing_column()
    {
        var output = string.Join("\n",
            @"C:\work\app\src\main.c:12:5: error: 'y' undeclared (first use in this function)",
            "   12 |     y = 1;",
            "      |     ^",
            "src/util.c:3:10: fatal error: missing.h: No such file or directory",
            "src/util.c:8:: warning: unused variable 'z'",
            "src/util.c:9:1: note: declared here");

        var problems = ProblemMatcherEngine.Match(output, [BuiltInProblemMatchers.Gcc], Context());

        Assert.Equal(4, problems.Count);
        Assert.Equal(@"C:\work\app\src\main.c", problems[0].FilePath);
        Assert.Equal((12, 5), (problems[0].Line, problems[0].Column));
        Assert.Null(problems[0].Code);
        Assert.Equal("cpp", problems[0].Owner);
        Assert.Equal(@"C:\work\app\src\util.c", problems[1].FilePath);   // 見つからなければワークスペース基準
        Assert.Equal(TaskProblemSeverity.Error, problems[1].Severity);
        Assert.Equal((8, 1), (problems[2].Line, problems[2].Column));    // 列なし→1
        Assert.Equal(TaskProblemSeverity.Information, problems[3].Severity);
    }

    // ===== 可視ターミナルの折り返し =====

    [Fact]
    public void Soft_wrapped_msbuild_line_is_rejoined()
    {
        const int width = 100;
        var full = @"C:\work\app\src\Very\Deep\Folder\Structure\Component.cs(12,34): error CS1002: ; expected [C:\work\app\src\App.csproj]";
        var rows = new List<string>();
        for (var i = 0; i < full.Length; i += width) rows.Add(full.Substring(i, Math.Min(width, full.Length - i)));
        rows.Add("    0 Warning(s)");
        Assert.Equal(2, rows.Count - 1);

        var problem = Assert.Single(ProblemMatcherEngine.Match(string.Join("\r\n", rows),
            [BuiltInProblemMatchers.MsCompile], Context()));

        Assert.Equal("; expected", problem.Message);
        Assert.Equal(@"C:\work\app\src\Very\Deep\Folder\Structure\Component.cs", problem.FilePath);
    }

    [Fact]
    public void Rejoin_does_not_swallow_next_record_or_indented_line()
    {
        var a = new string('a', 70);
        var lines = new[] { a, "next-record", a, "  indented", a, "tail" };

        var result = ProblemMatcherEngine.RejoinSoftWraps(lines, line => line == "next-record");

        Assert.Equal(new[] { a, "next-record", a, "  indented", a + "tail" }, result);
    }

    [Fact]
    public void Rejoin_skips_narrow_outputs()
    {
        var lines = new[] { "short line", "continues?" };
        Assert.Equal(lines, ProblemMatcherEngine.RejoinSoftWraps(lines, _ => false));
    }
}
