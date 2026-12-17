using System.IO;
using System.Text;
using System.Text.Json;
using sk0ya.Loomo.Core.Settings;
using sk0ya.Loomo.Services.Grabble;

namespace sk0ya.Loomo.App.Services;

/// <summary>
/// Grabble のペイン（思いついたことを1行ずつ入力すると、Claude が話題ごとに整理する道具）の部屋の側。
/// Grabble は Web のページ（https://github.com/sk0ya/Grabble）で、Loomo はそれを WebView2 に載せ、ページの頼み
/// （ブリッジの op）に答える。約束は Grabble の docs/ブリッジ.md。形は Pochi のブリッジ（<see cref="PochiBridgeFeature"/>）と同じで、
/// ページが <c>{id, op, …}</c> を送り、ここが <c>{id, result}</c> を返す。
/// <list type="bullet">
/// <item><c>claude</c>：裏で <c>claude -p</c> を呼ぶ（<see cref="GrabbleClaude"/>）。API キーは要らない。
///   <c>system</c>（毎回ほぼ同じ指示文）があれば system prompt に分けて渡す——そこだけがキャッシュから読まれる。
///   受け取れることは <c>hello</c> の ops の <c>claudeSystem</c> で名乗る（名乗らないホストには、ページは1通にまとめて送る）。</item>
/// <item><c>stateLoad</c>／<c>stateSave</c>：メモはワークスペースごとに持つ（部屋を切り替えるとメモも切り替わる）。</item>
/// </list>
/// どのワークスペースのメモかは、ページの URL（<c>ws=</c>）で決める。ペインがその時点の部屋を覚えていると、
/// 切り替えの直前に前のページが送った保存が新しい部屋へ書かれてしまう——メッセージの送り主の URL なら取り違えない。
/// </summary>
internal sealed class GrabbleFeature : IDisposable
{
    /// <summary>公開ビルド（Grabble の main への push で deploy-pages.yml が出す）。</summary>
    public const string AppUrl = "https://sk0ya.github.io/Grabble/";

    /// <summary>ここが答える op。<c>hello</c> の応答としてそのまま返す。</summary>
    public static readonly string[] Ops = ["claude", "claudeSystem", "stateLoad", "stateSave"];

    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    private readonly GrabbleStateStore _store;
    private readonly Func<string, string?, string?, Task<GrabbleClaudeResult>> _claude;

    public GrabbleFeature()
        : this(new GrabbleStateStore(Path.Combine(LoomoDataPaths.Roaming, "grabble")),
            (prompt, tier, system) => GrabbleClaude.RunAsync(prompt, tier, system)) { }

    /// <param name="claude">(prompt, tier, system) → 答え。</param>
    public GrabbleFeature(GrabbleStateStore store, Func<string, string?, string?, Task<GrabbleClaudeResult>> claude)
    {
        _store = store;
        _claude = claude;
    }

    /// <summary>読み込み元。環境変数 <c>GRABBLE_DEV_URL</c> があれば、そちら（Grabble の <c>npm run dev</c>）を見る——
    /// 未公開の Grabble の変更を Loomo の中で確かめるための逃げ道（Pochi の <c>POCHI_DEV_URL</c> と同じ）。</summary>
    public static string BaseUrl
    {
        get
        {
            var dev = Environment.GetEnvironmentVariable("GRABBLE_DEV_URL");
            return string.IsNullOrWhiteSpace(dev) ? AppUrl : dev.TrimEnd('/') + "/";
        }
    }

    /// <summary>そのワークスペースのページの URL。色は部屋の明暗に合わせる。</summary>
    public static string PageUri(Guid workspace, bool light)
        => $"{BaseUrl}?host=loomo&ws={workspace:N}&theme={(light ? "light" : "dark")}";

    /// <summary>メッセージの送り主が Grabble のページか（よそへ移ったページの頼みには答えない）。</summary>
    public static bool IsGrabblePage(string? source)
        => source is not null && source.StartsWith(BaseUrl, StringComparison.OrdinalIgnoreCase);

