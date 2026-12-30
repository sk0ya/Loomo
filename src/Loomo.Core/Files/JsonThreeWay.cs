using System.Text.Json.Nodes;

namespace sk0ya.Loomo.Core.Files;

/// <summary>
/// JSON の 3 方向の合流：<b>自分が前回から変えたところだけ</b>を、いまのファイルの中身へ当てる（<see cref="ExclusiveFile"/> と組で使う）。
/// オブジェクトは項目ごとに下りていき、値と配列はまとめて 1 つとして扱う。同じ項目を両方が変えていたら、後から書く自分が勝つ。
/// </summary>
public static class JsonThreeWay
{
    /// <param name="before">自分が最後に読んだ・書いた内容。null なら比べる元が無いので <paramref name="mine"/> をそのまま書く。</param>
    /// <param name="mine">自分のいまの内容。</param>
    /// <param name="current">いまのファイルの中身。null（無い・壊れている）なら <paramref name="mine"/> をそのまま書く。</param>
    public static JsonObject Merge(JsonObject? before, JsonObject mine, JsonObject? current)
    {
        if (before is null || current is null)
            return (JsonObject)mine.DeepClone();
        var merged = (JsonObject)current.DeepClone();
        foreach (var (key, value) in mine)
        {
            var had = before.TryGetPropertyValue(key, out var old);
            if (had && JsonNode.DeepEquals(old, value))
                continue;
            merged[key] = value is JsonObject mineChild && old is JsonObject oldChild && merged[key] is JsonObject currentChild
                ? Merge(oldChild, mineChild, currentChild)
                : value?.DeepClone();
        }
        foreach (var (key, _) in before)
            if (!mine.ContainsKey(key))
                merged.Remove(key);
        return merged;
    }
}
