using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using sk0ya.Loomo.Core.Viewers;
using sk0ya.Loomo.Core.Files;
using sk0ya.Loomo.Core.Settings;

namespace sk0ya.Loomo.Services.Viewers;

/// <summary>読めたViewer、または読めなかった理由（書いた Claude がそのまま直せる英語）。</summary>
public sealed record ViewerEntry(string Id, ViewerManifest? Manifest, string? Error)
{
    public string Title => Manifest?.Title ?? Id;
}

/// <summary>
/// Viewerの置き場（§44.2）。<c>%APPDATA%/Loomo/viewers/&lt;id&gt;/</c> に <c>viewer.json</c> と <c>index.html</c>。
/// <b>ワークスペースの中には置かない</b>——人のリポジトリに頼まれずにファイルを増やさない。
/// ディスクを読むので UI スレッドの打鍵の経路からは呼ばない（Viewerを開く・一覧を出すときだけ）。
/// </summary>
public sealed class ViewerStore
{
    public const string ManifestFileName = "viewer.json";
    /// <summary>Viewerごとの小さな置き場（<c>loomo.state</c>）。Viewerのフォルダーの中に置き、ページには配らない。</summary>
    public const string StateFileName = ".state.json";
    public const int MaxStateBytes = 256 * 1024;

    public ViewerStore(string? root = null)
    {
        Root = root ?? Path.Combine(
            LoomoDataPaths.Roaming, "viewers");
    }

    public string Root { get; }

    public string FolderOf(string id) => Path.Combine(Root, id);

