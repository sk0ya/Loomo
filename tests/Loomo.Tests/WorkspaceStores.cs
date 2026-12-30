using System.IO;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.App.ViewModels;

namespace sk0ya.Loomo.Tests;

/// <summary>本番の 2 つの置き場（全体の一覧と、ワークスペース個別の中身）を、テストで 1 組として扱う。</summary>
internal sealed class WorkspaceStores(string catalogPath) : IDisposable
{
    public WorkspaceCatalogStore Catalog { get; } = new(catalogPath);
    public WorkspaceRoomStore Rooms { get; } = new(Path.GetDirectoryName(catalogPath)!);

    /// <summary>この置き場を使う Loomo を 1 つ起こしたときの一覧。</summary>
    public WorkspaceListViewModel List() => new(Catalog, Rooms);

    /// <summary>起動時と同じ読み方：中身は最後に開いていた 1 つだけ、未保存の本文は後回し。</summary>
    public WorkspaceState LoadForStartup() => WorkspaceStartupLoad.Load(Catalog, Rooms);

    /// <summary>書かれたものを全部読む（全ワークスペースの中身と、未保存の本文まで）。</summary>
    public WorkspaceState Load()
    {
        var state = LoadForStartup();
        for (var i = 0; i < state.Workspaces.Count; i++)
            state.Workspaces[i] = Rooms.LoadWorkspace(state.Workspaces[i].Id) ?? state.Workspaces[i];
        foreach (var tab in state.Workspaces.SelectMany(w => w.EditorTabs))
            tab.Text = tab.LoadText();
        return state;
    }

    public void Save(WorkspaceState state)
    {
        foreach (var workspace in state.Workspaces) Rooms.Save(workspace);
        Catalog.Update(index => Put(index, state));
    }

    public void SaveDeferred(WorkspaceState state)
    {
        foreach (var workspace in state.Workspaces) Rooms.SaveDeferred(workspace);
        Catalog.UpdateDeferred(index => Put(index, state));
    }

    private static void Put(WorkspaceIndex index, WorkspaceState state)
    {
        foreach (var workspace in state.Workspaces) index.Record(WorkspaceSummary.From(workspace));
        index.ActiveWorkspaceId = state.ActiveWorkspaceId;
    }

    public WorkspaceSnapshot? LoadWorkspace(Guid id) => Rooms.LoadWorkspace(id);
    public void DeleteWorkspace(Guid id, WorkspaceSummary? summary = null) => Rooms.DeleteWorkspace(id, summary);
    public IReadOnlyList<RemovedWorkspace> ListRemoved() => Rooms.ListRemoved();
    public bool RestoreRemoved(Guid id) => Rooms.RestoreRemoved(id);
    public void PurgeRemoved(DateTime nowUtc) => Rooms.PurgeRemoved(nowUtc);

    public void Flush()
    {
        Rooms.Flush();
        Catalog.Flush();
    }

    public void Dispose()
    {
        Rooms.Dispose();
        Catalog.Dispose();
    }
}
