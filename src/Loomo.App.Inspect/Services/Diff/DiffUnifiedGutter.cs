using System.Text.RegularExpressions;
using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.Core.Diff;

namespace sk0ya.Loomo.App.Services;

/// <summary>
/// 統合表示の 1 行ぶんの見せ方：左の行番号と、ハンクで共通の字下げをどれだけ詰めるか。UI 非依存。
///
/// <para>行番号の欄が無いと、位置の手がかりが <c>@@ -1002,18 +1002,34 @@</c> の 1 行しか無かった。行番号は 1 列だけ出す
/// ——追加行と文脈行は新しいファイルの行、削除行は元のファイルの行（2 列にすると本文がさらに右へ追いやられる）。</para>
///
/// <para>XAML のような深い字下げでは本文が 30 桁目から始まり、行頭の <c>+</c>／<c>-</c> と本文の間を目が往復していた。
/// ハンク（@@ や見出しで区切られた行の並び）の全行に共通する行頭の空白だけを詰める。行どうしの字下げの差は残る。</para>
/// </summary>
internal static class DiffUnifiedGutter
{
    private static readonly Regex SkippedLines = new(@"(\d+)\s*行省略", RegexOptions.Compiled);

    /// <summary>行ごとに出す行番号（出さない行は null）。見出しの行ごとに数え直す（通しで読むときのファイルの切れ目）。
    /// git の @@ が無い並び（全文・アドホック比較）は 1 行目から数える。</summary>
    internal static int?[] LineNumbers(IReadOnlyList<DiffRowVm> rows)
    {
        var result = new int?[rows.Count];
        int oldLine = 1, newLine = 1;
        for (var i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            switch (row.Kind)
            {
                case nameof(DiffLineKind.Added):
                    result[i] = newLine++;
                    break;
                case nameof(DiffLineKind.Removed):
                    result[i] = oldLine++;
                    break;
                case nameof(DiffLineKind.Context) when row.Prefixed && row.Text.Length == 0:
                    break;   // パッチの末尾の改行が残した空の行（本文の空行は git では空白 1 文字で来る）
                case nameof(DiffLineKind.Context):
                    result[i] = newLine++;
                    oldLine++;
                    break;
                case nameof(DiffLineKind.Gap):
                    if (SideBySideDiff.TryParseHunkStarts(row.Text, out var o, out var n))
                        (oldLine, newLine) = (o, n);
                    else if (SkippedLines.Match(row.Text) is { Success: true } m)
                    {
                        var skipped = int.Parse(m.Groups[1].Value);
                        oldLine += skipped;
                        newLine += skipped;
                    }
                    break;
                default:
                    // 「\ No newline at end of file」はハンクの途中の印。それ以外の見出しは次のファイルの始まり。
                    if (!row.Text.StartsWith('\\'))
                        (oldLine, newLine) = (1, 1);
                    break;
            }
        }
        return result;
    }

    /// <summary>行ごとに、本文（行頭の +／-／空白の 1 文字の後ろ）の先頭から詰める空白の文字数。
    /// ハンクの中の空でない本文に共通する行頭の空白（文字の並びとして同じもの）を、1 文字残して詰める。</summary>
    internal static int[] CommonIndent(IReadOnlyList<DiffRowVm> rows)
    {
        var result = new int[rows.Count];
        var start = 0;
        for (var i = 0; i <= rows.Count; i++)
        {
            if (i < rows.Count && IsBody(rows[i])) continue;
            Fill(rows, start, i, result);
            start = i + 1;
        }
        return result;
    }

    /// <summary>本文の始まる桁（git のパッチは行頭の 1 文字を飛ばす）。</summary>
    internal static int MarkerLength(DiffRowVm row) => row.Prefixed && row.Text.Length > 0 && IsBody(row) ? 1 : 0;

    private static bool IsBody(DiffRowVm row)
        => row.Kind is nameof(DiffLineKind.Added) or nameof(DiffLineKind.Removed) or nameof(DiffLineKind.Context);

    private static void Fill(IReadOnlyList<DiffRowVm> rows, int start, int end, int[] result)
    {
        string? common = null;
        for (var i = start; i < end; i++)
        {
            var body = rows[i].Text.AsSpan(MarkerLength(rows[i]));
            if (body.IsWhiteSpace()) continue;   // 空行・空白だけの行は字下げを決めない
            var indent = body[..LeadingWhitespace(body)];
            if (common is null)
                common = indent.ToString();
            else
                common = common[..CommonPrefix(common, indent)];
            if (common.Length == 0) return;
        }
        // 1 文字は残す：行頭の +／- と本文がくっつくと、記号が本文の一部（+= や -1）に見える。
        var strip = (common?.Length ?? 0) - 1;
        if (strip <= 0) return;
        for (var i = start; i < end; i++)
        {
            var body = rows[i].Text.AsSpan(MarkerLength(rows[i]));
            // 空白だけの行は持っているぶんだけ詰める（短くても字下げの中なので消えるのは空白だけ）
            result[i] = Math.Min(strip, LeadingWhitespace(body));
        }
    }

    private static int LeadingWhitespace(ReadOnlySpan<char> text)
    {
        var k = 0;
        while (k < text.Length && char.IsWhiteSpace(text[k])) k++;
        return k;
    }

    private static int CommonPrefix(string a, ReadOnlySpan<char> b)
    {
        var k = 0;
        while (k < a.Length && k < b.Length && a[k] == b[k]) k++;
        return k;
    }

    /// <summary>@@ の行の代わりに出す区切り：git が添える関数名などの見出し（あれば）だけ。位置は行番号の欄が言う。</summary>
    internal static string GapLabel(string text)
    {
        if (!text.StartsWith("@@", StringComparison.Ordinal)) return text.Trim();
        var close = text.IndexOf("@@", 2, StringComparison.Ordinal);
        var tail = close < 0 ? "" : text[(close + 2)..].Trim();
        return tail.Length == 0 ? "⋯" : "⋯ " + tail;
    }
}
