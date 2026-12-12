using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.App.ViewModels;
using Xunit;

namespace sk0ya.Loomo.Tests;

/// <summary>問題・失敗したテスト・Git・Diff の一覧から Claude Code へ渡すもの（§24.112）の組み立て。</summary>
public class ClaudeHandoffTests
{
    private const string Cwd = @"C:\w\app";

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
