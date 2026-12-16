using sk0ya.Loomo.Core.Files;

namespace sk0ya.Loomo.App.Services;

/// <summary>TABS の「新しいファイル…」で作る場所。名前を決めて作るファイルは、いま手元にあるファイルの隣が
/// 一番の当たり——右クリックした行（無ければ前に出ているエディタ）のファイルが部屋のフォルダーの中にあれば
/// そのフォルダー、外のファイル・無題のタブ・何も開いていないときはワークスペースの主フォルダー。
/// 部屋の外（%APPDATA% の設定ファイルなど）の隣へ黙って作らない。</summary>
internal static class NewEditorFileTarget
{
    public static string? DirectoryFor(IReadOnlyList<string> workspaceFolders, string? primaryFolder, string? nearFilePath)
    {
        if (!string.IsNullOrWhiteSpace(nearFilePath)
            && WorkspacePaths.Contains(workspaceFolders, nearFilePath)
            && Path.GetDirectoryName(Path.GetFullPath(nearFilePath)) is { Length: > 0 } directory
            && Directory.Exists(directory))
            return directory;
        return string.IsNullOrWhiteSpace(primaryFolder) || !Directory.Exists(primaryFolder) ? null : primaryFolder;
    }
}
