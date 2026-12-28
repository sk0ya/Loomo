using System.IO;
using sk0ya.Loomo.Services;
using sk0ya.Loomo.Services.ClaudeCode;

namespace sk0ya.Loomo.Tests;

/// <summary>会話を中身で探す（§38.11）。</summary>
public class ClaudeConversationSearchTests
{
    [Fact]
    public void 頼みごとと返事から探しターンの行を返す()
    {
        var root = Path.Combine(Path.GetTempPath(), "loomo-conversation", Guid.NewGuid().ToString("N"));
        var folder = Directory.CreateDirectory(Path.Combine(root, "work")).FullName;
        var workspace = new FakeWorkspaceService();
        workspace.OpenFolder(folder);
        var projects = Path.Combine(root, "projects");
        var dir = Directory.CreateDirectory(Path.Combine(projects, ClaudeTranscriptLocator.Slug(folder))).FullName;
        var cwd = System.Text.Json.JsonSerializer.Serialize(folder);
        File.WriteAllLines(Path.Combine(dir, "s1.jsonl"),
        [
            $$$"""{"type":"user","cwd":{{{cwd}}},"timestamp":"2026-12-28T00:00:00Z","message":{"role":"user","content":"窓の位置を覚えて"}}""",
            """{"type":"assistant","timestamp":"2026-12-28T00:00:01Z","message":{"id":"m1","role":"assistant","content":[{"type":"text","text":"モニターの組み合わせを鍵にします"},{"type":"tool_use","id":"t","name":"Read","input":{"file_path":"ひみつ.txt"}}]}}""",
            """{"type":"user","timestamp":"2026-12-28T00:00:02Z","message":{"role":"user","content":[{"type":"tool_result","tool_use_id":"t","content":"ひみつの出力"}]}}""",
            $$$"""{"type":"user","cwd":{{{cwd}}},"timestamp":"2026-12-28T00:01:00Z","message":{"role":"user","content":"次は Fork を足して"}}""",
        ]);
        try
        {
            IReadOnlyList<ClaudeConversationHit> Find(string query) => ClaudeConversationSearch.Search(workspace, query, projectsRoot: projects);

            var reply = Assert.Single(Find("組み合わせ"));
            Assert.Equal((1, false, "s1"), (reply.PromptLine, reply.FromHuman, reply.SessionId));
            var prompt = Assert.Single(Find("fork"));
            Assert.Equal((4, true), (prompt.PromptLine, prompt.FromHuman));
            Assert.Empty(Find("ひみつ"));   // 道具の呼び出しと出力は探さない
        }
        finally { Directory.Delete(root, recursive: true); }
    }
}
