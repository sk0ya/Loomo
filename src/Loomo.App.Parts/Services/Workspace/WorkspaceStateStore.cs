using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.Core.Settings;

namespace sk0ya.Loomo.App.Services;

/// <summary>workspaces.json（実機で 380KB 規模）の<b>読み書き</b>用 System.Text.Json ソースジェネレータ文脈。
/// 起動時、ShellViewModel 解決中（初フレーム前）に <see cref="WorkspaceStateStore.Load"/> がこの巨大JSONを
/// デシリアライズし、ワークスペース切替のたびに <see cref="WorkspaceStateStore.Save"/> が同サイズを直列化するため、
/// リフレクションのメタデータ生成コストを両経路から外す。enum は数値・camelCase・インデント付きで
/// 既存ファイルとバイト一致する（書込経路をリフレクションから移しても出力フォーマットは変わらない）。</summary>
[JsonSourceGenerationOptions(WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(WorkspaceState))]
[JsonSerializable(typeof(WorkspaceIndex))]
[JsonSerializable(typeof(WorkspaceSummary))]
internal partial class WorkspaceStateJsonContext : JsonSerializerContext;

public sealed class WorkspaceStateStore : IDisposable
{
    private readonly string _filePath;
    private readonly string _workspaceDirectory;
    private readonly string _removedDirectory;
    private readonly DeferredWriteQueue _writes = new("LoomoWorkspaceSave");

    public WorkspaceStateStore() : this(DefaultPath()) { }

    public WorkspaceStateStore(string filePath)
    {
        _filePath = filePath;
        _workspaceDirectory = Path.Combine(Path.GetDirectoryName(filePath)!, "workspaces");
        _removedDirectory = Path.Combine(Path.GetDirectoryName(filePath)!, "workspaces-removed");
    }

    /// <summary>積んである書き出しを待ってから終わる（終了時に下書きを落とさない）。</summary>
    public void Dispose()
    {
        _writes.Flush();
        _writes.Dispose();
    }

    public static string DefaultPath() => Path.Combine(
        LoomoDataPaths.Roaming, "workspaces.json");

    // 起動時の先読み。索引＋アクティブぶんの読込と System.Text.Json の初回コスト（実機 ~137ms）は
    // WPF の初期化と重ならない位置（ShellViewModel 解決中）で払っていた。App.OnStartup の頭で
    // これを始めておくと、その時間が WPF 初期化と並走して消える。
    private static Task<WorkspaceState>? _startupLoad;

    /// <summary>既定パスの起動時読込をバックグラウンドで先に始める（結果は最初の
    /// <see cref="LoadForStartup"/> が受け取る）。まだ書き出しが一つも無い起動直後にだけ呼ぶこと。</summary>
    public static void BeginStartupLoad()
    {
        if (_startupLoad is not null) return;
        var path = DefaultPath();
        _startupLoad = Task.Run(() =>
        {
            using var store = new WorkspaceStateStore(path);
            return store.ReadForStartup();
        });
    }

    public WorkspaceState Load()
    {
        _writes.Flush();   // 積んである書き出しより前の内容を読まない
        if (!File.Exists(_filePath))
            return new WorkspaceState();

        try
        {
            var json = File.ReadAllText(_filePath);
            var index = JsonSerializer.Deserialize(json, WorkspaceStateJsonContext.Default.WorkspaceIndex);
            if (index?.Version == 2)
            {
                return new WorkspaceState
                {
                    ActiveWorkspaceId = index.ActiveWorkspaceId,
                    Workspaces = index.Workspaces.Select(summary =>
                    {
                        var workspace = LoadWorkspace(summary.Id) ?? summary.ToSnapshot();
                        foreach (var tab in workspace.EditorTabs)
                            tab.Text = tab.LoadText();
                        return workspace;
                    }).ToList()
                };
            }

            return JsonSerializer.Deserialize(json, WorkspaceStateJsonContext.Default.WorkspaceState)
                ?? new WorkspaceState();
        }
        catch
        {
            return new WorkspaceState();
        }
    }

    /// <summary>起動用。一覧とアクティブなワークスペースだけを読み、他の詳細は切替時まで遅延する。
    /// <see cref="BeginStartupLoad"/> で先読みが始まっていればその結果を受け取る（待ちになるのは
    /// まだ終わっていないときだけ）。</summary>
    public WorkspaceState LoadForStartup()
    {
        if (string.Equals(_filePath, DefaultPath(), StringComparison.OrdinalIgnoreCase)
            && Interlocked.Exchange(ref _startupLoad, null) is { } prefetched)
        {
            // 先読みが落ちていたら黙って通常経路で読み直す（起動を止めない）。
            try { return prefetched.GetAwaiter().GetResult(); }
            catch { }
        }

        return ReadForStartup();
    }

    private WorkspaceState ReadForStartup()
    {
        _writes.Flush();
        if (!File.Exists(_filePath)) return new WorkspaceState();
        try
        {
            var json = File.ReadAllText(_filePath);
            var index = JsonSerializer.Deserialize(json, WorkspaceStateJsonContext.Default.WorkspaceIndex);
            if (index?.Version == 2)
            {
                return new WorkspaceState
                {
                    ActiveWorkspaceId = index.ActiveWorkspaceId,
                    Workspaces = index.Workspaces.Select(s => s.Id == index.ActiveWorkspaceId
                        ? LoadWorkspace(s.Id) ?? s.ToSnapshot()
                        : s.ToSnapshot()).ToList()
                };
            }

            // 旧形式は一度だけ全読込し、直ちに分割形式へ移行する。
            var legacy = JsonSerializer.Deserialize(json, WorkspaceStateJsonContext.Default.WorkspaceState)
                ?? new WorkspaceState();
            Save(legacy);
            return legacy;
        }
        catch { return new WorkspaceState(); }
    }

    public WorkspaceSnapshot? LoadWorkspace(Guid id)
    {
        _writes.Flush();
        var path = StatePath(id);
        if (!File.Exists(path)) return null;
        try
        {
            var state = JsonSerializer.Deserialize(
                File.ReadAllText(path), WorkspaceStateJsonContext.Default.WorkspaceState);
            var workspace = state?.Workspaces.FirstOrDefault();
            if (workspace is null) return null;
            workspace.IsDetailsLoaded = true;
            foreach (var tab in workspace.EditorTabs)
            {
                var draft = DraftPath(id, tab.Id);
                if (File.Exists(draft)) tab.DeferredTextPath = draft;
            }
            return workspace;
        }
        catch { return null; }
    }

    /// <summary>ワークスペース詳細をバックグラウンドで読む。JSON の読み込みは UI スレッドで行わない。</summary>
    public Task<WorkspaceSnapshot?> LoadWorkspaceAsync(Guid id, CancellationToken ct = default)
        => Task.Run(() => LoadWorkspace(id), ct);

