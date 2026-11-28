using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Text;
using sk0ya.Loomo.App.ViewModels;

namespace sk0ya.Loomo.App.Services;

/// <summary>渡す場所 1 つ（行は 0 始まり。無ければファイルごと）。</summary>
public sealed record ClaudeHandoffLocation(string FilePath, int? StartLine0 = null, int? EndLine0 = null);

/// <summary>
/// Claude Code へ渡してほしい、という頼み。場所（<c>@参照</c>）を並べ、<see cref="Note"/> があれば後ろに続ける。
/// <see cref="DocumentText"/> があれば、それを一時ファイルに書いてその <c>@参照</c> を渡す（長いものが頼みごとを埋めないように）。
/// どちらも入力するだけで、送信はしない（§24.3.1）。
/// </summary>
public sealed record ClaudeHandoffRequest(
    IReadOnlyList<ClaudeHandoffLocation> Locations,
    string? Note = null,
    string? DocumentName = null,
    string? DocumentText = null);

/// <summary>頼み（<see cref="ClaudeHandoffRequest"/>）を、Claude Code の入力欄へ入れる 1 行にする（純ロジック・テスト対象）。</summary>
internal static class ClaudeHandoffInput
{
    /// <summary><c>@参照</c> を空白で並べ、文面があれば続ける。末尾に空白を 1 つ（続けて頼みごとを打てる）。
    /// <paramref name="cwd"/> は Claude が動いているタブの作業場所（その下は相対で書く）。</summary>
    public static string Compose(ClaudeHandoffRequest request, string? cwd)
    {
        var text = new StringBuilder();
        foreach (var location in request.Locations.Distinct())
            text.Append(ClaudeCodeReference.Format(location.FilePath, cwd, location.StartLine0, location.EndLine0));
        if (!string.IsNullOrWhiteSpace(request.Note))
            text.Append(request.Note.Trim()).Append(' ');
        return text.ToString();
    }
}

/// <summary>
/// 問題・失敗したテスト・Git の変更・Diff の一覧から Claude Code へ渡す口（§24.112）。右クリックの項目は XAML にあり、
/// ターミナルのタブを知らないので、ここを 1 つの窓口にする：「Claude が居るか」は <see cref="IsAvailable"/>
/// （ShellWindow が Claude の印の動きに合わせて書く・項目の出し入れに使う）、頼みは <see cref="Requested"/>（ShellWindow が受けて
/// エディタの場所を渡すのと同じ道へ流す）。テスト一覧の <c>CompareRequested</c> と同じく、部屋に 1 つ。UI スレッド専用。
/// </summary>
public sealed class ClaudeHandoff : INotifyPropertyChanged
{
    public static ClaudeHandoff Instance { get; } = new();

    private bool _isAvailable;

    /// <summary>ターミナルで Claude Code が動いているか。偽の間は渡す項目を出さない。</summary>
    public bool IsAvailable
    {
        get => _isAvailable;
        set
        {
            if (_isAvailable == value) return;
            _isAvailable = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsAvailable)));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>渡してほしい（ShellWindow が受ける）。</summary>
    public event System.Action<ClaudeHandoffRequest>? Requested;

    public void Request(ClaudeHandoffRequest request)
    {
        if (request.Locations.Count == 0 && request.DocumentText is null)
            return;
        Requested?.Invoke(request);
    }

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
