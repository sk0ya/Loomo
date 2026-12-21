using sk0ya.Loomo.Services.ClaudeCode;
using Xunit;

namespace sk0ya.Loomo.Tests;

/// <summary>見ていない間に終わった Claude のターンの、最後の返事の書き出し（§24.54）。</summary>
public sealed class ClaudeLastReplyTests
{
    private static string Assistant(string json) => "{\"type\":\"assistant\",\"message\":{\"role\":\"assistant\",\"content\":" + json + "}}";

    [Fact]
    public void The_last_assistant_text_is_used_and_tool_only_turns_are_skipped()
    {
        var preview = ClaudeLastReply.FromTranscript([
            Assistant("""[{"type":"text","text":"まず読みます。"}]"""),
            """{"type":"user","message":{"role":"user","content":[{"type":"tool_result","tool_use_id":"t1","content":"ok"}]}}""",
            Assistant("""[{"type":"text","text":"## 結果\n\n**直しました**。`dotnet test` は全部通っています。\n次はどうしますか？"}]"""),
            Assistant("""[{"type":"tool_use","id":"t2","name":"Read","input":{}}]"""),
            """{"type":"assistant","isSidechain":true,"message":{"content":[{"type":"text","text":"サブエージェントの返事"}]}}""",
            """{"type":"assistant","message":{"content":[{"type":"text","text":"書きかけ""",   // 途中で切れた最後の行
        ]);

        Assert.NotNull(preview);
        Assert.Equal("結果", preview.Line);   // 見出しの記号は剥がす
        Assert.Equal("結果\n直しました。dotnet test は全部通っています。\n次はどうしますか？", preview.Excerpt);
    }

    [Fact]
    public void Long_lines_are_cut_and_secrets_are_masked()
    {
        var preview = ClaudeLastReply.FromText("トークンは ghp_abcdefghijklmnopqrstuvwxyz0123456789AB です。" + new string('あ', 200));

        Assert.NotNull(preview);
        Assert.Equal(ClaudeLastReply.LineChars, preview.Line.Length);
        Assert.EndsWith("…", preview.Line);
        Assert.DoesNotContain("ghp_abcdefghijklmnopqrstuvwxyz0123456789AB", preview.Excerpt);
    }

    [Fact]
    public void The_hook_message_wins_and_nothing_is_returned_when_there_is_no_text()
    {
        Assert.Equal("フックの本文", ClaudeLastReply.Read("フックの本文", transcriptPath: null)!.Line);
        Assert.Null(ClaudeLastReply.Read("  ", transcriptPath: null));
        Assert.Null(ClaudeLastReply.FromTranscript([Assistant("""[{"type":"tool_use","id":"t","name":"Bash","input":{}}]""")]));
    }
}
