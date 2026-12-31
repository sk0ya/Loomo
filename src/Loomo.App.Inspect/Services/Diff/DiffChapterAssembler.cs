using Editor.Core.Syntax;
using sk0ya.Loomo.Core.Files;
using sk0ya.Loomo.Core.Diff;
using static sk0ya.Loomo.App.Services.DiffContent;

namespace sk0ya.Loomo.App.Services;

/// <summary>章ごとの本文と、指す変更が見つからなかった場所の数。</summary>
internal sealed record ChapterBuild(
    IReadOnlyList<(UnifiedContent Content, int Missing)> Chapters,
    Dictionary<string, (IReadOnlyList<string> Keys, IReadOnlyList<int[]> Places)> Baseline,
    DiffChapterGaps? Gaps);   // 開いたときだけ

/// <summary>組み上がったファイルごとの差分を、章（§15.4.4）の指す場所どおりに切り分けて並べ直す計算。</summary>
internal static class DiffChapterAssembler
{
    internal static ChapterBuild Assemble(
        IReadOnlyList<DiffChapter> plan, IReadOnlyList<(int Chapter, DiffChapterPlace Place)> places,
        IReadOnlyDictionary<DiffFileItem, List<int>> placesOf, IReadOnlyList<DiffFileItem> files,
        IReadOnlyDictionary<DiffFileItem, UnifiedContent> contents, IReadOnlyDictionary<DiffFileItem, string> plain,
        Dictionary<string, (IReadOnlyList<string> Keys, IReadOnlyList<int[]> Places)>? known, string root)
    {
        var baseline = known ?? new(StringComparer.OrdinalIgnoreCase);
        var uncovered = new List<DiffChapterPlace>();
        var notFound = new List<DiffChapterPlace>();
        if (known is null)
            foreach (var (file, patch) in plain)
            {
                var candidates = placesOf[file];
                var changed = DiffChapterRows.ChangedRows(PatchRows(patch, 3));
                var assigned = DiffChapterRows.Assign(changed, candidates.Select(i => places[i].Place).ToList());
                baseline[file.FullPath] = (changed.Select(c => c.Key).ToList(),
                    assigned.Select(hit => hit.Select(i => candidates[i]).ToArray()).ToList());
                if (changed.Count > 0 || candidates.Count == 0)
                    uncovered.AddRange(DiffChapterRows.Uncovered(RelativePath(root, file), changed, assigned));
            }

        // いまの行 → 指す場所。変更の行が無いファイル（バイナリ・名前だけ・空白だけ）は、挙げた場所に丸ごと入れる。
        var rowsOf = new Dictionary<DiffFileItem, List<(int Row, int[] Places)>>();
        foreach (var (file, content) in contents)
        {
            var changed = DiffChapterRows.ChangedRows(content.Rows);
            var keys = changed.Select(c => c.Key).ToList();
            var carried = baseline.TryGetValue(file.FullPath, out var before)
                ? DiffChapterRows.Carry(before.Keys, before.Places, keys)
                : keys.Select(_ => Array.Empty<int>()).ToList();
            rowsOf[file] = changed.Select((c, i) => (c.Row, carried[i])).ToList();
        }

        var chapters = new List<(UnifiedContent, int)>();
        for (var index = 0; index < plan.Count; index++)
        {
            var body = new ChapterBody();
            var missing = new List<DiffChapterPlace>();
            var emitted = new HashSet<(DiffFileItem, int)>();
            for (var p = 0; p < places.Count; p++)
            {
                if (places[p].Chapter != index) continue;
                var found = false;
                foreach (var file in files.Where(f => placesOf[f].Contains(p)))
                {
                    if (!contents.TryGetValue(file, out var content)) { found = true; continue; }   // 上限で組まなかった（最後の章で言う）
                    if (rowsOf[file].Count == 0)
                    {
                        found = true;
                        if (emitted.Add((file, -1))) body.AddWhole(file, content);
                        continue;
                    }
                    var mine = rowsOf[file].Where(r => r.Places.Contains(p)).Select(r => r.Row).ToList();
                    found |= mine.Count > 0;
                    body.Add(file, content, mine.Where(row => emitted.Add((file, row))).ToHashSet());
                }
                if (!found) missing.Add(places[p].Place);
            }
            notFound.AddRange(missing);
            chapters.Add((body.Build(missing.Select(place =>
                $"見つからない変更：{place}（説明のあとに変わったか、行がずれています）").ToList(),
                "（この章の指す変更は、いまの差分にありません）"), missing.Count));
        }

        var rest = new ChapterBody();
        foreach (var file in files)
        {
            if (!contents.TryGetValue(file, out var content)) continue;
            if (rowsOf[file].Count == 0)
            {
                if (placesOf[file].Count == 0) rest.AddWhole(file, content);
                continue;
            }
            rest.Add(file, content, rowsOf[file].Where(r => r.Places.Length == 0).Select(r => r.Row).ToHashSet());
        }
        var omitted = files.Count - contents.Count;
        if (!rest.IsEmpty || omitted > 0)
            chapters.Add((rest.Build(
                omitted > 0 ? [$"多すぎるので {omitted} ファイルはここに出していません（「ファイル順」から 1 つずつ開いてください）"] : [], ""), 0));
        uncovered.AddRange(files.Where(f => !contents.ContainsKey(f) && placesOf[f].Count == 0)
            .Select(f => new DiffChapterPlace(RelativePath(root, f), 0, 0)));
        return new ChapterBuild(chapters, baseline, known is null ? new DiffChapterGaps(uncovered, notFound) : null);
    }

