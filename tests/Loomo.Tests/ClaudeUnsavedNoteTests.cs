using System.Text.Json.Nodes;
using sk0ya.Loomo.Services.ClaudeCode;
using Xunit;

namespace sk0ya.Loomo.Tests;

/// <summary>Claude がファイルを読む・書く前に、人がまだ保存していない変更を知らせる（§45.5）。</summary>
public sealed class ClaudeUnsavedNoteTests
{
    [Fact]
    public void The_target_path_comes_from_the_tool_input()
    {
        Assert.Equal(@"C:\w\a.cs", ClaudeUnsavedNote.TargetPath(JsonNode.Parse("""{"tool_name":"Read","tool_input":{"file_path":"C:\\w\\a.cs"}}""")!.AsObject()));
        Assert.Equal(@"C:\w\n.ipynb", ClaudeUnsavedNote.TargetPath(JsonNode.Parse("""{"tool_name":"NotebookEdit","tool_input":{"notebook_path":"C:\\w\\n.ipynb"}}""")!.AsObject()));
        Assert.Null(ClaudeUnsavedNote.TargetPath(JsonNode.Parse("""{"tool_name":"Bash","tool_input":{"command":"ls"}}""")!.AsObject()));
    }

    [Fact]
    public void A_small_unsaved_change_is_shown_as_a_diff()
    {
        var note = ClaudeUnsavedNote.Format(@"C:\w\a.cs", "Read", "one\ntwo\nthree\n", "one\nTWO\nthree\n");

        Assert.Contains("まだ保存していない変更があります", note);
        Assert.Contains("いま読んだのはディスクの中身", note);
        Assert.Contains("-two", note);
        Assert.Contains("+TWO", note);
    }

    [Fact]
    public void Writing_tools_get_the_writing_warning_and_big_changes_only_a_count()
    {
        var disk = string.Join("\n", Enumerable.Range(0, 200).Select(i => $"line {i}"));
        var buffer = string.Join("\n", Enumerable.Range(0, 200).Select(i => $"LINE {i}"));

        var note = ClaudeUnsavedNote.Format(@"C:\w\a.cs", "Edit", disk, buffer);

        Assert.Contains("ディスクの中身を書き換えると", note);
        Assert.Contains("400 行あります", note);
        Assert.DoesNotContain("```diff", note);
    }

    [Fact]
    public void Secrets_in_the_unsaved_change_are_masked_and_unreadable_disks_get_no_diff()
    {
        var note = ClaudeUnsavedNote.Format(@"C:\w\.env", "Read", "A=1\n", "A=1\nGITHUB_TOKEN=ghp_abcdefghijklmnopqrstuvwxyz0123456789AB\n");
        Assert.DoesNotContain("ghp_abcdefghijklmnopqrstuvwxyz0123456789AB", note);

        var noDisk = ClaudeUnsavedNote.Format(@"C:\w\new.cs", "Write", diskText: null, "x");
        Assert.DoesNotContain("```diff", noDisk);
    }

    [Fact]
    public void The_output_only_adds_context_and_does_not_decide_permission()
    {
        var output = ClaudeUnsavedNote.Output("知らせ");
        var specific = output["hookSpecificOutput"]!.AsObject();

        Assert.Equal("PreToolUse", (string?)specific["hookEventName"]);
        Assert.Equal("知らせ", (string?)specific["additionalContext"]);
        Assert.False(specific.ContainsKey("permissionDecision"));
    }
}
