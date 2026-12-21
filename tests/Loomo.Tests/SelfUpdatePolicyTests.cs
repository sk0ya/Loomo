using sk0ya.Loomo.App.Services;

namespace sk0ya.Loomo.Tests;

/// <summary>ソースの更新で Loomo を作り直すかの判断（§46）。手元のコミットのたびに裏でビルドを走らせない・
/// pull で入ってきた変化は取りこぼさない・作れなかったものを作り直し続けない。</summary>
public class SelfUpdatePolicyTests
{
    private const string A = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private const string B = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";
    private const string C = "cccccccccccccccccccccccccccccccccccccccc";
    private const string D = "dddddddddddddddddddddddddddddddddddddddd";

    private static readonly DateTime T0 = DateTimeOffset.FromUnixTimeSeconds(1766300000).UtcDateTime;

    private static string Line(string from, string to, string message, int minutes = 0)
        => $"{from} {to} Some One <someone@example.com> {1766300000 + minutes * 60} +0900\t{message}";

    private static IReadOnlyList<ReflogEntry> Reflog(params string[] lines)
        => SelfUpdatePolicy.ParseReflog(string.Join("\n", lines) + "\n");

    [Fact]
    public void reflog_の行を読む()
    {
        var entries = Reflog(Line(A, B, "pull: Fast-forward"), "", "壊れた行");
        var entry = Assert.Single(entries);
        Assert.Equal(A, entry.Old);
        Assert.Equal(B, entry.New);
        Assert.Equal("pull: Fast-forward", entry.Message);
        Assert.Equal(T0, entry.TimeUtc);
    }

    [Theory]
    [InlineData("pull: Fast-forward", true)]
    [InlineData("pull --rebase (finish): returning to refs/heads/main", true)]
    [InlineData("merge origin/main: Fast-forward", true)]
    [InlineData("commit: 何かを直す", false)]
    [InlineData("commit (amend): 何かを直す", false)]
    [InlineData("checkout: moving from main to topic", false)]
    [InlineData("reset: moving to HEAD~1", false)]
    public void 外から入った変化だけを数える(string message, bool incoming)
        => Assert.Equal(incoming, SelfUpdatePolicy.IsIncoming(message));

    [Fact]
    public void pull_で先頭が進んだら先頭を作る()
        => Assert.Equal(B, SelfUpdatePolicy.CommitToBuild(Reflog(Line(C, A, "commit: x"), Line(A, B, "pull: Fast-forward")), A, null, []));

    [Fact]
    public void 手元のコミットだけなら作らない()
        => Assert.Null(SelfUpdatePolicy.CommitToBuild(Reflog(Line(C, A, "commit: x"), Line(A, B, "commit: y")), A, null, []));

    [Fact]
    public void pull_の後に手元でコミットしても作る()
        => Assert.Equal(C, SelfUpdatePolicy.CommitToBuild(
            Reflog(Line(D, A, "commit: x"), Line(A, B, "pull: Fast-forward"), Line(B, C, "commit: y")), A, null, []));

    [Fact]
    public void 版より前の_pull_は数えない()
        => Assert.Null(SelfUpdatePolicy.CommitToBuild(
            Reflog(Line(D, A, "pull: Fast-forward"), Line(A, B, "commit: x")), A, null, []));

    [Fact]
    public void 先頭が版と同じなら作らない()
        => Assert.Null(SelfUpdatePolicy.CommitToBuild(Reflog(Line(B, A, "pull: Fast-forward")), A, null, []));

    [Fact]
    public void 版の元が_reflog_に無ければ最後の行で決める()
    {
        Assert.Equal(C, SelfUpdatePolicy.CommitToBuild(Reflog(Line(A, B, "commit: x"), Line(B, C, "pull: Fast-forward")), D, null, []));
        Assert.Null(SelfUpdatePolicy.CommitToBuild(Reflog(Line(A, B, "pull: Fast-forward"), Line(B, C, "commit: x")), D, null, []));
    }

    [Fact]
    public void 作ったものも作れなかったものも作り直さない()
        => Assert.Null(SelfUpdatePolicy.CommitToBuild(Reflog(Line(A, B, "pull: Fast-forward")), A, null, [B[..7]]));

    [Fact]
    public void 短いハッシュも同じコミットとみなす()
    {
        Assert.True(SelfUpdatePolicy.SameCommit(A, A[..7]));
        Assert.True(SelfUpdatePolicy.SameCommit(A[..7].ToUpperInvariant(), A));
        Assert.False(SelfUpdatePolicy.SameCommit(A, B));
        Assert.False(SelfUpdatePolicy.SameCommit(A, ""));
    }

    [Fact]
    public void 操作が続いている間は入れ替えない()
    {
        Assert.NotNull(SelfUpdatePolicy.SwitchBlocker(TimeSpan.FromMinutes(1), null));
        Assert.NotNull(SelfUpdatePolicy.SwitchBlocker(null, null));
        Assert.Equal("Claude Code が作業中", SelfUpdatePolicy.SwitchBlocker(TimeSpan.FromMinutes(10), "Claude Code が作業中"));
        Assert.Null(SelfUpdatePolicy.SwitchBlocker(TimeSpan.FromMinutes(10), null));
    }

    [Fact]
    public void 元のコミットが分からなければ版を作った時刻より後の_pull_を見る()
    {
        var reflog = Reflog(Line(A, B, "pull: Fast-forward", 0), Line(B, C, "commit: x", 10));
        // 手でビルドしたのが pull より後：もう入っている。
        Assert.Null(SelfUpdatePolicy.CommitToBuild(reflog, null, T0.AddMinutes(5), []));
        // pull より前に作った版：入っていない。
        Assert.Equal(C, SelfUpdatePolicy.CommitToBuild(reflog, null, T0.AddMinutes(-5), []));
    }

    [Fact]
    public void 元のコミットが_reflog_にあれば時刻より優先する()
        => Assert.Null(SelfUpdatePolicy.CommitToBuild(
            Reflog(Line(D, A, "pull: Fast-forward", 0), Line(A, B, "commit: x", 10)), A, T0.AddMinutes(-60), []));

    [Theory]
    [InlineData(@"C:\Projects\Loomo\src\Loomo.App\bin\Debug", "Debug", @"C:\Projects\Loomo")]
    [InlineData(@"C:\Projects\Loomo\src\Loomo.App\bin\Debug\", "Debug", @"C:\Projects\Loomo")]
    [InlineData(@"C:\Users\me\AppData\Local\Loomo\stable\app", "Stable", null)]
    [InlineData(@"C:\Projects\Loomo\src\Loomo.App\bin\Release", null, null)]
    [InlineData(@"C:\Tools\Loomo", null, null)]
    public void 置き場所から作り直しの形を決める(string folder, string? kind, string? repository)
    {
        var result = SelfUpdatePolicy.KindOf(folder, @"C:\Users\me\AppData\Local\Loomo\stable\app",
            file => file.EndsWith("sk0ya.Loomo.sln", StringComparison.Ordinal), dir => dir.EndsWith(".git", StringComparison.Ordinal),
            out var repo);
        Assert.Equal(kind, result?.ToString());
        Assert.Equal(repository, repo);
    }

    [Fact]
    public void リポジトリでなければ_bin_Debug_でも作り直さない()
        => Assert.Null(SelfUpdatePolicy.KindOf(@"C:\x\src\Loomo.App\bin\Debug", @"C:\stable\app", _ => false, _ => false, out _));
}
