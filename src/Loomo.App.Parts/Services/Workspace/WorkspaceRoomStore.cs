using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using sk0ya.Loomo.Core.Settings;

namespace sk0ya.Loomo.App.Services;

/// <summary>
/// <b>ワークスペース個別</b>の情報（タブ・配置・未保存の本文）の置き場：<c>workspaces/{id}/</c>。1 度に書くのは頼まれた 1 つだけで、
/// 一覧や他のワークスペースには触れない。全体の情報（どのワークスペースがあるか）は <see cref="WorkspaceCatalogStore"/>。
/// <para>書くのはそのワークスペースを開いている Loomo だけなので、全体の情報のような排他は掛けない。</para>
/// </summary>
public sealed class WorkspaceRoomStore : IDisposable
{
    private readonly string _workspaceDirectory;
    private readonly string _removedDirectory;
    private readonly DeferredWriteQueue _writes = new("LoomoWorkspaceSave");

    public WorkspaceRoomStore() : this(LoomoDataPaths.Roaming) { }

    /// <param name="dataDirectory">一覧（<c>workspaces.json</c>）と同じフォルダー。</param>
    public WorkspaceRoomStore(string dataDirectory)
    {
        _workspaceDirectory = Path.Combine(dataDirectory, "workspaces");
        _removedDirectory = Path.Combine(dataDirectory, "workspaces-removed");
    }

    /// <summary>積んである書き出しを待ってから終わる（終了時に下書きを落とさない）。</summary>
    public void Dispose()
    {
        _writes.Flush();
        _writes.Dispose();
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

    /// <summary>1 つのワークスペースを同期でディスクへ書き出す。書いた直後に別のインスタンスが読んでも最新が読める
    /// （read-after-write の約束）。積んである遅延書き出しを先に片付けてから書く——順序が入れ替わると、古い計画が
    /// ここで書いたものを上書きする。</summary>
    public void Save(WorkspaceSnapshot workspace)
    {
        _writes.Flush();
        BuildSavePlan(workspace).Execute();
    }

    /// <summary>
    /// 状態の<b>組み立てだけ</b>を呼び出しスレッドで行い、ディスクへの書き出しは書き出し専用スレッドへ回す。
    /// 打鍵・タブ切替のたびに走る定期保存の入口はこちら（実測で 1 回 9〜10ms のうち大半が下書きの書き出し＝
    /// ディスク。UI スレッドで払う理由がない。§31.15）。
    /// <para>確実にディスクへ載っていてほしい場所では <see cref="Flush"/> を通すこと。ほかの口は自分で通す。</para>
    /// </summary>
    public void SaveDeferred(WorkspaceSnapshot workspace) => _writes.Enqueue(BuildSavePlan(workspace));

    /// <summary>積んである遅延書き出しが終わるまで待つ。</summary>
    public void Flush() => _writes.Flush();

    private FileWritePlan BuildSavePlan(WorkspaceSnapshot workspace)
    {
        var plan = new FileWritePlan().EnsureDirectory(_workspaceDirectory);
        PlanWorkspace(plan, workspace);
        return plan;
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

