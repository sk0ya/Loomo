using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using sk0ya.Loomo.Core.Diff;
using sk0ya.Loomo.Services.ClaudeCode;

namespace sk0ya.Loomo.Tests;

/// <summary>
/// 部屋を Claude から使う口（§43.6 D）の MCP サーバー。トークンの無い要求・ブラウザからの要求は断る／道具は「置くだけ」の
/// 3 つ／呼び出しはホストへ届き、結果がモデルへの一言で返る／再起動しても同じポートとトークン。
/// 画面の側（フォーカスを奪わない等）は対象外。
/// </summary>
public sealed class LoomoMcpServerTests : IDisposable
{
    private readonly string _endpoint = Path.Combine(Path.GetTempPath(), $"loomo-mcp-{Guid.NewGuid():N}.json");
    private readonly FakeHost _host = new();

    public void Dispose()
    {
        try { File.Delete(_endpoint); } catch { /* 後始末の失敗は無視 */ }
    }

    [Fact]
    public async Task 実際の_HTTP_で_初期化_一覧_呼び出しが通る()
    {
        using var server = new LoomoMcpServer(_host, _endpoint);
        server.Start();
        using var client = new HttpClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", server.Token);

        var init = await PostAsync(client, server.Url, new { jsonrpc = "2.0", id = 1, method = "initialize", @params = new { protocolVersion = "2025-06-18" } });
        Assert.Equal("2025-06-18", init.GetProperty("result").GetProperty("protocolVersion").GetString());

        // 通知には中身を返さない（202）。
        using var note = await client.PostAsync(server.Url, Json(new { jsonrpc = "2.0", method = "notifications/initialized" }));
        Assert.Equal(HttpStatusCode.Accepted, note.StatusCode);

        var list = await PostAsync(client, server.Url, new { jsonrpc = "2.0", id = 2, method = "tools/list" });
        Assert.Equal(["show_file", "show_url", "show_changes", "show_diff", "viewer_guide", "show_viewer", "browser_errors", "what_human_sees", "grabble_notes", "motion_guide", "template_guide", "open_terminal"],
            list.GetProperty("result").GetProperty("tools").EnumerateArray().Select(tool => tool.GetProperty("name").GetString()));

        var call = await PostAsync(client, server.Url, new
        {
            jsonrpc = "2.0", id = "c1", method = "tools/call",
            @params = new { name = "show_file", arguments = new { path = @"src\a.cs", line = 12 } },
        });
        Assert.Equal("c1", call.GetProperty("id").GetString());
        Assert.False(call.GetProperty("result").GetProperty("isError").GetBoolean());
        Assert.Equal("shown src\\a.cs:12", call.GetProperty("result").GetProperty("content")[0].GetProperty("text").GetString());
        Assert.Equal([("file", @"src\a.cs", 12)], _host.Calls);
    }

