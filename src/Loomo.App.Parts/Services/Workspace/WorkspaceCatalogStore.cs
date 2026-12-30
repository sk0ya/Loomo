using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using sk0ya.Loomo.Core.Files;
using sk0ya.Loomo.Core.Settings;

namespace sk0ya.Loomo.App.Services;

/// <summary>
/// <b>全体の情報</b>のうちワークスペースの一覧（<c>workspaces.json</c>）。同時に動くすべての Loomo が同じファイルを使うので、
/// 手元の一覧で上書きせず、<b>変えたいことだけ</b>を <see cref="Update"/> に渡す——1 人ずつ入り、いまの一覧を読み直してから
/// 当てて差し替える（<see cref="ExclusiveFile"/>）。別の Loomo が足したワークスペースは消えない。
/// 各ワークスペースの中身は <see cref="WorkspaceRoomStore"/>。
/// </summary>
public sealed class WorkspaceCatalogStore : IDisposable
{
    private const int CurrentVersion = 2;

    private readonly DeferredWriteQueue _writes = new("LoomoWorkspaceCatalog");
    private readonly object _gate = new();
    private string? _lastJson;   // 最後に読めた・書いた一覧。ファイルが壊れていたら、空からでなくここから続ける

    public WorkspaceCatalogStore() : this(DefaultPath()) { }

    public WorkspaceCatalogStore(string filePath) => FilePath = filePath;

    public string FilePath { get; }

    public static string DefaultPath() => Path.Combine(LoomoDataPaths.Roaming, "workspaces.json");

    public void Dispose()
    {
        _writes.Flush();
        _writes.Dispose();
    }

    /// <summary>積んである書き込みが終わるまで待つ。</summary>
    public void Flush() => _writes.Flush();

    /// <summary>いまの一覧（別の Loomo が書いたぶんも入る）。無い・読めないなら null。</summary>
    public WorkspaceIndex? Read()
    {
        _writes.Flush();
        try
        {
            if (ExclusiveFile.Read(FilePath) is not { } json || Parse(json) is not { } index)
                return null;
            lock (_gate) _lastJson = json;
            return index;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>一覧へ変更を 1 つ当てて書く。書き終わってから返る。</summary>
    public void Update(Action<WorkspaceIndex> change)
    {
        _writes.Flush();
        Apply(change);
    }

    /// <summary>同じことを書き出し専用スレッドで行う（打鍵ごとの定期保存・切替）。<paramref name="change"/> は別スレッドで
    /// 走るので、画面の状態を読まず、作り終えた値だけを使うこと。</summary>
    public void UpdateDeferred(Action<WorkspaceIndex> change) => _writes.Enqueue(() => Apply(change));

    private void Apply(Action<WorkspaceIndex> change)
    {
        try
        {
            ExclusiveFile.Update(FilePath, current =>
            {
                string? last;
                lock (_gate) last = _lastJson;
                var index = Parse(current) ?? Parse(last) ?? new WorkspaceIndex();
                index.Version = CurrentVersion;
                change(index);
                var json = JsonSerializer.Serialize(index, WorkspaceStateJsonContext.Default.WorkspaceIndex);
                lock (_gate) _lastJson = json;
                return json;
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 保存は best-effort：書けなくても人の操作は止めない（次の変更でまた書く）。
        }
    }

    private static WorkspaceIndex? Parse(string? json)
    {
        if (json is null) return null;
        try
        {
            var index = JsonSerializer.Deserialize(json, WorkspaceStateJsonContext.Default.WorkspaceIndex);
            return index?.Version == CurrentVersion ? index : null;
        }
        catch (JsonException) { return null; }
    }
}

/// <summary>
/// 起動時の読み込み：全体の一覧と、最後に開いていたワークスペース 1 つの中身だけを読む（他は切り替えるときに読む）。
/// 一覧＋中身の読み込みと System.Text.Json の初回コスト（実機 ~137ms）は WPF の初期化と重ならない位置で払っていたので、
/// App.OnStartup の頭で <see cref="Begin"/> しておくと、その時間が WPF の初期化と並走して消える。
/// </summary>
internal static class WorkspaceStartupLoad
{
    private static Task<WorkspaceState>? _prefetch;

    /// <summary>既定の場所の読み込みを裏で始める。まだ何も書いていない起動直後にだけ呼ぶこと。</summary>
    public static void Begin() => _prefetch ??= Task.Run(() =>
    {
        using var catalog = new WorkspaceCatalogStore();
        using var rooms = new WorkspaceRoomStore();
        return Read(catalog, rooms);
    });

    public static WorkspaceState Load(WorkspaceCatalogStore catalog, WorkspaceRoomStore rooms)
    {
        if (string.Equals(catalog.FilePath, WorkspaceCatalogStore.DefaultPath(), StringComparison.OrdinalIgnoreCase)
            && Interlocked.Exchange(ref _prefetch, null) is { } prefetched)
        {
            // 先読みが落ちていたら黙って通常の経路で読み直す（起動を止めない）。
            try { return prefetched.GetAwaiter().GetResult(); }
            catch { }
        }
        return Read(catalog, rooms);
    }

    private static WorkspaceState Read(WorkspaceCatalogStore catalog, WorkspaceRoomStore rooms)
    {
        if ((catalog.Read() ?? MigrateSingleFile(catalog, rooms)) is not { } index)
            return new WorkspaceState();
        return new WorkspaceState
        {
            ActiveWorkspaceId = index.ActiveWorkspaceId,
            Workspaces = index.Workspaces.Select(s =>
                (s.Id == index.ActiveWorkspaceId ? Detailed(rooms, s) : null) ?? s.ToSnapshot()).ToList()
        };
    }

    /// <summary>中身を読む。ピン留めと表示名は一覧が正（中身の側に残っているのは、最後に書いたときの古い写し）。</summary>
    private static WorkspaceSnapshot? Detailed(WorkspaceRoomStore rooms, WorkspaceSummary summary)
    {
        if (rooms.LoadWorkspace(summary.Id) is not { } loaded)
            return null;
        (loaded.Pinned, loaded.CustomName) = (summary.Pinned, summary.CustomName);
        return loaded;
    }

    /// <summary>一覧と中身が 1 つのファイルだった頃の保存を、一度だけ読んで 2 つへ分ける。</summary>
    private static WorkspaceIndex? MigrateSingleFile(WorkspaceCatalogStore catalog, WorkspaceRoomStore rooms)
    {
        try
        {
            if (ExclusiveFile.Read(catalog.FilePath) is not { } json
                || JsonSerializer.Deserialize(json, WorkspaceStateJsonContext.Default.WorkspaceState) is not { } legacy)
                return null;
            foreach (var workspace in legacy.Workspaces)
                rooms.Save(workspace);   // 中身を先に。途中で落ちても、元のファイルがまだ残っている
            catalog.Update(index =>
            {
                index.ActiveWorkspaceId = legacy.ActiveWorkspaceId;
                foreach (var workspace in legacy.Workspaces)
                    index.Record(WorkspaceSummary.From(workspace));
            });
            return catalog.Read();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }
}
