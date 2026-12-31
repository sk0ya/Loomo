using System.IO;
using System.Text.Json;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.Services.Grabble;

namespace sk0ya.Loomo.Tests;

/// <summary>Grabble：ページの頼み（ブリッジの op）への答え方と、claude -p の出力の読み方（純粋・一時フォルダー）。</summary>
public sealed class GrabbleFeatureTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "loomo-grabble-test-" + Guid.NewGuid().ToString("N"));
    private readonly List<(string Prompt, string? Tier, string? System)> _asked = [];
    private readonly GrabbleStateStore _store;
    private readonly GrabbleFeature _feature;
    private static readonly Guid Ws = Guid.Parse("0123456789abcdef0123456789abcdef");
    private static string Page(Guid ws) => GrabbleFeature.PageUri(ws, light: false);

    public GrabbleFeatureTests()
    {
        _feature = new GrabbleFeature(_store = new GrabbleStateStore(_dir), (prompt, tier, system) =>
        {
            _asked.Add((prompt, tier, system));
            return Task.FromResult(new GrabbleClaudeResult("{\"islands\":[]}", "claude-haiku", new GrabbleClaudeUsage(2, 30, 700, 0), null));
        });
    }

    public void Dispose()
    {
        _feature.Dispose();
        try { Directory.Delete(_dir, recursive: true); } catch { }
    }

    private static JsonElement Result(string reply, int id)
    {
        var root = JsonDocument.Parse(reply).RootElement;
        Assert.Equal(id, root.GetProperty("id").GetInt32());
        return root.GetProperty("result").Clone();
    }

    [Fact]
    public async Task Hello_NamesTheOpsLoomoAnswers()
    {
        var r = Result(await _feature.HandleAsync("""{"id":1,"op":"hello","app":"grabble","version":1}""", Page(Ws)), 1);
        Assert.Equal("loomo", r.GetProperty("app").GetString());
        Assert.Equal(["claude", "claudeSystem", "stateLoad", "stateSave"], r.GetProperty("ops").EnumerateArray().Select(o => o.GetString()));
    }

    [Fact]
    public async Task PagesOtherThanGrabble_GetNoAnswer()
    {
        var r = Result(await _feature.HandleAsync("""{"id":7,"op":"hello"}""", "https://example.com/?ws=" + Ws.ToString("N")), 7);
        Assert.Equal(JsonValueKind.Null, r.ValueKind);
        Assert.Equal(JsonValueKind.Null, Result(await _feature.HandleAsync("""{"id":8,"op":"hello"}""", null), 8).ValueKind);
    }

    [Fact]
    public async Task Claude_PassesPromptAndTier_AndReturnsTextAndUsageInCamelCase()
    {
        var r = Result(await _feature.HandleAsync("""{"id":3,"op":"claude","prompt":"整理して","tier":"smart"}""", Page(Ws)), 3);
        Assert.Equal(("整理して", "smart", (string?)null), _asked.Single());
        Assert.Equal("{\"islands\":[]}", r.GetProperty("text").GetString());
        Assert.Equal(30, r.GetProperty("usage").GetProperty("output").GetInt32());
        Assert.Equal(700, r.GetProperty("usage").GetProperty("cacheRead").GetInt32());
    }

    [Fact]
    public async Task Claude_PassesSystemSeparately()
    {
        await _feature.HandleAsync("""{"id":5,"op":"claude","system":"指示文","prompt":"行","tier":"fast"}""", Page(Ws));
        Assert.Equal(("行", "fast", "指示文"), _asked.Single());

        var args = GrabbleClaude.ArgumentsFor("fast", "指示文");
        var system = args[args.ToList().IndexOf("--system-prompt") + 1];
        Assert.StartsWith("あなたは思考整理アプリ Grabble", system);
        Assert.EndsWith("\n\n指示文", system);
    }

    [Fact]
    public async Task Claude_EmptyPrompt_IsAnErrorWithoutCallingClaude()
    {
        var r = Result(await _feature.HandleAsync("""{"id":4,"op":"claude","prompt":" "}""", Page(Ws)), 4);
        Assert.False(string.IsNullOrEmpty(r.GetProperty("error").GetString()));
        Assert.Empty(_asked);
    }

    [Fact]
    public async Task State_IsKeptPerWorkspace_TakenFromThePageUrl()
    {
        var other = Guid.NewGuid();
        Assert.True(Result(await _feature.HandleAsync("""{"id":5,"op":"stateSave","content":"{\"a\":1}"}""", Page(Ws)), 5).GetBoolean());
        Assert.True(Result(await _feature.HandleAsync("""{"id":6,"op":"stateSave","content":"{\"b\":2}"}""", Page(other)), 6).GetBoolean());
        Assert.Equal("{\"a\":1}", Result(await _feature.HandleAsync("""{"id":9,"op":"stateLoad"}""", Page(Ws)), 9).GetString());
        Assert.Equal("{\"b\":2}", Result(await _feature.HandleAsync("""{"id":10,"op":"stateLoad"}""", Page(other)), 10).GetString());
        Assert.Equal(JsonValueKind.Null,
            Result(await _feature.HandleAsync("""{"id":11,"op":"stateLoad"}""", Page(Guid.NewGuid())), 11).ValueKind);
    }

    /// <summary>書くのは箱、読むのは部屋（別のプロセス）。書いている最中に読んでも、欠けたメモや「無い」にはならない。</summary>
    [Fact]
    public async Task State_ReadByAnotherStore_IsNeverPartial()
    {
        using var writer = new GrabbleStateStore(_dir);
        using var reader = new GrabbleStateStore(_dir);
        writer.Save(Ws, new string('a', 200_000));
        writer.Flush();
        for (var i = 0; i < 20; i++)
        {
            writer.Save(Ws, new string((char)('b' + i), 200_000));
            var text = await reader.LoadAsync(Ws);
            Assert.Equal(200_000, text?.Length);
            Assert.Single(text!.Distinct());
        }
    }

    [Fact]
    public async Task State_WithoutWorkspaceInUrl_IsNotSaved()
    {
        var r = Result(await _feature.HandleAsync("""{"id":12,"op":"stateSave","content":"x"}""", GrabbleFeature.BaseUrl), 12);
        Assert.Equal(JsonValueKind.Null, r.ValueKind);
        Assert.False(Directory.Exists(_dir) && Directory.EnumerateFiles(_dir).Any());
    }

    [Fact]
    public void WorkspaceOf_ReadsTheWsQuery()
    {
        Assert.Equal(Ws, GrabbleFeature.WorkspaceOf(Page(Ws)));
        Assert.Null(GrabbleFeature.WorkspaceOf(GrabbleFeature.BaseUrl));
        Assert.Null(GrabbleFeature.WorkspaceOf("not a url"));
    }

    [Fact]
    public void ClaudeArguments_FastThinksLess_SmartKeepsDefault()
    {
        var fast = GrabbleClaude.ArgumentsFor("fast");
        Assert.Contains("haiku", fast);
        Assert.Equal("low", fast[fast.ToList().IndexOf("--effort") + 1]);
        Assert.Contains("--tools=", fast);

        var smart = GrabbleClaude.ArgumentsFor("smart");
        Assert.Contains("sonnet", smart);
        Assert.DoesNotContain("--effort", smart);
    }

    [Fact]
    public void ClaudeOutput_IsReadFromPrintJson()
    {
        var ok = GrabbleClaude.Parse(
            """{"result":"返事","is_error":false,"usage":{"input_tokens":2,"output_tokens":20,"cache_read_input_tokens":5,"cache_creation_input_tokens":732},"modelUsage":{"claude-haiku-5-5":{}}}""",
            "", 0, "haiku");
        Assert.Equal("返事", ok.Text);
        Assert.Equal("claude-haiku-5-5", ok.Model);
        Assert.Equal(new GrabbleClaudeUsage(2, 20, 5, 732), ok.Usage);
        Assert.Null(ok.Error);

        var failed = GrabbleClaude.Parse("""{"result":"Not logged in","is_error":true}""", "", 1, "haiku");
        Assert.Equal("Not logged in", failed.Error);

        var garbage = GrabbleClaude.Parse("", "command not found", 1, "haiku");
        Assert.Contains("command not found", garbage.Error);
    }

    private const string NotesJson = """
        {"sample":false,"seq":7,"force":"auto",
         "lines":[{"id":"L1","text":"明日の会議の資料を作る"},{"id":"L2","text":"議題を3つに絞る"},{"id":"L3","text":"? 誰に発表してもらうか"},
                  {"id":"L4","text":"ジムに行く"},{"id":"L5","text":"卵"},{"id":"L6","text":"まだ整理前の行"}],
         "rules":[{"id":"R7","text":"仕事と私用は分けて"}],
         "struct":{"loose":["L5"],"islands":[
           {"id":"i1","title":"明日の会議","shape":"tree","edges":[],"nodes":[
             {"id":"n1","label":"資料","parent":null,"lines":["L1"],"q":false},
             {"id":"n2","label":"議題","parent":"n1","lines":["L2"],"q":false},
             {"id":"n3","label":"発表者","parent":"n1","lines":["L3"],"q":true}]},
           {"id":"i2","title":"運動","shape":"flow","edges":[{"from":"n4","to":"n5","label":"そのあと"}],"nodes":[
             {"id":"n4","label":"ジム","parent":null,"lines":["L4"],"q":false},
             {"id":"n5","label":"休む","parent":null,"lines":[],"q":false}]}]},
         "usage":{"calls":1,"input":10,"output":5}}
        """;

    [Fact]
    public void Notes_ShowTopicsInTheUsersOwnWords_WithQuestionsLooseWaitingAndInstructions()
    {
        var text = GrabbleNotes.Describe(NotesJson);
        Assert.Contains("## 明日の会議 (tree)\n- 明日の会議の資料を作る\n  - 議題を3つに絞る\n  - ? 誰に発表してもらうか", text.ReplaceLineEndings("\n"));
        Assert.Contains("## 運動 (flow)", text);
        Assert.Contains("ジムに行く → 休む (そのあと)", text);   // 見出しだけの項目は見出しの言葉
        Assert.Contains("## Uncategorized (not tied to a topic yet)\n- 卵", text.ReplaceLineEndings("\n"));
        Assert.Contains("## Open questions\n- 誰に発表してもらうか", text.ReplaceLineEndings("\n"));
        Assert.Contains("## Typed but not organized yet\n- まだ整理前の行", text.ReplaceLineEndings("\n"));
        Assert.Contains("## The user's instructions to the organizer\n- 仕事と私用は分けて", text.ReplaceLineEndings("\n"));
        Assert.DoesNotContain("発表者", text);   // Claude の要約ラベルではなく人の文を出す
    }

    [Fact]
    public void Notes_EmptySampleOrBroken_SayWhatIsThere()
    {
        Assert.Equal(GrabbleNotes.Empty, GrabbleNotes.Describe(null));
        Assert.Equal(GrabbleNotes.Empty, GrabbleNotes.Describe("""{"lines":[]}"""));
        Assert.Contains("sample", GrabbleNotes.Describe("""{"sample":true,"lines":[{"id":"L1","text":"x"}]}"""));
        Assert.Contains("not valid JSON", GrabbleNotes.Describe("{"));
        Assert.Contains("## Typed (not organized yet)\n- x",
            GrabbleNotes.Describe("""{"lines":[{"id":"L1","text":"x"}],"struct":null}""").ReplaceLineEndings("\n"));
    }

    [Fact]
    public void Notes_LineHeldByATopicTitle_IsNotReportedAsUnorganized()
    {
        var notes = GrabbleNotes.Describe("""
            {"lines":[{"id":"L1","text":"サッカー"},{"id":"L2","text":"スポーツ"}],
             "struct":{"loose":[],"islands":[{"id":"i1","title":"スポーツ","shape":"tree","lines":["L2"],"edges":[],
               "nodes":[{"id":"n1","label":"サッカー","parent":null,"lines":["L1"],"q":false}]}]}}
            """);
        Assert.Contains("## スポーツ (tree)", notes);
        Assert.DoesNotContain("not organized yet", notes);
    }

    [Fact]
    public void Notes_PastedMultiLineMemo_StaysOnOneRow()
        => Assert.Contains("- var a = 1; ⏎ Run(a);",
            GrabbleNotes.Describe("""{"lines":[{"id":"L1","text":"var a = 1;\nRun(a);"}],"struct":{"loose":["L1"],"islands":[]}}"""));

    [Fact]
    public async Task Notes_AreReadFromTheWorkspacesSavedState()
    {
        await _feature.HandleAsync(JsonSerializer.Serialize(new { id = 1, op = "stateSave", content = NotesJson }), Page(Ws));
        _store.Flush();
        Assert.Contains("明日の会議の資料を作る", GrabbleNotes.Describe(await new GrabbleStateStore(_dir).LoadAsync(Ws)));
        Assert.Equal(GrabbleNotes.Empty, GrabbleNotes.Describe(await new GrabbleStateStore(_dir).LoadAsync(Guid.NewGuid())));
    }

    [Fact]
    public void Tier_MapsToModel()
    {
        Assert.Equal("haiku", GrabbleClaude.ModelFor("fast"));
        Assert.Equal("haiku", GrabbleClaude.ModelFor(null));
        Assert.Equal("sonnet", GrabbleClaude.ModelFor("smart"));
    }
}
