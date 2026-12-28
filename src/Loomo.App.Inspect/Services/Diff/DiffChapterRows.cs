using System;
using System.Collections.Generic;
using System.Linq;
using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.Core.Diff;

namespace sk0ya.Loomo.App.Services;

/// <summary>
/// 1 ファイルの統合表示の行を、章（§15.4.4）が指す行だけに切り出す計算。UI 非依存。
/// 切り出した並びは <c>@@</c> の見出しを付け直すので、行番号の数え方（<see cref="DiffRowLineMapper"/>・<see cref="DiffUnifiedGutter"/>）は
/// ふつうの統合表示のままで合う。
/// </summary>
internal static class DiffChapterRows
{
    private const int Context = 3;

    /// <summary>変更された行。<paramref name="NewLine"/> は変更後の行番号（消えた行は、次に来る行の番号）。</summary>
    internal readonly record struct Changed(int Row, string Key, int NewLine, bool IsRemoved);

    /// <summary>追加・削除の行を、変更後の行番号つきで並べる。</summary>
    internal static List<Changed> ChangedRows(IReadOnlyList<DiffRowVm> rows)
    {
        var result = new List<Changed>();
        var next = 1;
        for (var i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            switch (row.Kind)
            {
                case nameof(DiffLineKind.Gap):
                    if (SideBySideDiff.TryParseHunkStarts(row.Text, out _, out var start)) next = start;
                    break;
                case nameof(DiffLineKind.Added):
                    result.Add(new Changed(i, row.Text, next++, false));
                    break;
                case nameof(DiffLineKind.Removed):
                    result.Add(new Changed(i, row.Text, next, true));
                    break;
                case nameof(DiffLineKind.Context) when row.Text.Length > 0:
                    next++;
                    break;
            }
        }
        return result;
    }

    /// <summary>
    /// 変更された行ごとに、それを指す場所の番号（<paramref name="places"/> の添字）。どこからも指されない行は空。
    /// 消えた行には変更後の番号が無いので、範囲のすぐ後ろで消えた行は、ほかに指す場所が無いときだけその範囲に入れる。
    /// 丸ごと消えたファイルは行を指せないので、ファイルを挙げた場所すべてに入れる。
    /// </summary>
    internal static List<int[]> Assign(IReadOnlyList<Changed> changed, IReadOnlyList<DiffChapterPlace> places)
    {
        var deleted = changed.Count > 0 && changed.All(c => c is { IsRemoved: true, NewLine: 0 });
        var result = new List<int[]>(changed.Count);
        foreach (var row in changed)
        {
            var hit = Matching(p => p.IsWholeFile || deleted || (row.NewLine >= p.Start && row.NewLine <= p.End));
            if (hit.Length == 0 && row.IsRemoved)
                hit = Matching(p => row.NewLine == p.End + 1);
            result.Add(hit);
        }
        return result;

        int[] Matching(Func<DiffChapterPlace, bool> test)
            => Enumerable.Range(0, places.Count).Where(i => test(places[i])).ToArray();
    }

    /// <summary>
    /// どこからも指されない変更を、章に書ける形の場所（続きの行はまとめる）にする。1 行も指されていないファイルは、ファイルごと挙げる。
    /// </summary>
    internal static IEnumerable<DiffChapterPlace> Uncovered(string path, IReadOnlyList<Changed> changed, IReadOnlyList<int[]> assigned)
    {
        if (assigned.All(hit => hit.Length == 0)) return [new DiffChapterPlace(path, 0, 0)];
        var ranges = new List<DiffChapterPlace>();
        for (var i = 0; i < changed.Count; i++)
        {
            if (assigned[i].Length > 0) continue;
            var line = Math.Max(1, changed[i].NewLine);
            if (ranges.Count > 0 && line <= ranges[^1].End + 1)
                ranges[^1] = ranges[^1] with { End = line };
            else
                ranges.Add(new DiffChapterPlace(path, line, line));
        }
        return ranges;
    }