    /// <summary>状態を同期でディスクへ書き出す。書込直後の <see cref="Load"/>（別インスタンス含む）が
    /// 確実に最新を読めるよう、あえて同期のまま（read-after-write の耐久性契約）。直列化はソース
    /// ジェネレータ経路でリフレクションコストを外す。呼び出し回数は切替経路側で間引く。
    /// <para>積んである遅延書き出し（<see cref="SaveDeferred"/>）を先に片付けてから書く——順序が入れ替わると、
    /// 古い計画がここで書いたものを上書きする。</para></summary>
    public void Save(WorkspaceState state)
    {
        _writes.Flush();
        BuildSavePlan(state).Execute();
    }

    /// <summary>
    /// 状態の<b>組み立てだけ</b>を呼び出しスレッドで行い、ディスクへの書き出しは書き出し専用スレッドへ回す。
    /// 打鍵・タブ切替のたびに走る定期保存の入口はこちら（実測で 1 回 9〜10ms のうち大半が下書きの書き出し＝
    /// ディスク。UI スレッドで払う理由がない。§31.15）。
    /// <para>読み直しの直前など、確実にディスクへ載っていてほしい場所では <see cref="Flush"/> を通すこと。
    /// <see cref="Save"/>／<see cref="Load"/>／<see cref="DeleteWorkspace"/> は自分で通す。</para>
    /// </summary>
    public void SaveDeferred(WorkspaceState state) => _writes.Enqueue(BuildSavePlan(state));

    /// <summary>積んである遅延書き出しが終わるまで待つ。</summary>
    public void Flush() => _writes.Flush();

    private FileWritePlan BuildSavePlan(WorkspaceState state)
    {
        var plan = new FileWritePlan()
            .EnsureDirectory(Path.GetDirectoryName(_filePath)!)
            .EnsureDirectory(_workspaceDirectory);

        foreach (var workspace in state.Workspaces.Where(w => w.IsDetailsLoaded))
            PlanWorkspace(plan, workspace);

        var index = new WorkspaceIndex
        {
            Version = 2,
            ActiveWorkspaceId = state.ActiveWorkspaceId,
            Workspaces = state.Workspaces.Select(WorkspaceSummary.From).ToList()
        };
        return plan.WriteAllText(_filePath,
            JsonSerializer.Serialize(index, WorkspaceStateJsonContext.Default.WorkspaceIndex));
    }

    /// <summary>削除したワークスペースを戻せる期間（§24.135）。</summary>
    public static readonly TimeSpan KeepRemovedFor = TimeSpan.FromDays(30);

    private const string RemovedSummaryFile = "removed.json";

    /// <summary>保存先から外す。<paramref name="summary"/> を渡すと、消さずに脇へ移して <see cref="KeepRemovedFor"/> の
    /// あいだ戻せるようにする（配置・タブ・未保存の編集ごと・§24.135）。</summary>
    public void DeleteWorkspace(Guid id, WorkspaceSummary? summary = null)
    {
        _writes.Flush();   // 消した先を、積んである計画に書き戻させない
        PurgeRemoved(DateTime.UtcNow);
        var dir = WorkspacePath(id);
        if (!Directory.Exists(dir)) return;
        if (summary is not null)
        {
            try
            {
                File.WriteAllText(Path.Combine(dir, RemovedSummaryFile),
                    JsonSerializer.Serialize(summary, WorkspaceStateJsonContext.Default.WorkspaceSummary));
                Directory.CreateDirectory(_removedDirectory);
                var target = RemovedPath(id);
                if (Directory.Exists(target)) Directory.Delete(target, recursive: true);
                Directory.Move(dir, target);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // 移せなければ残しておく。一覧からは外れているので開かれないが、未保存の編集を消すよりよい。
            }
            return;
        }
        Directory.Delete(dir, recursive: true);
    }

