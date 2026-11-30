using System.Linq;
using System.Text;
using sk0ya.Loomo.App.ViewModels;

namespace sk0ya.Loomo.App.Services;

/// <summary>問題・失敗したテストから Claude Code への頼み（<see cref="ClaudeHandoffRequest"/>）を作る（§24.112）。</summary>
public static class ClaudeHandoffRequests
{
    /// <summary>問題 1 件：その行の <c>@参照</c> に、問題の文面を 1 行で続ける（人間が「この 1 件」と選んだことを渡す）。</summary>
    public static ClaudeHandoffRequest ForProblem(ProblemItemViewModel problem)
    {
        var start = problem.Line1 > 0 ? problem.Line1 - 1 : (int?)null;
        var end = start is { } s && problem.EndLine1 > problem.Line1 ? problem.EndLine1 - 1 : start;
        return new ClaudeHandoffRequest([new ClaudeHandoffLocation(problem.FilePath, start, end)], ProblemNote(problem));
    }

    /// <summary>問題の文面（改行は空白に畳む。コードがあれば頭に）。</summary>
    internal static string ProblemNote(ProblemItemViewModel problem)
    {
        var message = string.Join(' ', (problem.Message ?? "").Split(['\r', '\n'], System.StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Trim()));
        return problem.HasCode ? $"{problem.Code}: {message}" : message;
    }

    /// <summary>失敗したテスト 1 件：名前・失敗した場所・メッセージを一時ファイルにして渡す（スタックが長いので本文は入力欄に貼らない）。</summary>
    public static ClaudeHandoffRequest ForFailedTest(TestItemViewModel test)
        => new([], DocumentName: "test-failure.md", DocumentText: FailedTestDocument(test));

    internal static string FailedTestDocument(TestItemViewModel test)
    {
        var text = new StringBuilder();
        text.Append("# 失敗したテスト: ").AppendLine(test.FullyQualifiedName).AppendLine();
        if (test.HasSource)
            text.Append("- 失敗した場所: ").Append(test.SourcePath).Append(':').Append(test.Line).AppendLine();
        if (!string.IsNullOrEmpty(test.DeclarationPath))
        {
            text.Append("- テストの宣言: ").Append(test.DeclarationPath);
            if (test.DeclarationLine > 0) text.Append(':').Append(test.DeclarationLine);
            text.AppendLine();
        }
        text.AppendLine().AppendLine("## 失敗のメッセージ").AppendLine().AppendLine("```")
            .AppendLine((test.Message ?? "").TrimEnd()).AppendLine("```");
        return text.ToString();
    }
}
