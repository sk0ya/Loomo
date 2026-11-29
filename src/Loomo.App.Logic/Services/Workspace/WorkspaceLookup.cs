using System.IO;

namespace sk0ya.Loomo.App.Services;

/// <summary>
/// Claude（MCP）や外から渡されたパスを、ワークスペースの中の実在するフォルダー／ファイルへ解く。相対パスは各フォルダーから探し、
/// ワークスペースの外・無いものは null（外のものを部屋に出さない・§43.6 D）。
/// </summary>
internal static class WorkspaceLookup
{
    /// <summary>ワークスペースの中の、いまあるフォルダー。<paramref name="path"/> が null なら主フォルダー。</summary>
    public static string? Folder(IWorkspaceService workspace, string? path)
    {
        if (path is null)
            return workspace.PrimaryFolder is { } primary && Directory.Exists(primary) ? primary : null;
        try
        {
            return Candidates(workspace, path).FirstOrDefault(full => workspace.Contains(full) && Directory.Exists(full));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }

    /// <summary>ワークスペースの中の、いまあるファイル。</summary>
    public static string? File(IWorkspaceService workspace, string path)
    {
        try
        {
            return Candidates(workspace, path).FirstOrDefault(full => workspace.Contains(full) && System.IO.File.Exists(full));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }

    private static IEnumerable<string> Candidates(IWorkspaceService workspace, string path)
        => Path.IsPathRooted(path)
            ? [Path.GetFullPath(path)]
            : workspace.Folders.Select(folder => Path.GetFullPath(Path.Combine(folder, path)));
}
