using sk0ya.Loomo.Services.ClaudeCode;

namespace sk0ya.Loomo.Tests;

/// <summary>終わったターンの返事の末尾が質問に見えるか（§38.12）。</summary>
public sealed class ClaudeReplyQuestionTests
{
    [Theory]
    [InlineData("直せます。\n\nこの形で進めてよいですか？", "この形で進めてよいですか？")]
    [InlineData("案は 2 つです。どちらにしますか。", "案は 2 つです。どちらにしますか。")]
    [InlineData("**消してもよいでしょうか**", "**消してもよいでしょうか**")]
    [InlineData("Done.\nWant me to push it?", "Want me to push it?")]
    [InlineData("どちらにしますか？\n\n1. いま直す\n2. あとで直す", "どちらにしますか？")]
    [InlineData("次を実行してよいですか？\n```\ngit push\n```", "次を実行してよいですか？")]
    public void 末尾の質問を拾う(string text, string expected) => Assert.Equal(expected, ClaudeReplyQuestion.Find(text));

    [Theory]
    [InlineData(null)]
    [InlineData("直しました。テストは全部通っています。")]
    [InlineData("なぜ遅いのでしょうか？ 調べました。\n\n原因は索引でした。")]
    [InlineData("何かあればお知らせください。")]
    [InlineData("## 何が変わるか？\n- 直した\n- 足した")]
    [InlineData("直しました。\n```\nselect * from t where id = ?\n```")]
    [InlineData("- 一つ目\n- 二つ目")]
    public void 質問でない終わり方は拾わない(string? text) => Assert.Null(ClaudeReplyQuestion.Find(text));

    [Fact]
    public void 長い返事でも末尾の質問は残る()
    {
        var preview = ClaudeLastReply.FromText(new string('あ', 2000) + "\n\n**どちらにしますか？**")!;
        Assert.Equal("どちらにしますか？", preview.Question);
        Assert.DoesNotContain("どちら", preview.Excerpt);
    }
}
