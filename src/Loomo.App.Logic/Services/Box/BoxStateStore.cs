using System.IO;
using System.Text.Json;

namespace sk0ya.Loomo.App.Services;

/// <summary>箱が次に開いたとき戻す部屋と並び。部屋はワークスペースのプライマリフォルダーで指す。</summary>
internal sealed record BoxState
{
    public string[] Rooms { get; init; } = [];
    public string? Active { get; init; }
    public string? Left { get; init; }
    public string? Right { get; init; }
    /// <summary>左の部屋の幅の割合。</summary>
    public double Ratio { get; init; } = 0.5;
    /// <summary>帯の検索欄で探す場所（<see cref="BoxSearchPlaces"/>）。null なら選んでいるワークスペース。</summary>
    public string? SearchIn { get; init; }
}

/// <summary><see cref="BoxState"/> の置き場（<c>%APPDATA%/Loomo/box.json</c>）。</summary>
internal sealed class BoxStateStore(string path)
{
    public static string DefaultPath() => Path.Combine(LoomoDataPaths.Roaming, "box.json");

    private static System.Threading.Mutex? _owner;

    /// <summary>前回の部屋と並びを受け持つ箱になる。同じデータを使う Loomo が先に受け持っていれば false（プロセスが終わるまで有効）。</summary>
    public static bool TryOwn()
    {
        var name = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(DefaultPath().ToUpperInvariant())))[..16];
        var owner = new System.Threading.Mutex(false, @"Local\sk0ya.Loomo.Box." + name, out var first);
        if (first)
            _owner = owner;
        else
            owner.Dispose();
        return first;
    }

    /// <summary>無い・壊れているときは空。もう無いフォルダーは外す。</summary>
    public BoxState Load()
    {
        try
        {
            if (!File.Exists(path) || JsonSerializer.Deserialize<BoxState>(File.ReadAllText(path), InstanceRelay.Json) is not { } state)
                return new BoxState();
            var ratio = double.IsFinite(state.Ratio) ? Math.Clamp(state.Ratio, 0.1, 0.9) : 0.5;
            return state with
            {
                Rooms = (state.Rooms ?? []).Where(Directory.Exists).Distinct(StringComparer.OrdinalIgnoreCase).ToArray(),
                Ratio = ratio,
            };
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return new BoxState();
        }
    }

    public void Save(BoxState state)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            sk0ya.Loomo.Core.Files.ExclusiveFile.Update(path, _ => JsonSerializer.Serialize(state, InstanceRelay.Json));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or TimeoutException)
        {
            // 書けなくても部屋は使える（次に開いたとき並びが戻らないだけ）。
        }
    }
}
