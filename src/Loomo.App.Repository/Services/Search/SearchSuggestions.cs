using System.IO;
using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.Core.Abstractions;

namespace sk0ya.Loomo.App.Services;

/// <summary>検索欄の下に出す候補 1 つ（§21.6.4）。</summary>
/// <param name="Line">ファイル名の候補なら 0。</param>
/// <param name="Workspace">探した部屋の外のワークスペースなら、そのプライマリ フォルダー。</param>
public sealed record SearchSuggestion(string Path, int Line, int Column, string Text, string Where, string? Workspace)
{
    public bool IsFile => Line == 0;
}

/// <summary>打っている途中の語で、ファイル名と中身を少しずつ探す。</summary>
internal static class SearchSuggestions
{
    public const int MaxFiles = 5, MaxMatches = 8;

    /// <summary>これだけ探して足りなければ、見つかったぶんだけを出す（テストは混んだ機械でも全部を待つよう延ばす）。</summary>
    internal static TimeSpan Wait { get; set; } = TimeSpan.FromSeconds(3);

    public static async Task<IReadOnlyList<SearchSuggestion>> FindAsync(
        IWorkspaceSearchService search, string text, SearchPlace? place, CancellationToken cancellationToken)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(Wait);
        List<SearchSuggestion> files = [], matches = [];
        await Task.WhenAll(
            Collect(files, MaxFiles, place, async (target, max) => (target is null
                    ? await search.FindFilesAsync(text, max, limit.Token).ConfigureAwait(false)
                    : await search.FindFilesInFoldersAsync(text, max, target.Folders, limit.Token).ConfigureAwait(false))
                .Select(hit => new SearchSuggestion(hit.FullPath, 0, 0, System.IO.Path.GetFileName(hit.FullPath),
                    Where(target, System.IO.Path.GetDirectoryName(hit.RelativePath)?.Replace('\\', '/')), target?.RootPath)), cancellationToken),
            Collect(matches, MaxMatches, place, async (target, max) =>
            {
                var options = new GrepOptions(MaxResults: max);
                return (target is null
                        ? await search.GrepAsync(text, options, limit.Token).ConfigureAwait(false)
                        : await search.GrepFoldersAsync(text, options, target.Folders, limit.Token).ConfigureAwait(false))
                    .Select(hit => new SearchSuggestion(hit.FullPath, hit.Line, hit.Column, Clip(hit.LineText, hit.Column),
                        Where(target, $"{System.IO.Path.GetFileName(hit.FullPath)}:{hit.Line}"), target?.RootPath));
            }, cancellationToken)).ConfigureAwait(false);
        return [.. files, .. matches];
    }

    /// <summary>選んでいるワークスペースから順に、足りるまで探す。</summary>
    private static async Task Collect(List<SearchSuggestion> found, int max, SearchPlace? place,
        Func<SearchTarget?, int, Task<IEnumerable<SearchSuggestion>>> find, CancellationToken cancellationToken)
    {
        try
        {
            foreach (var target in place?.Targets ?? [null!])
            {
                if (found.Count >= max)
                    return;
                foreach (var item in await find(target, max - found.Count).ConfigureAwait(false))
                    if (found.Count < max && !found.Exists(f => f.Line == item.Line && string.Equals(f.Path, item.Path, StringComparison.OrdinalIgnoreCase)))
                        found.Add(item);
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) { /* 時間切れ */ }
    }

    private static string Where(SearchTarget? target, string? place)
        => target is null ? place ?? "" : string.IsNullOrEmpty(place) ? target.Label : $"{target.Label} › {place}";

    /// <summary>一致が見えるように、長い行は一致の少し前から切り出す。</summary>
    internal static string Clip(string line, int column)
    {
        const int before = 24, length = 160;
        var indent = line.Length - line.TrimStart().Length;
        var start = Math.Clamp(column - 1 - before, 0, line.Length);
        var cut = start > indent;
        var text = line[(cut ? start : indent)..];
        if (text.Length > length)
            text = text[..length];
        return (cut ? "…" : "") + text.TrimEnd();
    }
}
