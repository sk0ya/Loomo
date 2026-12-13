using sk0ya.Loomo.Services;
using Xunit;

namespace sk0ya.Loomo.Tests;

public class GitCommitIdentityTests
{
    [Fact]
    public void Parse_ReadsNameEmailAndWhereEachCameFrom()
    {
        var identity = GitCommitIdentity.Parse(
            "global\tfile:C:/Users/me/.gitconfig\tuser.name Taro Yamada\n"
            + "global\tfile:C:/Users/me/.gitconfig\tuser.email taro@example.com\n");

        Assert.True(identity.IsComplete);
        Assert.Equal("Taro Yamada", identity.Name);
        Assert.Equal("taro@example.com", identity.Email);
        Assert.Equal("グローバル（C:/Users/me/.gitconfig）", identity.NameOrigin);
    }

    [Fact]
    public void Parse_LaterLineWins_LikeGit()
    {
        // includeIf やリポジトリの設定はグローバルより後に出て、git もそちらを使う。
        var identity = GitCommitIdentity.Parse(
            "global\tfile:C:/Users/me/.gitconfig\tuser.email me@home.example\r\n"
            + "local\tfile:.git/config\tuser.email me@work.example\r\n");

        Assert.Equal("me@work.example", identity.Email);
        Assert.Equal("このリポジトリ（.git/config）", identity.EmailOrigin);
        Assert.False(identity.IsComplete);
    }

    [Fact]
    public void Parse_EmptyOutput_IsMissing()
    {
        var identity = GitCommitIdentity.Parse("");

        Assert.False(identity.IsComplete);
        Assert.Null(identity.Name);
        Assert.Null(identity.Email);
    }
}
