using System;
using System.IO;

namespace sk0ya.Loomo.App.Services;

/// <summary>
/// パレットのファイル検索で、<c>./</c>・<c>../</c> から打った入力を「見ているファイルのフォルダーを起点に、その下だけ」と読む
/// （元：Zed v1.31.0-pre、<c>docs/reports/feature-scout-2026-11-28.md</c> の推す 2）。複数ルートで同じ名前のファイルが並ぶとき、
/// いま見ている場所の隣へ移るためのもの。純ロジック（テスト対象）。
/// <para>上へは、見ているファイルを含むワークスペースのフォルダーまでしか上がらない（その外は部屋の外）。</para>
/// </summary>
/// <param name="Root">探す起点のフォルダー。null なら起点を決められなかった（ワークスペース全体を探す）。</param>
/// <param name="Query">起点の印（<c>./</c>・<c>../</c>）を外した残りの入力。</param>
/// <param name="Note">状態の行に添える一言（起点を決められなかった理由など）。無ければ null。</param>
public sealed record PaletteFileScope(string? Root, string Query, string? Note)
{
    /// <summary>入力が <c>./</c>・<c>../</c>（区切りは <c>\</c> も可）で始まらなければ null（いつもの検索）。</summary>
    /// <param name="folderFor">ファイルを含むワークスペースのフォルダー（無ければ null）。<c>IWorkspaceService.FolderFor</c>。</param>
    public static PaletteFileScope? Resolve(string query, string? activeFilePath, Func<string, string?> folderFor)
    {
        if (!TryStrip(query, out var ups, out var rest))
            return null;
        if (string.IsNullOrEmpty(activeFilePath))
            return new PaletteFileScope(null, rest, "見ているファイルが無いので、ワークスペース全体から探しています");
        if (folderFor(activeFilePath) is not { } workspaceFolder)
            return new PaletteFileScope(null, rest, "見ているファイルがワークスペースの外なので、ワークスペース全体から探しています");

        var top = Path.TrimEndingDirectorySeparator(Path.GetFullPath(workspaceFolder));
        var root = Path.GetDirectoryName(Path.GetFullPath(activeFilePath)) ?? top;
        for (var i = 0; i < ups && !SameFolder(root, top); i++)
            root = Path.GetDirectoryName(root) ?? top;
        return new PaletteFileScope(root, rest, null);
    }

    /// <summary>先頭の <c>./</c>（何も上がらない）と <c>../</c>（1 つ上がる）を外す。どちらも無ければ false。</summary>
    private static bool TryStrip(string query, out int ups, out string rest)
    {
        ups = 0;
        rest = query;
        var found = false;
        while (true)
        {
            if (StartsWithMarker(rest, "../"))
            {
                ups++;
                rest = rest[3..];
            }
            else if (StartsWithMarker(rest, "./"))
                rest = rest[2..];
            else
                break;
            found = true;
        }
        rest = rest.Trim();
        return found;
    }

    private static bool StartsWithMarker(string text, string marker)
        => text.StartsWith(marker, StringComparison.Ordinal)
           || text.StartsWith(marker.Replace('/', '\\'), StringComparison.Ordinal);

    private static bool SameFolder(string a, string b)
        => string.Equals(Path.TrimEndingDirectorySeparator(a), Path.TrimEndingDirectorySeparator(b), StringComparison.OrdinalIgnoreCase);
}
