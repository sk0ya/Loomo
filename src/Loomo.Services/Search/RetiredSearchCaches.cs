using System;
using System.IO;

namespace sk0ya.Loomo.Services.Search;

/// <summary>
/// やめた機能（PDF の本文検索、2026-12-30 撤去。§23.3.2）が <c>%LOCALAPPDATA%\Loomo\cache\</c> に残した取り出しテキストを消す。
/// 以前は最後の Loomo が終わるときに自分で消していたので、残っているのは落ちて消し損ねたぶんだけ。
/// </summary>
public static class RetiredSearchCaches
{
    private static readonly string[] Names = ["document-text", "pdf-text"];

    public static void Delete() => Delete(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Loomo", "cache"));

    internal static void Delete(string cacheRoot)
    {
        foreach (var name in Names)
        {
            try
            {
                var directory = Path.Combine(cacheRoot, name);
                if (Directory.Exists(directory))
                    Directory.Delete(directory, recursive: true);
            }
            catch { /* 握られているファイルがあれば残る。次の起動で消す */ }
        }
    }
}
