using System.IO;
using System.Text.Json;
using sk0ya.Loomo.Core.Files;

namespace sk0ya.Loomo.App.Services;

/// <summary>箱のファイル一覧の、次に開いたときに戻すもの。</summary>
public sealed class FilesBoardState
{
    /// <summary>1・2・4。</summary>
    public int ColumnCount { get; set; } = 1;
    /// <summary>大きさ（箱の、部屋を並べる区画に対する割合）。</summary>
    public double Width { get; set; } = 0.7;
    public double Height { get; set; } = 0.6;
    /// <summary>左の「場所」の幅。</summary>
    public double PlacesWidth { get; set; } = 220;
    /// <summary>「場所」で畳んでいる見出し。</summary>
    public List<string> CollapsedPlaces { get; set; } = [FilesPlaces.ClosedWorkspaces];
    /// <summary>分けたときの、枚ごとのワークスペースと場所（左上から）。</summary>
    public List<FilesBoardSlot?> Slots { get; set; } = [];
    /// <summary>ワークスペース（プライマリフォルダー）ごとの、見ていた場所と並べ方。</summary>
    public Dictionary<string, FilesColumnSnapshot> Folders { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    internal FilesBoardState Clean()
    {
        if (ColumnCount is not (1 or 2 or 4))
            ColumnCount = 1;
        Width = double.IsFinite(Width) ? Math.Clamp(Width, 0.2, 1) : 0.7;
        Height = double.IsFinite(Height) ? Math.Clamp(Height, 0.2, 1) : 0.6;
        PlacesWidth = double.IsFinite(PlacesWidth) ? Math.Clamp(PlacesWidth, 120, 420) : 220;
        CollapsedPlaces ??= [];
        Slots ??= [];
        Folders = new Dictionary<string, FilesColumnSnapshot>((Folders ?? []).Where(f => f.Value is not null), StringComparer.OrdinalIgnoreCase);
        return this;
    }
}

/// <param name="Folder">ワークスペース（プライマリフォルダー）。</param>
/// <param name="Place">見ていたフォルダー。</param>
/// <param name="Chosen">人が選んで出したか（そうでなければ、開いているワークスペースに譲る）。</param>
public sealed record FilesBoardSlot(string Folder, string? Place, bool Chosen);

/// <summary><see cref="FilesBoardState"/> の置き場（<c>%APPDATA%/Loomo/files.json</c>）。箱がいくつ動いていても、変えたところだけを足す。</summary>
public sealed class FilesBoardStore(string path) : IDisposable
{
    private readonly DeferredWriteQueue _writes = new("LoomoFilesBoardSave");

    public static string DefaultPath() => Path.Combine(LoomoDataPaths.Roaming, "files.json");

    public FilesBoardState Load()
    {
        _writes.Flush();
        try
        {
            return Read(File.Exists(path) ? File.ReadAllText(path) : null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new FilesBoardState();
        }
    }

    public void Update(Action<FilesBoardState> change) => _writes.Enqueue(() =>
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            ExclusiveFile.Update(path, text =>
            {
                var state = Read(text);
                change(state);
                return JsonSerializer.Serialize(state);
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or TimeoutException)
        {
            // 書けなくても一覧は使える（次に開いたとき場所が戻らないだけ）。
        }
    });

    private static FilesBoardState Read(string? text)
    {
        try
        {
            return ((text is null ? null : JsonSerializer.Deserialize<FilesBoardState>(text)) ?? new FilesBoardState()).Clean();
        }
        catch (JsonException)
        {
            return new FilesBoardState();
        }
    }

    public void Dispose()
    {
        _writes.Flush();
        _writes.Dispose();
    }
}
