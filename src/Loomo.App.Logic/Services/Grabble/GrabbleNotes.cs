using System.Text;
using System.Text.Json;

namespace sk0ya.Loomo.App.Services;

/// <summary>
/// Grabble のメモ（ページの状態の JSON、Grabble の app/src/model/types.ts の State）を、Claude に読ませる文にする
/// （MCP の <c>grabble_notes</c>）。読むだけ——書き換える口は無い。見せ方は Grabble の画面と同じ決まり：
/// 行のある項目は人が打った文をそのまま（Claude の要約で削らない）、見出しの項目は見出しの言葉。
/// </summary>
internal static class GrabbleNotes
{
    public const string Empty = "The user has no Grabble notes in this workspace yet (Grabble is a pane where they type thoughts one line at a time).";

    public static string Describe(string? stateJson)
    {
        if (string.IsNullOrWhiteSpace(stateJson))
            return Empty;
        try
        {
            using var doc = JsonDocument.Parse(stateJson);
            return Describe(doc.RootElement);
        }
        catch (JsonException)
        {
            return "The Grabble notes in this workspace could not be read (the saved file is not valid JSON).";
        }
    }

    private static string Describe(JsonElement root)
    {
        var lines = Array(root, "lines")
            // 1つのメモとして貼り付けたもの（コードなど）は改行を含む。箇条書きの段を崩さないよう ⏎ で1行にして返す
            .Select(l => (Id: Str(l, "id"), Text: Str(l, "text").ReplaceLineEndings(" ⏎ ")))
            .Where(l => l.Id.Length > 0)
            .ToList();
        if (lines.Count == 0)
            return Empty;
        if (root.TryGetProperty("sample", out var sample) && sample.ValueKind == JsonValueKind.True)
            return "The user's Grabble pane still shows the built-in sample notes; they have not written their own yet.";
        var text = lines.ToDictionary(l => l.Id, l => l.Text);
        var sb = new StringBuilder();
        sb.AppendLine("Grabble notes in this workspace: lines the user typed without stopping to think, sorted by Grabble into topics. "
            + "Items are the user's own words. Read-only.");

        var placed = new HashSet<string>();
        var questions = new List<string>();
        var hasStruct = root.TryGetProperty("struct", out var st) && st.ValueKind == JsonValueKind.Object;
        if (hasStruct)
        {
            foreach (var island in Array(st, "islands"))
            {
                var nodes = Array(island, "nodes").Select(n => new Node(
                    Str(n, "id"), Str(n, "label"), n.TryGetProperty("parent", out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null,
                    Array(n, "lines").Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!).ToList(),
                    n.TryGetProperty("q", out var q) && q.ValueKind == JsonValueKind.True)).ToList();
                foreach (var n in nodes)
                    placed.UnionWith(n.Lines);
                // 題と同じ言葉の行は、項目でなく題そのものとして持っている（Grabble の settleTitles）
                placed.UnionWith(Array(island, "lines").Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!));
                var shape = Str(island, "shape") == "flow" ? "flow" : "tree";
                sb.AppendLine().AppendLine($"## {Fallback(Str(island, "title"), "(untitled topic)")} ({shape})");
                var byParent = nodes.ToLookup(n => n.Parent ?? "");
                var ids = nodes.Select(n => n.Id).ToHashSet();
                void Write(Node n, int depth, HashSet<string> seen)
                {
                    if (!seen.Add(n.Id))
                        return;
                    var shown = Show(n, text);
                    if (n.Q)
                        questions.Add(shown);
                    sb.AppendLine($"{new string(' ', depth * 2)}- {(n.Q ? "? " : "")}{shown}");
                    foreach (var child in byParent[n.Id])
                        Write(child, depth + 1, seen);
                }
                var seen = new HashSet<string>();
                foreach (var top in nodes.Where(n => n.Parent is null || !ids.Contains(n.Parent)))
                    Write(top, 0, seen);
                var byId = nodes.ToDictionary(n => n.Id);
                foreach (var e in Array(island, "edges"))
                {
                    if (byId.TryGetValue(Str(e, "from"), out var a) && byId.TryGetValue(Str(e, "to"), out var b))
                    {
                        var label = Str(e, "label");
                        sb.AppendLine($"  {Show(a, text)} → {Show(b, text)}{(label.Length > 0 ? $" ({label})" : "")}");
                    }
                }
            }
            var loose = Array(st, "loose").Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!)
                .Where(text.ContainsKey).ToList();
            placed.UnionWith(loose);
            if (loose.Count > 0)
            {
                sb.AppendLine().AppendLine("## Uncategorized (not tied to a topic yet)");
                foreach (var id in loose)
                    sb.AppendLine($"- {text[id]}");
            }
        }

        foreach (var l in lines)
            if (IsQuestion(l.Text) && !questions.Contains(StripQ(l.Text)))
                questions.Add(StripQ(l.Text));
        if (questions.Count > 0)
        {
            sb.AppendLine().AppendLine("## Open questions");
            foreach (var q in questions.Distinct())
                sb.AppendLine($"- {q}");
        }

        var waiting = lines.Where(l => !placed.Contains(l.Id)).ToList();
        if (waiting.Count > 0)
        {
            sb.AppendLine().AppendLine(hasStruct ? "## Typed but not organized yet" : "## Typed (not organized yet)");
            foreach (var l in waiting)
                sb.AppendLine($"- {l.Text}");
        }

        var rules = Array(root, "rules").Select(r => Str(r, "text")).Where(t => t.Length > 0).ToList();
        if (rules.Count > 0)
        {
            sb.AppendLine().AppendLine("## The user's instructions to the organizer");
            foreach (var r in rules)
                sb.AppendLine($"- {r}");
        }
        return sb.ToString().TrimEnd();
    }

    private sealed record Node(string Id, string Label, string? Parent, List<string> Lines, bool Q);

    /// <summary>行のある項目は人が打った文（問いの ? は外す）、見出しの項目は見出しの言葉。</summary>
    private static string Show(Node n, IReadOnlyDictionary<string, string> text)
    {
        var typed = n.Lines.Where(text.ContainsKey).Select(id => n.Q ? StripQ(text[id]) : text[id]).Where(t => t.Length > 0).ToList();
        return typed.Count > 0 ? string.Join(" / ", typed) : Fallback(n.Label, "(untitled)");
    }

    private static bool IsQuestion(string t) => t.TrimStart().StartsWith('?') || t.TrimStart().StartsWith('？');
    private static string StripQ(string t) => t.TrimStart().TrimStart('?', '？').TrimStart();
    private static string Fallback(string s, string fallback) => s.Length > 0 ? s : fallback;

    private static IEnumerable<JsonElement> Array(JsonElement e, string name)
        => e.TryGetProperty(name, out var a) && a.ValueKind == JsonValueKind.Array ? a.EnumerateArray() : [];

    private static string Str(JsonElement e, string name)
        => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
}
