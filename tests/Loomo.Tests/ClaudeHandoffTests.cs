using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.App.ViewModels;
using Xunit;

namespace sk0ya.Loomo.Tests;

/// <summary>問題・失敗したテスト・Git・Diff の一覧から Claude Code へ渡すもの（§24.112）の組み立て。</summary>
public class ClaudeHandoffTests
{
    private const string Cwd = @"C:\w\app";

    [Fact]
    public void 問題はその行の参照に文面を続ける()
    {
        var problem = new ProblemItemViewModel(@"C:\w\app\src\Main.cs", 42, 5, ProblemSeverity.Error,
            "CS0103", "名前 'x' は現在のコンテキストに存在しません。");

        var input = ClaudeHandoffInput.Compose(ClaudeHandoffRequests.ForProblem(problem), Cwd);

        Assert.Equal("@src/Main.cs#L42 CS0103: 名前 'x' は現在のコンテキストに存在しません。 ", input);
        Assert.Equal("Main.cs:42", problem.HandoffLabel);
    }

    [Fact]
    public void 複数行にまたがる問題は範囲にし文面の改行は畳む()
    {
        var problem = new ProblemItemViewModel(@"C:\w\app\src\Main.cs", 10, 1, ProblemSeverity.Warning,
            "lint", "一行目\r\n  二行目", endLine1: 12, hasCode: false);

        Assert.Equal("@src/Main.cs#L10-12 一行目 二行目 ",
            ClaudeHandoffInput.Compose(ClaudeHandoffRequests.ForProblem(problem), Cwd));
    }

    [Fact]
    public void ファイルは参照を並べ同じものは一度だけ()
    {
        var request = new ClaudeHandoffRequest([
            new ClaudeHandoffLocation(@"C:\w\app\a.cs"),
            new ClaudeHandoffLocation(@"C:\w\app\b c.cs"),
            new ClaudeHandoffLocation(@"C:\w\app\a.cs"),
            new ClaudeHandoffLocation(@"D:\other\x.cs"),
        ]);

        Assert.Equal("@a.cs @\"b c.cs\" @D:/other/x.cs ", ClaudeHandoffInput.Compose(request, Cwd).Replace('\\', '/'));
    }

    [Fact]
    public void 失敗したテストは名前と場所とメッセージを文書にする()
    {
        var test = new TestItemViewModel("App.Tests.ShellTests.Opens(1)")
        {
            DeclarationPath = @"C:\w\app\tests\ShellTests.cs",
            DeclarationLine = 20,
        };
        test.Update(TestStatus.Failed, "Assert.Equal() Failure\nExpected: 1\nActual:   2", @"C:\w\app\tests\ShellTests.cs", 24);

        var request = ClaudeHandoffRequests.ForFailedTest(test);

        Assert.Empty(request.Locations);
        Assert.Equal("test-failure.md", request.DocumentName);
        Assert.Contains("# 失敗したテスト: App.Tests.ShellTests.Opens(1)", request.DocumentText);
        Assert.Contains(@"- 失敗した場所: C:\w\app\tests\ShellTests.cs:24", request.DocumentText);
        Assert.Contains(@"- テストの宣言: C:\w\app\tests\ShellTests.cs:20", request.DocumentText);
        Assert.Contains("Expected: 1\nActual:   2", request.DocumentText!.Replace("\r\n", "\n"));
    }

    [Fact]
    public void 何も無い頼みは届けない()
    {
        var handoff = new ClaudeHandoff();
        var received = 0;
        handoff.Requested += _ => received++;

        handoff.Request(new ClaudeHandoffRequest([]));
        handoff.Request(new ClaudeHandoffRequest([new ClaudeHandoffLocation(@"C:\w\app\a.cs")]));

        Assert.Equal(1, received);
    }
}
