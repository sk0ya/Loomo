using Microsoft.Win32;

namespace sk0ya.Loomo.App.Services;

/// <summary>Windows の「開く」「保存」「フォルダーを選ぶ」。どれも、やめたら null。</summary>
internal static class FilePicker
{
    private const string AllFiles = "すべてのファイル (*.*)|*.*";

    /// <param name="filter">種類の絞り込み（「パッチ (*.patch)|*.patch」）。「すべてのファイル」は後ろに付く。</param>
    /// <param name="folder">はじめに見せるフォルダー。無ければ Windows に任せる。</param>
    public static string? Save(string title, string filter, string fileName, string? folder = null)
    {
        var dialog = new SaveFileDialog { Title = title, Filter = $"{filter}|{AllFiles}", FileName = fileName };
        return Show(dialog, folder) ? dialog.FileName : null;
    }

    public static string? Open(string title, string? filter = null, string? folder = null)
    {
        var dialog = new OpenFileDialog { Title = title, Filter = filter is null ? AllFiles : $"{filter}|{AllFiles}" };
        return Show(dialog, folder) ? dialog.FileName : null;
    }

    public static string? Folder(string title, string? folder = null)
    {
        var dialog = new OpenFolderDialog { Title = title };
        return Show(dialog, folder) ? dialog.FolderName : null;
    }

    private static bool Show(CommonItemDialog dialog, string? folder)
    {
        if (Directory.Exists(folder))
            dialog.InitialDirectory = folder;
        return (Application.Current?.MainWindow is { } owner ? dialog.ShowDialog(owner) : dialog.ShowDialog()) == true;
    }
}