    private static string RelativePath(string root, DiffFileItem file)
        => Path.GetRelativePath(root, file.FullPath).Replace('\\', '/');

    /// <summary>章の場所がこのファイルを指すか。絶対パスか、リポジトリの根からの相対パス。名前を変えたものは元の名前でも当てる。</summary>
    internal static bool PointsTo(DiffChapterPlace place, DiffFileItem file, string root)
    {
        try
        {
            return file.IsAnyOf(
                new HashSet<string>(StringComparer.OrdinalIgnoreCase) { WorkspacePaths.Normalize(Path.Combine(root, place.Path)) }, root);
        }
        catch (ArgumentException) { return false; }
    }

    /// <summary>1 章の本文を組む。行・構文・行内差分は 1 対 1 のまま運ぶ。</summary>
    private sealed class ChapterBody
    {
        private readonly List<(DiffFileItem File, List<(DiffRowVm Row, SyntaxToken[]? Syntax, IReadOnlyList<TextSpan>? Inline)> Rows)> _parts = [];

        public bool IsEmpty => _parts.Count == 0;

        public void AddWhole(DiffFileItem file, UnifiedContent content)
            => Part(file).AddRange(content.Rows.Select((row, i) => (row, At(content.Syntax, i), At(content.Inline, i))));

        public void Add(DiffFileItem file, UnifiedContent content, IReadOnlySet<int> selected)
        {
            if (selected.Count == 0) return;
            Part(file).AddRange(DiffChapterRows.Cut(content.Rows, selected).Select(slice =>
                (slice.Row, At(content.Syntax, slice.Source), At(content.Inline, slice.Source))));
        }

        /// <summary>続けて同じファイルを指していれば、見出しは 1 つ。</summary>
        private List<(DiffRowVm, SyntaxToken[]?, IReadOnlyList<TextSpan>?)> Part(DiffFileItem file)
        {
            if (_parts.Count == 0 || !ReferenceEquals(_parts[^1].File, file)) _parts.Add((file, []));
            return _parts[^1].Rows;
        }

        private static T? At<T>(IReadOnlyList<T?> list, int index) where T : class
            => index >= 0 && index < list.Count ? list[index] : null;

        public UnifiedContent Build(IReadOnlyList<string> notices, string emptyMessage)
        {
            var rows = notices.Select(text => new DiffRowVm("Header", text)).ToList();
            if (_parts.Count == 0 && notices.Count == 0) rows.Add(new DiffRowVm("Header", emptyMessage));
            var syntax = rows.Select(_ => (SyntaxToken[]?)null).ToList();
            var inline = rows.Select(_ => (IReadOnlyList<TextSpan>?)null).ToList();
            foreach (var (file, part) in _parts)
            {
                rows.Add(FileHeader(file, part.Select(r => r.Row)));
                syntax.Add(null);
                inline.Add(null);
                foreach (var (row, tokens, spans) in part)
                {
                    rows.Add(row with { Owner = file });
                    syntax.Add(tokens);
                    inline.Add(spans);
                }
            }
            return new UnifiedContent(rows, syntax, inline).WithMoves();
        }
    }
}