    /// <summary>
    /// 開いたときに割り当てた行を、いまの行へ中身で引き継ぐ。あとから書き足された行は空（＝どの章にも無い変更）になる——行番号で
    /// 引き直すと、上に数行足されただけで章が別の変更を指す。
    /// </summary>
    internal static List<int[]> Carry(
        IReadOnlyList<string> oldKeys, IReadOnlyList<int[]> oldPlaces, IReadOnlyList<string> newKeys)
    {
        if (oldKeys.SequenceEqual(newKeys)) return oldPlaces.ToList();
        var result = new List<int[]>(newKeys.Count);
        if (oldKeys.Count == 0 || newKeys.Count == 0)
        {
            result.AddRange(newKeys.Select(_ => Array.Empty<int>()));
            return result;
        }
        var old = 0;
        foreach (var line in DiffUtil.ComputeFull(string.Join('\n', oldKeys), string.Join('\n', newKeys)))
        {
            switch (line.Kind)
            {
                case DiffLineKind.Removed: old++; break;
                case DiffLineKind.Added: result.Add([]); break;
                default: result.Add(oldPlaces[old++]); break;
            }
        }
        return result;
    }

    /// <summary>切り出した 1 行：元の行の添字か、付け直した <c>@@</c> の見出し（<see cref="Source"/> は -1）。</summary>
    internal readonly record struct Slice(int Source, DiffRowVm Row);

    /// <summary>
    /// <paramref name="selected"/> の行と、その前後 3 行までの変わっていない行を切り出す。選んでいない変更の行はまたがない
    /// （ほかの章の変更を、変わっていない行のように見せない）。
    /// </summary>
    internal static List<Slice> Cut(IReadOnlyList<DiffRowVm> rows, IReadOnlySet<int> selected)
    {
        var result = new List<Slice>();
        if (selected.Count == 0) return result;
        var keep = new bool[rows.Count];
        foreach (var i in selected)
        {
            keep[i] = true;
            Extend(i, -1);
            Extend(i, 1);
        }

        // 名前の変更などを言う先頭の見出しは、そのファイルのどの切り出しにも付ける。
        for (var i = 0; i < rows.Count && rows[i].Kind == "Header"; i++)
            result.Add(new Slice(i, rows[i]));

        int oldLine = 1, newLine = 1;
        var heading = "";
        for (var i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            if (row.Kind == nameof(DiffLineKind.Gap))
            {
                if (SideBySideDiff.TryParseHunkStarts(row.Text, out var o, out var n))
                {
                    (oldLine, newLine) = (o, n);
                    var close = row.Text.IndexOf("@@", 2, StringComparison.Ordinal);
                    heading = close < 0 ? "" : row.Text[(close + 2)..];
                }
                continue;
            }
            if (keep[i])
            {
                if (i == 0 || !keep[i - 1])
                {
                    int olds = 0, news = 0;
                    for (var j = i; j < rows.Count && keep[j]; j++)
                    {
                        if (rows[j].Kind is nameof(DiffLineKind.Context) or nameof(DiffLineKind.Removed)) olds++;
                        if (rows[j].Kind is nameof(DiffLineKind.Context) or nameof(DiffLineKind.Added)) news++;
                    }
                    result.Add(new Slice(-1, new DiffRowVm(
                        nameof(DiffLineKind.Gap), $"@@ -{oldLine},{olds} +{newLine},{news} @@{heading}") { Prefixed = true }));
                }
                result.Add(new Slice(i, row));
            }
            if (IsContext(row) || row.Kind == nameof(DiffLineKind.Removed)) oldLine++;
            if (IsContext(row) || row.Kind == nameof(DiffLineKind.Added)) newLine++;
        }
        return result;

        void Extend(int from, int step)
        {
            var taken = 0;
            for (var j = from + step; j >= 0 && j < rows.Count && taken < Context; j += step)
            {
                if (IsContext(rows[j])) taken++;
                else if (!rows[j].Text.StartsWith('\\')) break;   // 「\ No newline at end of file」は前の行の続き
                keep[j] = true;
            }
        }
    }

    /// <summary>変わっていない行（パッチの末尾の改行が残した空の行は数えない）。</summary>
    private static bool IsContext(DiffRowVm row) => row.Kind == nameof(DiffLineKind.Context) && row.Text.Length > 0;
}