    [Fact]
    public async Task トークンの無い要求_ブラウザからの要求_POST_以外は断る()
    {
        using var server = new LoomoMcpServer(_host, _endpoint);
        server.Start();
        var body = JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 1, method = "tools/list" });
        var good = new Dictionary<string, string> { ["authorization"] = $"Bearer {server.Token}" };

        Assert.Equal(401, (await server.HandleAsync(new("POST", "/mcp", new Dictionary<string, string>(), body))).Status);
        Assert.Equal(401, (await server.HandleAsync(new("POST", "/mcp", new Dictionary<string, string> { ["authorization"] = "Bearer wrong" }, body))).Status);
        Assert.Equal(403, (await server.HandleAsync(new("POST", "/mcp",
            new Dictionary<string, string>(good) { ["origin"] = "http://evil.example" }, body))).Status);
        Assert.Equal(405, (await server.HandleAsync(new("GET", "/mcp", good, ""))).Status);
        Assert.Equal(404, (await server.HandleAsync(new("POST", "/other", good, body))).Status);
        Assert.Equal(400, (await server.HandleAsync(new("POST", "/mcp", good, "{not json"))).Status);
        Assert.Equal(200, (await server.HandleAsync(new("POST", "/mcp", good, body))).Status);
        Assert.Empty(_host.Calls);
    }

    [Fact]
    public async Task 道具の引数が足りない_知らない道具_ホストの失敗は_エラーとして返る()
    {
        var tools = new LoomoMcpTools(_host);

        Assert.False((await tools.CallAsync("show_file", null)).Ok);
        Assert.False((await tools.CallAsync("show_url", [])).Ok);
        Assert.False((await tools.CallAsync("type_into_terminal", [])).Ok);   // 置く以外の道具は無い
        _host.Fail = true;
        var failed = await tools.CallAsync("show_changes", null);
        Assert.False(failed.Ok);
        Assert.Contains("Loomo could not do that", failed.Message);
    }

    [Fact]
    public async Task 差分の道具は_ref_を_1_つずつ確かめ_呼んだタブと一緒にホストへ渡す()
    {
        var tools = new LoomoMcpTools(_host);
        var tab = Guid.NewGuid();

        Assert.True((await tools.CallAsync("show_diff", null, new LoomoCaller(tab))).Ok);
        Assert.True((await tools.CallAsync("show_diff", new() { ["commit"] = " HEAD~1 " })).Ok);
        Assert.True((await tools.CallAsync("show_diff", new() { ["from"] = "main", ["to"] = "working", ["merge_base"] = true, ["folder"] = "wt" })).Ok);
        Assert.Equal([("diff", $"||||False|{tab}", 0), ("diff", "|HEAD~1|||False|", 0), ("diff", "wt||main||True|", 0)], _host.Calls);

        // git にそのまま渡すので、オプションに読めるもの・範囲の記号・空白入り・組み合わせの誤りは断る。
        _host.Calls.Clear();
        Assert.False((await tools.CallAsync("show_diff", new() { ["commit"] = "--output=x" })).Ok);
        Assert.False((await tools.CallAsync("show_diff", new() { ["from"] = "main..HEAD" })).Ok);
        Assert.False((await tools.CallAsync("show_diff", new() { ["from"] = "a b" })).Ok);
        Assert.False((await tools.CallAsync("show_diff", new() { ["commit"] = "HEAD", ["from"] = "main" })).Ok);
        Assert.False((await tools.CallAsync("show_diff", new() { ["to"] = "HEAD" })).Ok);
        Assert.False((await tools.CallAsync("show_diff", new() { ["merge_base"] = true })).Ok);

        // 読む順（§15.4.4）：形のおかしい章は、どこが悪いかを返す。
        var bad = await tools.CallAsync("show_diff", new() { ["chapters"] = JsonNode.Parse("""[{"title":"a","changes":["x.cs:9-3"]}]""") });
        Assert.False(bad.Ok);
        Assert.Contains("chapters[0].changes", bad.Message);
        Assert.True(LoomoMcpTools.TryReadChapters(
            JsonNode.Parse("""[{"title":"土台","note":"型から","changes":["x.cs:3-9","y.cs"]}]"""), out var chapters, out _));
        Assert.Equal(["x.cs:3-9", "y.cs"], Assert.Single(chapters).Places.Select(p => p.ToString()));
        var note = LoomoMcpTools.DescribeChapters(1, new DiffChapterGaps([new("z.cs", 4, 6)], []));
        Assert.Contains("in no chapter: z.cs:4-6.", note);
        Assert.Contains("Call show_diff again", note);
        Assert.Equal(" It opens on your 1 chapter(s).", LoomoMcpTools.DescribeChapters(1, new DiffChapterGaps([], [])));
        // 古い道具の一覧を持つ会話からは文字列で届く。
        Assert.True(LoomoMcpTools.TryReadChapters(
            JsonValue.Create("""[{"title":"土台","changes":["y.cs"]}]"""), out chapters, out _));
        Assert.Equal("土台", Assert.Single(chapters).Title);
        Assert.False(LoomoMcpTools.TryReadChapters(JsonValue.Create("章"), out _, out _));
        Assert.Empty(_host.Calls);
    }

    [Fact]
    public async Task ターミナルの道具は_1_行のコマンドだけを_空白を落としてホストへ渡す()
    {
        var tools = new LoomoMcpTools(_host);

        Assert.True((await tools.CallAsync("open_terminal", null)).Ok);
        Assert.True((await tools.CallAsync("open_terminal", new() { ["cwd"] = " frontend ", ["command"] = "  npm run dev  ", ["name"] = "dev server" })).Ok);
        Assert.True((await tools.CallAsync("open_terminal", new() { ["command"] = "   ", ["name"] = "" })).Ok);
        Assert.Equal([("terminal", "||", 0), ("terminal", "frontend|npm run dev|dev server", 0), ("terminal", "||", 0)], _host.Calls);

        // 改行は Enter になり 2 つ目のコマンドが黙って走るので、打つ前に断る。長すぎるもの・制御文字の入った名前も。
        _host.Calls.Clear();
        Assert.False((await tools.CallAsync("open_terminal", new() { ["command"] = "npm test\r\nRemove-Item x" })).Ok);
        Assert.False((await tools.CallAsync("open_terminal", new() { ["command"] = "echo a\nb" })).Ok);
        Assert.False((await tools.CallAsync("open_terminal", new() { ["command"] = "echo \u001b[2J" })).Ok);
        Assert.False((await tools.CallAsync("open_terminal", new() { ["command"] = new string('x', LoomoMcpTools.MaxTerminalCommandLength + 1) })).Ok);
        Assert.False((await tools.CallAsync("open_terminal", new() { ["name"] = "a\tb" })).Ok);
        Assert.False((await tools.CallAsync("open_terminal", new() { ["name"] = new string('n', LoomoMcpTools.MaxTerminalTabNameLength + 1) })).Ok);
        Assert.Empty(_host.Calls);
    }

    [Fact]
    public void 再起動しても_同じポートとトークンで待つ()
    {
        int port;
        string token;
        using (var first = new LoomoMcpServer(_host, _endpoint))
        {
            first.Start();
            (port, token) = (first.Port, first.Token);
        }

        using var second = new LoomoMcpServer(_host, _endpoint);
        second.Start();
        Assert.Equal(token, second.Token);
        Assert.Equal(port, second.Port);

        // 2 つ目の Loomo（ポートは取られている）は別のポートへ移る。
        using var third = new LoomoMcpServer(_host, Path.ChangeExtension(_endpoint, ".copy.json"));
        File.Copy(_endpoint, Path.ChangeExtension(_endpoint, ".copy.json"), overwrite: true);
        third.Start();
        Assert.NotEqual(port, third.Port);
        File.Delete(Path.ChangeExtension(_endpoint, ".copy.json"));
    }

    private static StringContent Json(object value) => new(JsonSerializer.Serialize(value), Encoding.UTF8, "application/json");

    private static async Task<JsonElement> PostAsync(HttpClient client, string url, object message)
    {
        using var response = await client.PostAsync(url, Json(message));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return doc.RootElement.Clone();
    }

    private sealed class FakeHost : ILoomoRoomHost
    {
        public List<(string Kind, string Target, int Line)> Calls { get; } = [];
        public bool Fail { get; set; }

        public Task<LoomoRoomResult> ShowFileAsync(string path, int line)
        {
            Calls.Add(("file", path, line));
            return Task.FromResult(new LoomoRoomResult(true, $"shown {path}:{line}"));
        }

        public Task<LoomoRoomResult> ShowUrlAsync(string url)
        {
            Calls.Add(("url", url, 0));
            return Task.FromResult(new LoomoRoomResult(true, "shown"));
        }

        public string ViewerGuide() => "guide";

        public string MotionGuide() => "motion";

        public Task<LoomoRoomResult> ShowViewerAsync(string id)
        {
            Calls.Add(("viewer", id, 0));
            return Task.FromResult(new LoomoRoomResult(true, "shown"));
        }

        public Task<LoomoRoomResult> OpenTerminalAsync(string? directory, string? command, string? name)
        {
            Calls.Add(("terminal", $"{directory}|{command}|{name}", 0));
            return Task.FromResult(new LoomoRoomResult(true, "opened"));
        }

        public Task<LoomoRoomResult> ShowDiffAsync(LoomoCaller? caller, LoomoDiffRequest request)
        {
            Calls.Add(("diff", $"{request.Folder}|{request.Commit}|{request.From}|{request.To}|{request.MergeBase}|{caller?.Tab}", 0));
            return Task.FromResult(new LoomoRoomResult(true, "shown"));
        }

        public Task<LoomoRoomResult> ShowChangesAsync()
        {
            if (Fail)
                throw new IOException("記録を読めません");
            Calls.Add(("changes", "", 0));
            return Task.FromResult(new LoomoRoomResult(true, "shown"));
        }
    }
}