    /// <summary>置いてあるViewerを全部（名前順）。<c>viewer.json</c> の無いフォルダーはViewerではない。</summary>
    public IReadOnlyList<ViewerEntry> List()
    {
        try
        {
            if (!Directory.Exists(Root))
                return [];
            return Directory.EnumerateDirectories(Root)
                .Select(Path.GetFileName)
                .Where(name => ViewerManifest.IsValidId(name) && File.Exists(Path.Combine(Root, name!, ManifestFileName)))
                .OrderBy(name => name, StringComparer.Ordinal)
                .Select(name => Find(name!))
                .ToArray();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>前の版の Loomo が自分で置いた Viewer（動き・言いつけ。2026-12-31 に撤去）を片付ける。印（<c>builtIn</c>）の無い、
    /// 人や Claude が同じ名前で作ったものには触らない。消すのは Loomo が置いた 2 ファイルだけ。</summary>
    public void RemoveRetired()
    {
        foreach (var id in new[] { "motion", "orders" })
        {
            try
            {
                var manifest = Path.Combine(FolderOf(id), ManifestFileName);
                if (!File.Exists(manifest) || !File.ReadAllText(manifest).Contains("\"builtIn\"", StringComparison.Ordinal))
                    continue;
                File.Delete(Path.Combine(FolderOf(id), "index.html"));
                File.Delete(manifest);
                if (!Directory.EnumerateFileSystemEntries(FolderOf(id)).Any())
                    Directory.Delete(FolderOf(id));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* 次の起動でまた試す */ }
        }
    }

    public ViewerEntry Find(string id)
    {
        if (!ViewerManifest.IsValidId(id))
            return new ViewerEntry(id, null, $"Invalid viewer id \"{id}\": use lowercase letters, digits and hyphens.");
        var path = Path.Combine(FolderOf(id), ManifestFileName);
        try
        {
            if (!File.Exists(path))
                return new ViewerEntry(id, null, $"No viewer named \"{id}\": {path} does not exist.");
            var manifest = ViewerManifest.Parse(id, File.ReadAllText(path), out var error);
            if (manifest is not null && !File.Exists(Path.Combine(FolderOf(id), "index.html")))
                return new ViewerEntry(id, null, $"The viewer \"{id}\" has no index.html next to viewer.json.");
            return new ViewerEntry(id, manifest, error);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new ViewerEntry(id, null, $"Could not read {path}: {ex.Message}");
        }
    }

    /// <summary>Viewerのページが頼んだ相対パスを、Viewerのフォルダーの中のファイルへ解く。外へ出るパス・置き場のファイル・
    /// 無いファイルは null。</summary>
    public string? ResolveFile(string id, string relativePath)
    {
        if (!ViewerManifest.IsValidId(id) || relativePath.Length == 0)
            return null;
        try
        {
            var folder = Path.GetFullPath(FolderOf(id)) + Path.DirectorySeparatorChar;
            var full = Path.GetFullPath(Path.Combine(folder, relativePath.Replace('/', Path.DirectorySeparatorChar)));
            if (!full.StartsWith(folder, StringComparison.OrdinalIgnoreCase))
                return null;
            if (string.Equals(Path.GetFileName(full), StateFileName, StringComparison.OrdinalIgnoreCase))
                return null;
            return File.Exists(full) ? full : null;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }

    /// <summary>Viewerの置き場の中身（JSON の文字列。無ければ <c>null</c> という JSON）。</summary>
    public string ReadState(string id)
    {
        try
        {
            var path = Path.Combine(FolderOf(id), StateFileName);
            if (!File.Exists(path))
                return "null";
            var text = File.ReadAllText(path);
            using var _ = JsonDocument.Parse(text);
            return text;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return "null";
        }
    }

    public bool WriteState(string id, string json)
    {
        if (!ViewerManifest.IsValidId(id) || json.Length > MaxStateBytes || !Directory.Exists(FolderOf(id)))
            return false;
        try
        {
            using var _ = JsonDocument.Parse(json);
            var path = Path.Combine(FolderOf(id), StateFileName);
            var temp = path + ".tmp";
            File.WriteAllText(temp, json);
            File.Move(temp, path, overwrite: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return false;
        }
    }
}

/// <summary>
/// Viewerについてこの PC が覚えていること（§44.2）：<b>許した指紋</b>・開いているViewer・開いた回数（日別）。
/// <c>%APPDATA%/Loomo/viewers-state.json</c> 1 つ。Viewerのフォルダーの中には置かない——Viewerを書く Claude が
/// 自分で自分を許せてしまう。読み書きはViewerを開く・閉じるときだけで、小さいのでその場で書く。
/// </summary>
public sealed class ViewerRoomState
{
    /// <summary>これだけ開かれなかったViewerは「枯れたViewer」へ下げる（消さない。開けば戻る）。</summary>
    public const int WitherDays = 30;
    private const int KeepUsageDays = 120;

    private readonly string _path;
    private readonly object _gate = new();
    private JsonObject _root;

    public ViewerRoomState(string? path = null)
    {
        _path = path ?? Path.Combine(
            LoomoDataPaths.Roaming, "viewers-state.json");
        _root = Load(_path);
    }

    private static JsonObject Load(string path)
    {
        try
        {
            if (File.Exists(path) && JsonNode.Parse(File.ReadAllText(path)) is JsonObject root)
                return root;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
        return new JsonObject();
    }

    private JsonObject Section(string name)
    {
        if (_root[name] is JsonObject existing)
            return existing;
        var created = new JsonObject();
        _root[name] = created;
        return created;
    }

    /// <summary>変える前に入る：別の Loomo が許した・開いた記録を読み直してから、自分の 1 つを足す（丸ごと上書きしない）。</summary>
    private IDisposable Begin()
    {
        var turn = ExclusiveFile.Enter(_path);
        if (File.Exists(_path) && Load(_path) is { Count: > 0 } current)
            _root = current;
        return turn;
    }

    private void Save()
    {
        try
        {
            var json = _root.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
            ExclusiveFile.Update(_path, _ => json);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* 覚えられなくてもViewerは動く */ }
    }

    public bool IsApproved(ViewerManifest manifest)
    {
        lock (_gate)
            return Section("approved")[manifest.Id] is JsonValue value && value.TryGetValue<string>(out var print)
                && print == manifest.Fingerprint;
    }

    public void Approve(ViewerManifest manifest)
    {
        lock (_gate)
        {
            using var turn = Begin();
            Section("approved")[manifest.Id] = manifest.Fingerprint;
            Save();
        }
    }

    /// <summary>開いているViewer（タブの並び順）と、前に出ているViewer。パスから開いたタブは <see cref="ViewerPath.KeyOf"/> の形。</summary>
    public (IReadOnlyList<string> Open, string? Active) OpenViewers
    {
        get
        {
            lock (_gate)
            {
                var open = (_root["open"] as JsonArray)?
                    .Select(node => node is JsonValue value && value.TryGetValue<string>(out var id) ? id : null)
                    .Where(id => ViewerManifest.IsValidId(id) || ViewerPath.TryParseKey(id, out _) || ViewerPath.TryParseUrlKey(id, out _)).Select(id => id!)
                    .Distinct(StringComparer.OrdinalIgnoreCase).ToArray() ?? [];
                var active = _root["active"] is JsonValue a && a.TryGetValue<string>(out var text) ? text : null;
                return (open, active);
            }
        }
    }

    public void SetOpenViewers(IEnumerable<string> open, string? active)
    {
        lock (_gate)
        {
            using var turn = Begin();
            _root["open"] = new JsonArray(open.Select(id => (JsonNode)id).ToArray());
            _root["active"] = active;
            Save();
        }
    }

    /// <summary>Viewerを開いた（タブを新しく出した）ことを数える。</summary>
    public void RecordOpened(string id, DateTime today)
    {
        lock (_gate)
        {
            using var turn = Begin();
            var usage = Section("usage");
            if (usage[id] is not JsonObject days)
                usage[id] = days = new JsonObject();
            var key = today.ToString("yyyy-MM-dd");
            days[key] = (days[key] is JsonValue value && value.TryGetValue<int>(out var count) ? count : 0) + 1;
            var oldest = today.AddDays(-KeepUsageDays).ToString("yyyy-MM-dd");
            foreach (var stale in days.Select(pair => pair.Key).Where(day => string.CompareOrdinal(day, oldest) < 0).ToArray())
                days.Remove(stale);
            Save();
        }
    }

    /// <summary>最後に開いた日。一度も開いていなければ null。</summary>
    public DateTime? LastOpened(string id)
    {
        lock (_gate)
        {
            if (Section("usage")[id] is not JsonObject days || days.Count == 0)
                return null;
            var last = days.Select(pair => pair.Key).Max(StringComparer.Ordinal);
            return DateTime.TryParseExact(last, "yyyy-MM-dd", null, System.Globalization.DateTimeStyles.None, out var day)
                ? day : null;
        }
    }

    /// <summary>枯れたか：最後に開いてから（開いたことが無ければ、置かれてから）<see cref="WitherDays"/> 日たった。</summary>
    public bool IsWithered(string id, DateTime createdAt, DateTime today)
        => (today.Date - (LastOpened(id) ?? createdAt).Date).TotalDays >= WitherDays;
}