    /// <summary>戻せるワークスペース。新しく削除した順。</summary>
    public IReadOnlyList<RemovedWorkspace> ListRemoved()
    {
        if (!Directory.Exists(_removedDirectory)) return [];
        var list = new List<RemovedWorkspace>();
        foreach (var dir in Directory.EnumerateDirectories(_removedDirectory))
        {
            try
            {
                var file = Path.Combine(dir, RemovedSummaryFile);
                if (JsonSerializer.Deserialize(File.ReadAllText(file), WorkspaceStateJsonContext.Default.WorkspaceSummary) is { } summary)
                    list.Add(new RemovedWorkspace(summary, File.GetLastWriteTimeUtc(file)));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
        }
        return list.OrderByDescending(r => r.RemovedUtc).ToList();
    }

    /// <summary>脇へ移した保存を元の場所へ戻す。戻せたら true。</summary>
    public bool RestoreRemoved(Guid id)
    {
        _writes.Flush();
        var dir = WorkspacePath(id);
        if (!Directory.Exists(RemovedPath(id)) || Directory.Exists(dir)) return false;
        try
        {
            Directory.CreateDirectory(_workspaceDirectory);
            Directory.Move(RemovedPath(id), dir);
            File.Delete(Path.Combine(dir, RemovedSummaryFile));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return Directory.Exists(dir); }
    }

    internal void PurgeRemoved(DateTime nowUtc)
    {
        foreach (var removed in ListRemoved().Where(r => nowUtc - r.RemovedUtc > KeepRemovedFor))
        {
            try { Directory.Delete(RemovedPath(removed.Summary.Id), recursive: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    private string RemovedPath(Guid id) => Path.Combine(_removedDirectory, id.ToString("N"));

    private void PlanWorkspace(FileWritePlan plan, WorkspaceSnapshot workspace)
    {
        var dir = WorkspacePath(workspace.Id);
        var drafts = Path.Combine(dir, "drafts");
        plan.EnsureDirectory(drafts);

        // 旧 single-editor 形式を保存時点で新しいタブ形式へ確定させる。本文を state.json から
        // 除外する前に draft へ書くため、移行直後にプロセスが終了しても未保存内容を失わない。
        if (workspace.EditorTabs.Count == 0
            && (!string.IsNullOrWhiteSpace(workspace.Editor.FilePath)
                || workspace.Editor.Text is not null
                || workspace.Editor.IsModified))
        {
            workspace.EditorTabs.Add(new EditorTabSnapshot
            {
                FilePath = workspace.Editor.FilePath,
                Text = workspace.Editor.Text,
                Title = string.IsNullOrWhiteSpace(workspace.Editor.FilePath)
                    ? "Untitled"
                    : Path.GetFileName(workspace.Editor.FilePath),
                IsModified = workspace.Editor.IsModified,
                IsActive = true
            });
        }

        foreach (var tab in workspace.EditorTabs)
        {
            var draft = DraftPath(workspace.Id, tab.Id);
            if (tab.IsModified || string.IsNullOrWhiteSpace(tab.FilePath))
            {
                if (tab.Text is not null)
                    plan.WriteAllText(draft, tab.Text);
                else if (tab.DeferredTextPath is { } source
                         && !string.Equals(source, draft, StringComparison.OrdinalIgnoreCase))
                    plan.CopyIfExists(source, draft);
                tab.DeferredTextPath = draft;
            }
            else
            {
                plan.DeleteIfExists(draft);
                tab.DeferredTextPath = null;
            }
        }

        var liveDrafts = workspace.EditorTabs.Select(t => t.Id.ToString("N") + ".txt")
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        plan.PruneDirectory(drafts, "*.txt", liveDrafts);

        // state.json はメタデータのみ。本文は drafts に置き、タブ実体化時に読む。
        var text = workspace.EditorTabs.Select(t => t.Text).ToArray();
        var legacyText = workspace.Editor.Text;
        try
        {
            foreach (var tab in workspace.EditorTabs) tab.Text = null;
            workspace.Editor.Text = null;
            var wrapper = new WorkspaceState { Workspaces = [workspace] };
            plan.WriteAllText(Path.Combine(dir, "state.json"),
                JsonSerializer.Serialize(wrapper, WorkspaceStateJsonContext.Default.WorkspaceState));
        }
        finally
        {
            for (var i = 0; i < workspace.EditorTabs.Count; i++)
                workspace.EditorTabs[i].Text = text[i];
            workspace.Editor.Text = legacyText;
        }
    }

    private string WorkspacePath(Guid id) => Path.Combine(_workspaceDirectory, id.ToString("N"));
    private string StatePath(Guid id) => Path.Combine(WorkspacePath(id), "state.json");
    private string DraftPath(Guid workspaceId, Guid tabId) =>
        Path.Combine(WorkspacePath(workspaceId), "drafts", tabId.ToString("N") + ".txt");
}

public sealed class WorkspaceIndex
{
    public int Version { get; set; }
    public Guid? ActiveWorkspaceId { get; set; }
    public List<WorkspaceSummary> Workspaces { get; set; } = new();
}

/// <summary>一覧から削除して、まだ戻せるワークスペース（§24.135）。</summary>
public sealed record RemovedWorkspace(WorkspaceSummary Summary, DateTime RemovedUtc)
{
    public string Label => Summary.CustomName is { Length: > 0 } name ? name : Summary.Name;
}

public sealed class WorkspaceSummary
{
    public Guid Id { get; set; }
    public string RootPath { get; set; } = "";
    public string Name { get; set; } = "";
    public DateTime LastUsedUtc { get; set; }
    public bool Pinned { get; set; }
    public string? CustomName { get; set; }

    /// <summary>マルチルートの追加フォルダー（プライマリ以外）のパス。詳細（state.json）を読まずに
    /// 一覧へ出せるよう索引（workspaces.json）側にも持つ。null は「まだ分からない」＝この項目より前に
    /// 書かれた索引で、空リスト（追加フォルダー無し）とは区別する（一覧を開いたときに一度だけ拾い直す）。</summary>
    public List<string>? AdditionalFolders { get; set; }

    /// <summary><see cref="WorkspaceSnapshot.WorktreeOf"/> の索引側の写し（一覧で本体の下に畳むのに、
    /// 詳細を読まずに要る）。</summary>
    public string? WorktreeOf { get; set; }

    public static WorkspaceSummary From(WorkspaceSnapshot s) => new()
    {
        Id = s.Id, RootPath = s.RootPath, Name = s.Name, LastUsedUtc = s.LastUsedUtc,
        Pinned = s.Pinned, CustomName = s.CustomName, WorktreeOf = s.WorktreeOf,
        // 未読込のままなら索引から復元した値（未確認なら null）をそのまま書き戻す。
        AdditionalFolders = s.IsDetailsLoaded ? s.FolderPaths.ToList() : s.CachedAdditionalFolders
    };
    public WorkspaceSnapshot ToSnapshot() => new()
    {
        Id = Id, RootPath = RootPath, Name = Name, LastUsedUtc = LastUsedUtc,
        Pinned = Pinned, CustomName = CustomName, WorktreeOf = WorktreeOf,
        CachedAdditionalFolders = AdditionalFolders, IsDetailsLoaded = false
    };
}

public sealed class WorkspaceState
{
    public Guid? ActiveWorkspaceId { get; set; }
    public List<WorkspaceSnapshot> Workspaces { get; set; } = new();
}

public sealed class WorkspaceSnapshot
{
    [JsonIgnore] public bool IsDetailsLoaded { get; set; } = true;
    public Guid Id { get; set; } = Guid.NewGuid();
    public string RootPath { get; set; } = "";

    /// <summary>フォルダ名。<c>CaptureInto</c> が保存のたびに実フォルダ名で上書きする
    /// （手で付けた表示名は <see cref="CustomName"/> 側に持つ）。</summary>
    public string Name { get; set; } = "";

    /// <summary>ユーザーが付けた表示名。null／空ならフォルダ名（<see cref="Name"/>）を表示する。
    /// 同名フォルダのワークスペースを複数開いたときに見分けるためのもの。</summary>
    public string? CustomName { get; set; }

    /// <summary>切替ポップアップの一覧で上部に固定する（ピン留め）。</summary>
    public bool Pinned { get; set; }

    public DateTime LastUsedUtc { get; set; } = DateTime.UtcNow;

    /// <summary>この部屋が git の（本体以外の）ワークツリー用に写して作ったものなら、<b>本体のワークツリーの
    /// パス</b>（§24.17.1）。一覧で本体の部屋の下に畳む・ワークツリーが消えたら一緒に片付ける、の目印。
    /// null は普通の部屋。部屋の Id ではなくパスで持つのは、本体の部屋が後から作られても・消されても
    /// 目印が宙に浮かないため（本体の部屋はルートで引ける）。</summary>
    public string? WorktreeOf { get; set; }

    /// <summary>詳細（state.json）が未読込のときに一覧へ出す追加フォルダー。索引から復元した値で、
    /// null は未確認（この項目より前に書かれた索引）。読むときは <see cref="FolderPaths"/> を使う。</summary>
    [JsonIgnore] public List<string>? CachedAdditionalFolders { get; set; }

    /// <summary>一覧表示用の追加フォルダー（プライマリ以外）。詳細を読み込んでいれば実体から、
    /// まだなら索引の値から返す。</summary>
    [JsonIgnore]
    public IReadOnlyList<string> FolderPaths => IsDetailsLoaded
        ? AdditionalFolders.Select(f => f.FolderPath).Where(p => !string.IsNullOrWhiteSpace(p)).ToList()
        : CachedAdditionalFolders ?? [];

    public EditorSnapshot Editor { get; set; } = new();
    public List<EditorTabSnapshot> EditorTabs { get; set; } = new();

    /// <summary>この部屋のエディタのタブを一度でも復元したか（§24.98）。初めての復元でタブが 1 枚も無いときだけ、
    /// ルートの README を開いておく——戻ってきた部屋は復元が優先なので、タブを全部閉じた部屋に README を出し直さない。</summary>
    public bool EditorTabsInitialized { get; set; }

    /// <summary>抜粋タブ（§35.3）。中身は持たず、元ファイルと行の範囲だけを残して開くときに組み直す。
    /// <see cref="EditorTabs"/> とは別の列にするのは、古い本体がこれを空の Untitled タブとして開かないため。</summary>
    public List<ExcerptTabSnapshot> ExcerptTabs { get; set; } = new();
    public List<BrowserTabSnapshot> BrowserTabs { get; set; } = new();

    /// <summary>ターミナルタブ（§34）。シェル自体は常駐ホストが生かしているので、ここに残すのは
    /// 「どのタブがあったか」——再接続の鍵になるタブ ID と、人が付けた名前、ホストに居なかったとき
    /// （OS の再起動など）に新しいシェルを立てる cwd だけ。画面はホストが持っている。</summary>
    public List<TerminalTabSnapshot> TerminalTabs { get; set; } = new();
    public Guid? ActiveTerminalTabId { get; set; }

    /// <summary>Terminal ペイン内部の分割木。<see cref="TerminalTabs"/> の ID を指す。</summary>
    public ViewportNodeSnapshot? TerminalViewLayout { get; set; }
    /// <summary>このワークスペースで開いている切り離しウィンドウ。</summary>
    public List<DetachedWindowSnapshot> DetachedWindows { get; set; } = new();

    /// <summary>このワークスペース内で最近開いたファイル。保存するのはルート番号と相対パスだけで、
    /// ワークスペース外のパスやファイル内容は保存しない。</summary>
    public List<RecentPathSnapshot> RecentFiles { get; set; } = new();

    /// <summary>このワークスペース内でよく開いたフォルダー。利用回数と最終利用時刻を持つ。</summary>
    public List<RecentPathSnapshot> FrequentFolders { get; set; } = new();

    /// <summary>FolderTree でピン留めしたフォルダ（フルパス）。ルート切替 ComboBox の候補になる
    /// （プライマリフォルダーぶん。プライマリ以外は <see cref="AdditionalFolders"/> 側に持つ）。</summary>
    public List<string> PinnedFolders { get; set; } = new();

    /// <summary>FolderTree の表示中ルート。null ならワークスペースルートを表示する
    /// （プライマリフォルダーぶん。プライマリ以外は <see cref="AdditionalFolders"/> 側に持つ）。</summary>
    public string? TreeRootPath { get; set; }

    /// <summary>FolderTree で展開していたフォルダー（フルパス）。全ワークスペースフォルダーぶんを1つに持つ
    /// （フルパスなので所属フォルダーは復元時に判別できる）。空の旧データはすべて畳んだ状態で開く。</summary>
    public List<string> TreeExpandedPaths { get; set; } = new();

    /// <summary>FolderTree で選択していた項目（フルパス）。null なら未選択。</summary>
    public string? TreeSelectedPath { get; set; }

    /// <summary>マルチルートワークスペースで、プライマリ（<see cref="RootPath"/>）以外に追加した
    /// ワークスペースフォルダー。単一フォルダー時は空。</summary>
    public List<WorkspaceFolderPin> AdditionalFolders { get; set; } = new();

    /// <summary>
    /// メイン領域のレイアウトツリー（リーフ＝ペイン、スプリット＝行/列の入れ子）。
    /// null なら既定レイアウトを使う。非表示のペインもツリーに残り、リーフの Hidden で表す。
    /// </summary>
    public PaneNodeSnapshot? PaneLayout { get; set; }

    /// <summary>Editor ペイン内部の分割木。各リーフは表示中タブとフォーカス位置を持つ。
    /// ターミナルの分割木は <see cref="TerminalViewLayout"/>。</summary>
    public ViewportNodeSnapshot? EditorViewLayout { get; set; }

    /// <summary>Browser ペイン内部の分割木（§24.131）。<see cref="BrowserTabs"/> の ID を指す。</summary>
    public ViewportNodeSnapshot? BrowserViewLayout { get; set; }

    /// <summary>種類を混ぜたタイル表示の組と、その置き方（§24.131）。無ければ null。</summary>
    public TabTileGroupsSnapshot? TabTiles { get; set; }

    /// <summary>レイアウトモードで最後に操作していたメインペイン。</summary>
    public PaneKind? ActivePane { get; set; }

    /// <summary>表示モード（分割／ドック。旧ソロも数値のまま残る）。解釈は <c>WorkspaceSessionCoordinator.ResolveDisplayMode</c>。</summary>
    public DisplayMode? Mode { get; set; }

    /// <summary>有効なセッション（タイトルバーの表示トグルが ON のもの）。Main（タイル／舞台）と
    /// 袖（ミニチュア）のどちらかに必ず出る。Main に出ていない有効セッションは袖に出るため、
    /// この集合がタイル配置より広いほど袖は常時にぎわう。null／空の旧データは全セッション有効として復元する。</summary>
    public List<PaneKind>? EnabledSessions { get; set; }

    /// <summary>袖で選択中のタブ（開いたまま離れたら開いたまま戻る・§24.4）。どのペインが
    /// どちらのグループかは固定（<c>StageModeCoordinator.MainGroup</c>）なので、保存するのは選択だけ。</summary>
    public WingTab ActiveWingTab { get; set; }

    /// <summary>レイアウトモードの袖の幅と折りたたみ。名前はソロ（舞台＋袖）表示があった頃のもの（保存の互換のため据え置き）。</summary>
    public StageSnapshot? Stage { get; set; }

    /// <summary>ドックモード（IDE 風ツールウィンドウ）の表示状態。null の旧データは既定の割り当てで復元する。</summary>
    public DockSnapshot? Dock { get; set; }

    /// <summary>レイアウトモードに保存した名前付きレイアウト（Ctrl+T 巡回に並ぶ）。空なら既定3種を投入する。</summary>
    public List<SavedLayout> Layouts { get; set; } = new();

    /// <summary>未保存作業を退避する単一スクラッチ枠（次の未保存編集で上書きされる）。</summary>
    public PaneNodeSnapshot? ScratchLayout { get; set; }

    /// <summary>レイアウト巡回の現在位置（-1＝スクラッチ、0..n＝<see cref="Layouts"/>[i]）。</summary>
    public int ActiveLayoutIndex { get; set; } = -1;

    /// <summary>現在のタイル配置が保存レイアウトから変化しているか（巡回で現配置をスクラッチへ退避するかの判定に使う）。</summary>
    public bool LayoutDirty { get; set; }

    /// <summary>タブの棚（§24.29）。上限の枚数を超えたので自動で（または手で）帯から下げたエディタ／ブラウザのタブ。
    /// 新しい順。開いていたときの場所（キャレット・スクロール・URL）を持ち、棚から戻すとそこへ戻る。</summary>
    public List<ShelvedTabSnapshot> ShelvedTabs { get; set; } = new();

    /// <summary>検索ペインのタブに残した検索結果（VS Code の Search Editor 相当・§23.3.1）。
    /// 新しい検索をしても消えず、再起動後も同じ結果を見比べられるよう、結果そのもの（パス・行・行テキスト）を持つ。
    /// 空の旧データはタブ無しとして復元する。</summary>
    public List<SearchTabSnapshot> SearchTabs { get; set; } = new();

    /// <summary>可視ターミナルで人間が実行したコマンド（新しい順・終了コード付き・§24.20）。
    /// パレットから選び直してターミナルへ送る。端末タブそのものは永続化しないが、打ったコマンドは
    /// ワークスペースの持ち物として残す。</summary>
    public List<RecentTerminalCommandSnapshot> RecentTerminalCommands { get; set; } = new();

    /// <summary>ファイル一覧ペイン（§26.10）の現在地と並べ替え。null の旧データはプライマリフォルダーから始める。</summary>
    public FilesPaneSnapshot? Files { get; set; }

    /// <summary>Git の比較基準（作業ツリー／ブランチ／分岐点）。null の旧データは作業ツリー基準。
    /// 「このブランチで入れた変更を見ている」という現在地はワークスペースごとに違うのでここに持つ。</summary>
    public GitCompareSnapshot? GitCompare { get; set; }

    /// <summary>書きかけのコミットメッセージ（Git の対象フォルダーの絶対パス → 本文・§24.32）。null の旧データは下書きなし。</summary>
    public Dictionary<string, string>? CommitDrafts { get; set; }

    /// <summary>リポジトリ（作業ツリーの根）ごとの比較基準（§40.9）。作業ツリー基準のリポジトリは持たない。
    /// null の旧データは <see cref="GitCompare"/> を選んでいたリポジトリのものとして読む。</summary>
    public Dictionary<string, GitCompareSnapshot>? GitCompareByRepository { get; set; }

    /// <summary>リポジトリの帯で選んでいたリポジトリ（§40.9）。null の旧データはプライマリフォルダー。</summary>
    public string? GitRepository { get; set; }

    /// <summary>ハーネスペイン（§37.7）の選んでいたタブと期間。</summary>
    public HarnessPaneSnapshot? Harness { get; set; }
}

/// <summary>ハーネスペインの復元状態。</summary>
public sealed class HarnessPaneSnapshot
{
    public int SelectedTab { get; set; }
    public int PeriodDays { get; set; } = 30;
}

/// <summary>最近のコマンド（§24.20）の永続化形。<see cref="ExitCode"/> は最後に実行したときの値で、
/// シェルが報告しなかったときは null。</summary>
public sealed class RecentTerminalCommandSnapshot
{
    public string Command { get; set; } = "";
    public int? ExitCode { get; set; }
    public DateTime LastRunUtc { get; set; }
    public int RunCount { get; set; } = 1;
}

/// <summary>最近利用した項目の永続化形。<see cref="RootIndex"/> はプライマリを 0 とする。
/// 絶対パスを保存しないことで、履歴ファイルからワークスペース外の場所を漏らさない。</summary>
public sealed class RecentPathSnapshot
{
    public int RootIndex { get; set; }
    public string RelativePath { get; set; } = "";
    public DateTime LastUsedUtc { get; set; }
    public int UseCount { get; set; } = 1;
}

/// <summary>Git の比較基準の復元状態。<c>GitCompareBaseViewModel</c> が読み書きする。</summary>
public sealed class GitCompareSnapshot
{
    /// <summary>0=作業ツリー / 1=ブランチと比較 / 2=分岐点と比較 / 3=ワークツリーと比較 / 4=リビジョンと比較
    /// （<c>GitCompareBaseKind</c> の値）。</summary>
    public int Kind { get; set; }

    /// <summary>比較先ブランチ（例 <c>main</c> / <c>origin/main</c>）。ブランチ／分岐点基準で使う。</summary>
    public string? Branch { get; set; }

    /// <summary>比較先ワークツリーのパス（ワークツリー基準で使う）。種別を切り替えても選択を失わないよう、
    /// 種別ごとに別の欄で持つ。</summary>
    public string? Worktree { get; set; }

    /// <summary>比較先リビジョン（タグ・ハッシュ等。リビジョン基準で使う）。</summary>
    public string? Revision { get; set; }
}

/// <summary>ファイル一覧ペインの復元状態（カラム構成＋カラムごとの現在地）。</summary>
public sealed class FilesPaneSnapshot
{
    /// <summary>表示カラム数（1／2／4）。</summary>
    public int ColumnCount { get; set; } = 1;

    /// <summary>操作対象だったカラムの位置。</summary>
    public int ActiveColumn { get; set; }

    /// <summary>カラムごとの状態（見えていないカラムぶんも保存する——4→1→4 と戻したとき、
    /// 右側が開いていた場所を失わないため）。</summary>
    public List<FilesColumnSnapshot> Columns { get; set; } = new();

    // ===== 旧形式（1カラムだけだった頃）。読むためだけに残す =====
    /// <summary>旧・単一カラムの現在地。<see cref="Migrate"/> が <see cref="Columns"/> へ移す。</summary>
    public string? CurrentFolder { get; set; }
    public FilesSortColumn SortColumn { get; set; } = FilesSortColumn.Name;
    public bool SortDescending { get; set; }
    public FilesGroupBy GroupBy { get; set; }
    public bool ShowHidden { get; set; }

    /// <summary>旧形式（カラムを持たない）で保存されたものを、1カラムぶんとして読み直す。</summary>
    public FilesPaneSnapshot Migrate()
    {
        if (Columns.Count > 0 || CurrentFolder is null)
            return this;
        Columns.Add(new FilesColumnSnapshot
        {
            CurrentFolder = CurrentFolder,
            SortColumn = SortColumn,
            SortDescending = SortDescending,
            GroupBy = GroupBy,
            ShowHidden = ShowHidden,
        });
        return this;
    }
}

/// <summary>ファイル一覧ペインの1カラムぶん。「開いたまま離れたら開いたまま戻る」（§24.4）の対象は
/// <b>現在地と並び</b>で、絞り込み文字列は入れない——あれは今この瞬間の道具なので、
/// 翌日戻ってきて一覧が虫食いになっている方が事故になる。</summary>
public sealed class FilesColumnSnapshot
{
    /// <summary>表示していたフォルダー（フルパス）。消失していれば復元時に捨てる。
    /// ワークスペース外でも復元する——外は読み取り専用で見られるため。</summary>
    public string? CurrentFolder { get; set; }
    public FilesSortColumn SortColumn { get; set; } = FilesSortColumn.Name;
    public bool SortDescending { get; set; }
    public FilesGroupBy GroupBy { get; set; }
    public bool ShowHidden { get; set; }
    public FilesDisplayMode DisplayMode { get; set; } = FilesDisplayMode.Details;

    /// <summary>現在地の列レイアウト。旧 workspaces.json には無いので空なら既定値。</summary>
    public List<FilesColumnSettingSnapshot> ColumnSettings { get; set; } = new();

    /// <summary>このカラムで訪れたフォルダーごとの列レイアウト。</summary>
    public Dictionary<string, FilesColumnLayoutSnapshot> FolderColumnSettings { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>「場所」パネルで畳んでいたグループの見出し名。旧 workspaces.json には無いので空＝全部開く。</summary>
    public List<string> CollapsedPlaceGroups { get; set; } = new();
}

/// <summary>ファイル一覧の並べ替え列。数値で永続化されるため末尾追加のみ可。</summary>
public enum FilesSortColumn
{
    Name,
    Size,
    Modified,
    Type
}

/// <summary>マルチルートワークスペースの追加フォルダー1件ぶん（<see cref="WorkspaceSnapshot.AdditionalFolders"/>）。
/// プライマリフォルダーの <see cref="WorkspaceSnapshot.PinnedFolders"/>/<see cref="WorkspaceSnapshot.TreeRootPath"/>
/// と同じ情報を、このフォルダー自身についてまとめて持つ。</summary>
public sealed class WorkspaceFolderPin
{
    public string FolderPath { get; set; } = "";
    public List<string> PinnedFolders { get; set; } = new();
    public string? TreeRootPath { get; set; }
}

/// <summary>閉じていた折りたたみ 1 つ（行は 0 始まり）。<see cref="IsManual"/> は手で畳んだもの（<c>zf</c>・using 節）。</summary>
public sealed record FoldSnapshot(int StartLine, int EndLine, bool IsManual);

public sealed class DetachedWindowSnapshot
{
    public double Left { get; set; }
    public double Top { get; set; }
    public double Width { get; set; } = 960;
    public double Height { get; set; } = 680;
    public bool IsMaximized { get; set; }
    /// <summary>常に手前に表示（§24.36）。</summary>
    public bool IsTopmost { get; set; }
    public int ActiveItemIndex { get; set; }
    public List<DetachedItemSnapshot> Items { get; set; } = new();
    /// <summary>タイル表示（§24.132）の分け方。葉は <see cref="DetachedItemSnapshot.Id"/> を指す。並べていなければ null。</summary>
    public ViewportNodeSnapshot? TileLayout { get; set; }
}

public sealed class DetachedItemSnapshot
{
    /// <summary>窓の中でのタブの印（<see cref="DetachedWindowSnapshot.TileLayout"/> が指す）。</summary>
    public Guid Id { get; set; }
    public string Kind { get; set; } = "";
    public string? FilePath { get; set; }
    public string? Text { get; set; }
    public bool IsModified { get; set; }
    public string? WorkingDirectory { get; set; }
    public string? Url { get; set; }
    /// <summary>ターミナルのタブ（ID・名前・色・メモ）。ID が常駐ホストのシェルの鍵なので、同じシェルへ繋ぎ直せる（§34）。</summary>
    public TerminalTabSnapshot? Terminal { get; set; }
}

/// <summary>検索ペインのタブに残した検索結果1枚ぶん（<see cref="WorkspaceSnapshot.SearchTabs"/>）。</summary>
public sealed class SearchTabSnapshot
{
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>検索の種類（<c>SearchScope</c> の名前。列挙の並びが変わっても読めるよう名前で持つ）。</summary>
    public string Scope { get; set; } = "Text";

    /// <summary>一致行で強調する検索語（見出しにも使う）。</summary>
    public string Query { get; set; } = "";

    /// <summary>ファイル名で強調する検索語（詳細検索の名前条件など、内容の語と違うときがある）。</summary>
    public string? NameQuery { get; set; }

    public bool CaseSensitive { get; set; }
    public bool UseRegex { get; set; }
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;

    /// <summary>残したとき見ていたタブか（検索ペインを開いたらこのタブの結果が出ている）。</summary>
    public bool IsActive { get; set; }

    /// <summary>件数が上限を超えて、残したのが先頭の一部だけか。</summary>
    public bool Truncated { get; set; }

    public List<SearchTabHitSnapshot> Hits { get; set; } = new();
}

/// <summary>残した検索結果の1件。<see cref="Line"/> が 0 ならファイルそのもの（ファイル名検索のヒット）。</summary>
public sealed class SearchTabHitSnapshot
{
    /// <summary>フルパス（エディタタブと同じく実パスで持つ。表示用の相対パスは復元時に組み直す）。</summary>
    public string Path { get; set; } = "";

    /// <summary>1始まりの行。0＝行を持たないファイルのヒット。</summary>
    public int Line { get; set; }

    /// <summary>1始まりの列。</summary>
    public int Column { get; set; }

    /// <summary>残した時点の行テキスト（以後ファイルが変わっても書き換えない＝スナップショット）。</summary>
    public string? Text { get; set; }

    /// <summary>文書（PDF・Word・Excel・PowerPoint）の一致の位置の表記（"p.3"・"Sheet1!B3" など）。テキストは null。</summary>
    public string? Location { get; set; }
}

/// <summary>メイン領域に並ぶペインの種別。値は JSON へ数値で永続化されるため末尾追加のみ可。</summary>
public enum PaneKind
{
    Terminal,
    Editor,
    Browser,
    Ai,
    EditorSupport,
    Git,
    Diff,
    Trace,
    Debug,
    Search,
    // 数値で永続化されるため、新メンバーは必ず末尾へ追加する（既存 workspaces.json との互換維持）。
    TsIde,
    /// <summary>ファイル一覧（エクスプローラ）ペイン。サイドバーのツリーとは別物で、
    /// 1フォルダーぶんを平らに並べて並べ替え・絞り込み・一括操作をするViewer（§26.10）。</summary>
    Files,
    /// <summary>ハーネスペイン。AI 開発ハーネスの改善箇所を記録から見つけ、根拠を辿り、版を比べる作業台（§37）。</summary>
    Harness,
    /// <summary>ターミナルサポートペイン。前に出ているターミナルのタブに追従し、そこで動いているもの
    /// （Claude Code・TUI・シェル）に合わせた情報を横に出す（§39）。EditorSupport のターミナル版。</summary>
    TerminalSupport,
    /// <summary>ブラウザサポートペイン。前に出ているブラウザのタブのページ（サイト）に合った道具を出す（§41）。
    /// Azure DevOps の PR → Diff ペイン・ファイル → 手元のクローンのように、ページを部屋の中へつなぐ。</summary>
    BrowserSupport,
    /// <summary>Viewerのペイン。頼むと Claude が書く小さな HTML の道具（Viewer）をタブで出す（§44.2）。
    /// Viewerの実体は <c>%APPDATA%/Loomo/viewers/</c> にあり、開いているViewerは部屋ではなく PC ごとに覚える。</summary>
    Viewer,
    /// <summary>Grabble のペイン。思いついたことを1行ずつ入力すると、Claude が話題ごとに整理する道具（Grabble の Web ページ）を
    /// 載せる。メモはワークスペースごとに <c>%APPDATA%/Loomo/grabble/</c> へ置く。</summary>
    Grabble
}

/// <summary>
/// レイアウトツリーの1ノード。<see cref="Kind"/> があればリーフ（ペイン）、
/// <see cref="Children"/> があればスプリット（入れ子の行/列）。
/// </summary>
public sealed class PaneNodeSnapshot
{
    /// <summary>親スプリット内での star 比率。</summary>
    public double Weight { get; set; } = 1;
    /// <summary>リーフのとき、ペイン種別。</summary>
    public PaneKind? Kind { get; set; }
    /// <summary>リーフのとき、非表示中か。位置・比率を保ったまま隠す。</summary>
    public bool Hidden { get; set; }
    /// <summary>スプリットのとき、"Rows"（上下に積む）か "Columns"（左右に並べる）。</summary>
    public string? Orientation { get; set; }
    /// <summary>スプリットの子（行なら上→下、列なら左→右の順）。</summary>
    public List<PaneNodeSnapshot> Children { get; set; } = new();
}

/// <summary>Editor / Terminal のペイン内分割を永続化するノード。</summary>
public sealed class ViewportNodeSnapshot
{
    public double Weight { get; set; } = 1;
    public Guid? TabId { get; set; }
    public bool IsFocused { get; set; }
    public string? Orientation { get; set; }
    public List<ViewportNodeSnapshot> Children { get; set; } = new();

    /// <summary>タイル表示の組（§24.131）。いちばん上の節だけが持つ。組が無ければ null。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<ViewportNodeSnapshot>? Tiles { get; set; }
    /// <summary>この節が組の根なら、その組の ID。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public Guid? TileId { get; set; }
    /// <summary>ほかのペインにも続きのある組か（ペインの置き方は <see cref="TabTileGroupsSnapshot"/>）。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool IsSharedTile { get; set; }
    /// <summary>映していた組か。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool IsShownTile { get; set; }

    /// <summary>組を持たない古い保存の分割を、映していた組として読む。ブラウザと別ウィンドウの分割はタイル表示でしか作れないため。</summary>
    public ViewportNodeSnapshot SplitAsTile()
    {
        if (Tiles is { Count: > 0 } || Children.Count < 2)
            return this;
        return new ViewportNodeSnapshot
        {
            Tiles = [new ViewportNodeSnapshot { Orientation = Orientation, Children = Children, TileId = Guid.NewGuid(), IsShownTile = true }]
        };
    }
}

/// <summary>ペインの置き方（分割とドックの両方）。</summary>
public sealed class PaneArrangementSnapshot
{
    public PaneNodeSnapshot? Tree { get; set; }
    public DockSnapshot? Dock { get; set; }
}

/// <summary>ペインの置き方も一緒に切り替わるタイル表示の組（種類を混ぜて並べたもの・§24.131）。</summary>
public sealed class TabTileGroupsSnapshot
{
    /// <summary>いま映している組。</summary>
    public Guid? Shown { get; set; }
    /// <summary>映している間の、組の外での置き方。</summary>
    public PaneArrangementSnapshot? Outside { get; set; }
    public List<TabTileGroupSnapshot> Groups { get; set; } = new();
}

public sealed class TabTileGroupSnapshot
{
    public Guid Id { get; set; }
    public List<PaneKind> Panes { get; set; } = new();
    /// <summary>映したときの置き方（映している間は部屋の今の置き方が正）。</summary>
    public PaneArrangementSnapshot? Arrangement { get; set; }
}

/// <summary>ペインの所属グループ。固定（<c>StageModeCoordinator.MainGroup</c>）で、ユーザーは変えない。</summary>
public enum PaneGroup
{
    /// <summary>いつも手元に置くViewer（エディタ／ターミナル／ブラウザ／Git）。</summary>
    Main,
    /// <summary>用があるときに呼ぶViewer（エディタサポート／Diff／AI／IDE／TS IDE／検索／ファイル一覧）。</summary>
    Sub
}

/// <summary>袖（ミニチュア一覧）のタブ＝「いま袖に並べる顔ぶれ」の選択。並びは UI と同じ順で、
/// 先頭（＝既定）は「すべて」＝従来どおり全部出す。値は JSON へ数値で永続化されるため末尾追加のみ可。</summary>
public enum WingTab
{
    /// <summary>グループを問わず、袖に出せるものを全部（既定）。</summary>
    All,
    /// <summary><see cref="PaneGroup.Main"/> のペインだけ。</summary>
    Main,
    /// <summary><see cref="PaneGroup.Sub"/> のペインだけ。</summary>
    Sub
}

/// <summary>セッションの表示モード。値は JSON へ数値で永続化されるため末尾追加のみ可。</summary>
public enum DisplayMode
{
    /// <summary>旧ソロ（舞台＋袖＋俯瞰）。2026-11-14 に撤去し、読み込み時は <see cref="Layout"/> として開く。
    /// 数値で保存されるので、メンバーは消さずに残す。</summary>
    Solo,
    /// <summary>レイアウト：自由タイルで組み、名前付きで保存・Ctrl+T で巡回する。</summary>
    Layout,
    /// <summary>ドック：中央はタイル配置のまま、下／右へ割り当てたペインを IDE 風のツールウィンドウ
    /// （帯のアイコンで開閉）として出す。袖は出さない。</summary>
    Dock
}

/// <summary>レイアウトモードに保存した名前付きレイアウト（ワークスペース毎）。ツリーは <see cref="PaneNodeSnapshot"/>。</summary>
public sealed class SavedLayout
{
    public string Name { get; set; } = "";
    /// <summary>このレイアウトのペイン配置ツリー（リーフ＝ペイン、スプリット＝行/列の入れ子）。</summary>
    public PaneNodeSnapshot Tree { get; set; } = new();

    /// <summary>新規ワークスペース／旧データ移行時に投入する既定レイアウト3種。</summary>
    public static List<SavedLayout> Defaults() => new()
    {
        new SavedLayout { Name = "エディタ＋サポート", Tree = Columns(Leaf(PaneKind.Editor), Leaf(PaneKind.EditorSupport)) },
        new SavedLayout { Name = "Web開発", Tree = Rows(Columns(Leaf(PaneKind.Editor), Leaf(PaneKind.Browser)), Leaf(PaneKind.Terminal)) },
        new SavedLayout { Name = "差分レビュー", Tree = Rows(Leaf(PaneKind.Diff), Leaf(PaneKind.Git)) },
    };

    private static PaneNodeSnapshot Leaf(PaneKind kind) => new() { Kind = kind };
    private static PaneNodeSnapshot Columns(params PaneNodeSnapshot[] children)
        => new() { Orientation = "Columns", Children = children.ToList() };
    private static PaneNodeSnapshot Rows(params PaneNodeSnapshot[] children)
        => new() { Orientation = "Rows", Children = children.ToList() };
}

/// <summary>レイアウトモードの袖の表示状態。名前はソロ（舞台＋袖）表示があった頃のもの。</summary>
public sealed class StageSnapshot
{
    /// <summary>袖の幅。null は旧データで、既定幅を使用する。</summary>
    public double? WingWidth { get; set; }
    /// <summary>袖をアイコン表示へ折りたたんだまま復元するか。</summary>
    public bool WingCollapsed { get; set; }
}

/// <summary>ドックモード（IDE 風ツールウィンドウ）の表示状態。</summary>
public sealed class DockSnapshot
{
    /// <summary>既定と違う割り当てだけ。null／空なら <c>DockLayoutCoordinator.DefaultRegions</c> のまま。</summary>
    public List<DockPlacementSnapshot>? Placements { get; set; }
    /// <summary>中央に立っていたペイン。</summary>
    public PaneKind? CenterPane { get; set; }
    /// <summary>中央を閉じてあったか（閉じた中央を次の起動で勝手に埋めないための印）。</summary>
    public bool CenterClosed { get; set; }
    /// <summary>下の領域に出ていたペイン（null＝畳んであった）。</summary>
    public PaneKind? BottomPane { get; set; }
    /// <summary>右の領域に出ていたペイン（null＝畳んであった）。</summary>
    public PaneKind? RightPane { get; set; }
    public double? BottomHeight { get; set; }
    public double? RightWidth { get; set; }

    /// <summary>この部屋でドックを組んだことがあるか。<b>「保存が無いこと」では代用できない</b>
    /// ——表示状態はモードを問わず毎回書き出すので、ドックへ一度も入っていない部屋の保存にも
    /// 「下も右も null」のドック状態が入っている。この印が立つまでは
    /// <c>DockLayoutCoordinator.InitialBottomPane</c>／<c>InitialRightPane</c> を開いた姿で迎える
    /// （＝ドックを初めて押した人に中央だけの空っぽを見せない）。立って以降の null は
    /// その人が畳んだという意思表示なので、そのまま戻す。
    /// <para><b>null＝この項目より前に書かれた保存</b>で、そこだけを
    /// <c>DockLayoutCoordinator.WasArranged</c> が<b>中身</b>で見分ける（立てた面や動かした割り当てが
    /// 残っていれば、印が無くても組んだ部屋）。<c>false</c> と <c>null</c> を同じ扱いにできないのは、
    /// 初回の既定そのものが次の保存に乗るから——中身で見分ければ、<b>自分が書いた既定</b>を人の
    /// 意思と読み違えて、その部屋は二度と初回の見え方を受け取れなくなる。</para></summary>
    public bool? Configured { get; set; }
}

/// <summary>ペイン1枚ぶんのドック割り当て。</summary>
public sealed class DockPlacementSnapshot
{
    public PaneKind Kind { get; set; }
    public DockRegion Region { get; set; }
}

public sealed class EditorSnapshot
{
    public string? FilePath { get; set; }
    public string? Text { get; set; }
    public bool IsModified { get; set; }
}

public sealed class EditorTabSnapshot
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string? FilePath { get; set; }
    public string? Text { get; set; }
    [JsonIgnore] public string? DeferredTextPath { get; set; }

    public string LoadText()
    {
        if (Text is not null) return Text;
        if (DeferredTextPath is null) return string.Empty;
        try { return File.ReadAllText(DeferredTextPath); }
        catch { return string.Empty; }
    }
    public string? Title { get; set; }
    public bool IsModified { get; set; }
    public bool IsActive { get; set; }

    /// <summary>カーソル位置（0始まり）。復元時に <c>NavigateTo</c> で戻す。</summary>
    public int CaretLine { get; set; }
    public int CaretColumn { get; set; }

    /// <summary>縦スクロール位置（0..1）。レイアウト前は取れないため null あり・復元はベストエフォート。</summary>
    public double? ScrollRatio { get; set; }

    /// <summary>閉じていた折りたたみ（§24.43）。null の旧データ・何も畳んでいないタブは書かない。</summary>
    public List<FoldSnapshot>? ClosedFolds { get; set; }

    /// <summary>最後に見た時刻（§24.29）。上限を超えたときに、いちばん長く見ていないタブから棚へ下げるための並び。
    /// null の旧データはいちばん古い扱い。</summary>
    public DateTime? LastSeenUtc { get; set; }

    /// <summary>ピン留め（§24.29）。上限の枚数に数えず、自動では棚へ下げない。</summary>
    public bool IsPinned { get; set; }
}

/// <summary>棚に下げたタブ1枚（§24.29）。<see cref="Kind"/> は "editor" / "browser"。</summary>
public sealed class ShelvedTabSnapshot
{
    public const string EditorKind = "editor";
    public const string BrowserKind = "browser";

    public Guid Id { get; set; } = Guid.NewGuid();
    public string Kind { get; set; } = EditorKind;
    public string? Title { get; set; }

    /// <summary>エディタタブのファイル。</summary>
    public string? FilePath { get; set; }

    /// <summary>ブラウザタブの URL。</summary>
    public string? Url { get; set; }

    public int CaretLine { get; set; }
    public int CaretColumn { get; set; }
    public double? ScrollRatio { get; set; }

    public DateTime ShelvedUtc { get; set; } = DateTime.UtcNow;

    /// <summary>棚の行のピン留め。期限（<see cref="TabShelfPolicy.RetentionDays"/> 日）が来ても消さない。</summary>
    public bool Pinned { get; set; }
}

/// <summary>抜粋タブ1枚（§35.3）。<see cref="TabIndex"/> はエディタタブの並びの中の位置。</summary>
public sealed class ExcerptTabSnapshot
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string? Title { get; set; }
    public int TabIndex { get; set; }
    public bool IsActive { get; set; }
    public List<ExcerptSpanSnapshot> Spans { get; set; } = new();
    public int CaretLine { get; set; }
    public int CaretColumn { get; set; }
    public double? ScrollRatio { get; set; }
}

/// <summary>抜粋1つの範囲（0 始まり、<see cref="EndLine"/> を含む）。保存した時点のアンカーの位置。</summary>
public sealed class ExcerptSpanSnapshot
{
    public string Path { get; set; } = "";
    public int StartLine { get; set; }
    public int EndLine { get; set; }
}

/// <summary>ターミナルタブ1枚（§34）。<see cref="Id"/> がそのまま常駐ホストのセッション ID。</summary>
public sealed class TerminalTabSnapshot
{
    public Guid Id { get; set; }
    public string? CustomName { get; set; }
    public string? WorkingDirectory { get; set; }
    /// <summary>人が付けた色の鍵（§24.63・<c>TerminalTabColors</c>）。</summary>
    public string? ColorKey { get; set; }
    /// <summary>人が付けたメモ（§24.73）。名前・色と同じく鍵の側（生きたタブ）に持ってここへ書く。</summary>
    public string? Note { get; set; }
    /// <summary>保存した時点でこのタブの前面で動いていた Claude Code のセッション ID（§34.13・SessionStart のフックで分かる）。
    /// シェルごと失って画面だけ戻したタブで <c>claude --resume</c> するためだけに使う。動いていなければ null。</summary>
    public string? ResumeClaudeSessionId { get; set; }
}

public sealed class BrowserTabSnapshot
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string? Url { get; set; }
    public string? Title { get; set; }
    public bool IsActive { get; set; }

    /// <summary>最後に見た時刻（§24.29）。<see cref="EditorTabSnapshot.LastSeenUtc"/> と同じ。</summary>
    public DateTime? LastSeenUtc { get; set; }

    /// <summary>ピン留め（§24.29）。</summary>
    public bool IsPinned { get; set; }
}