    /// <summary>ページの URL から、どのワークスペースのページかを読む。</summary>
    public static Guid? WorkspaceOf(string? source)
    {
        if (source is null || !Uri.TryCreate(source, UriKind.Absolute, out var uri))
            return null;
        foreach (var part in uri.Query.TrimStart('?').Split('&'))
            if (part.StartsWith("ws=", StringComparison.Ordinal)
                && Guid.TryParseExact(Uri.UnescapeDataString(part[3..]), "N", out var id))
                return id;
        return null;
    }

    /// <summary>ページからのメッセージ 1 つに答える。返り値をそのまま <c>PostWebMessageAsJson</c> へ渡す。
    /// 知らない op・よそのページには <c>result: null</c>（ページは「その op は無い」と受け取る）。</summary>
    public async Task<string> HandleAsync(string messageJson, string? source)
    {
        var id = 0;
        object? result = null;
        try
        {
            using var doc = JsonDocument.Parse(messageJson);
            var root = doc.RootElement;
            if (root.TryGetProperty("id", out var idElement) && idElement.TryGetInt32(out var i))
                id = i;
            var op = root.TryGetProperty("op", out var opElement) ? opElement.GetString() : null;
            if (IsGrabblePage(source))
                result = await AnswerAsync(op, root, WorkspaceOf(source));
        }
        catch (JsonException) { }
        return JsonSerializer.Serialize(new { id, result }, Json);
    }

    private async Task<object?> AnswerAsync(string? op, JsonElement root, Guid? workspace)
    {
        switch (op)
        {
            case "hello":
                return new { app = "loomo", version = 1, ops = Ops };
            case "claude":
            {
                var prompt = Text(root, "prompt");
                if (string.IsNullOrWhiteSpace(prompt))
                    return GrabbleClaudeResult.Fail("頼みごとが空です");
                return await _claude(prompt, Text(root, "tier"), Text(root, "system"));
            }
            case "stateLoad":
                return workspace is { } load ? await _store.LoadAsync(load) : null;
            case "stateSave":
                if (workspace is not { } save || Text(root, "content") is not { } content)
                    return null;
                _store.Save(save, content);
                return true;
            default:
                return null;
        }
    }

    private static string? Text(JsonElement root, string name)
        => root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    /// <summary>その部屋のメモ（ページの状態の JSON）を読む。Claude の <c>grabble_notes</c>（読むだけ）が使う。</summary>
    public Task<string?> LoadNotesAsync(Guid workspace) => _store.LoadAsync(workspace);

    /// <summary>積んである保存を書き終えるまで待つ（終了時）。</summary>
    public void Flush() => _store.Flush();

    public void Dispose() => _store.Dispose();
}

/// <summary>Grabble のメモ（ページの状態の JSON）をワークスペースごとに 1 ファイルで持つ。中身は解釈しない。
/// 書き込みは UI スレッドの外（<see cref="DeferredWriteQueue"/>）。ページは打鍵のたびには保存しない（まとめてから 1 回）が、
/// それでも入力の続く間に何度も来るので、追い越された書き込みは捨てる。</summary>
internal sealed class GrabbleStateStore(string directory) : IDisposable
{
    private readonly DeferredWriteQueue _writes = new("Grabble:state");

    public string PathFor(Guid workspace) => Path.Combine(directory, workspace.ToString("N") + ".json");

    public Task<string?> LoadAsync(Guid workspace) => Task.Run(() =>
    {
        _writes.Flush();   // 積んである書き込みより前を読まない
        try
        {
            var path = PathFor(workspace);
            return File.Exists(path) ? File.ReadAllText(path) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    });

    public void Save(Guid workspace, string content)
        => _writes.Enqueue(new FileWritePlan()
            .EnsureDirectory(directory)
            .WriteAllText(PathFor(workspace), content, new UTF8Encoding(false)));

    public void Flush() => _writes.Flush();

    public void Dispose() => _writes.Dispose();
}
