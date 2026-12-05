using System.IO;
using System.Text;
using sk0ya.Loomo.App.ViewModels;

namespace sk0ya.Loomo.App.Services;

/// <summary>
/// Diff の本文で選んだ行を、Claude Code へ渡す形にしたもの（§24.114）。右がいまのファイルなら行の場所（<c>@path#L12-18</c>）、
/// そうでなければ（左の前の版・コミットの中身・頼みごとの前後）選んだ行の抜き出し——行番号がいまのファイルと合わないので、
/// 場所だけ渡すと Claude は別の行を読む。
/// </summary>
/// <param name="Place">入力欄に見せる短い場所（「app.cs 12–18 行」）。</param>
/// <param name="Excerpt">抜き出し（Markdown）。場所で渡すときは null。</param>
public sealed record DiffClaudeSelection(string Place, IReadOnlyList<ClaudeHandoffLocation> Locations, string? Excerpt)
{
    /// <summary>右がいまのファイル（Diff で編集できる側）：選んだ行の場所。行は 0 始まり。</summary>
    public static DiffClaudeSelection ForCurrentFile(string path, int startLine0, int endLine0)
    {
        var (start, end) = startLine0 <= endLine0 ? (startLine0, endLine0) : (endLine0, startLine0);
        return new DiffClaudeSelection($"{Path.GetFileName(path)} {Lines(start + 1, end + 1)}",
            [new ClaudeHandoffLocation(path, start, end)], null);
    }

    /// <summary>左右並びの行 <paramref name="fromRow"/>〜<paramref name="toRow"/> の抜き出し。選んだのが <paramref name="left"/> の側か。
    /// 中身のある行が無ければ null。</summary>
    public static DiffClaudeSelection? FromSideRows(
        string path, string diffTitle, IReadOnlyList<DiffSideRowVm> rows, int fromRow, int toRow, bool left)
    {
        if (rows.Count == 0 || fromRow < 0 || toRow < 0)
            return null;
        if (fromRow > toRow)
            (fromRow, toRow) = (toRow, fromRow);
        var lines = new List<string>();
        var numbers = new List<int>();
        for (var i = fromRow; i <= Math.Min(toRow, rows.Count - 1); i++)
        {
            var row = rows[i];
            if (row.LeftKind == "Header" || row.RightKind == "Header")
                continue;
            var hasLeft = row.LeftLine.Length > 0;
            var hasRight = row.RightLine.Length > 0;
            if (hasLeft && hasRight && row.LeftKind == "Context" && row.RightKind == "Context")
            {
                lines.Add(" " + row.RightText);
            }
            else
            {
                if (hasLeft) lines.Add("-" + row.LeftText);
                if (hasRight) lines.Add("+" + row.RightText);
            }
            if (int.TryParse(left ? row.LeftLine : row.RightLine, out var number))
                numbers.Add(number);
        }
        if (lines.Count == 0)
            return null;
        var side = left ? "前の版" : "後の版";
        var place = numbers.Count > 0
            ? $"{Path.GetFileName(path)} の{side} {Lines(numbers.Min(), numbers.Max())}（選んだ行を抜き出して渡す）"
            : $"{Path.GetFileName(path)} の選んだ行（抜き出して渡す）";
        return new DiffClaudeSelection(place, [], BuildExcerpt(path, diffTitle, lines));
    }

    /// <summary>統合表示で選んだ行（<see cref="DiffRowVm"/> の添字）の抜き出し。中身のある行が無ければ null。</summary>
    public static DiffClaudeSelection? FromUnifiedRows(string path, string diffTitle, IReadOnlyList<DiffRowVm> rows, IEnumerable<int> indices)
    {
        var lines = new List<string>();
        foreach (var i in indices.Where(i => i >= 0 && i < rows.Count).Distinct().Order())
        {
            var row = rows[i];
            if (row.Kind == "Header")
                continue;
            if (row.Prefixed)
            {
                lines.Add(row.Text);
                continue;
            }
            lines.Add(row.Kind switch { "Added" => "+", "Removed" => "-", _ => " " } + row.Text);
        }
        if (lines.Count == 0)
            return null;
        return new DiffClaudeSelection($"{Path.GetFileName(path)} の選んだ {lines.Count} 行（抜き出して渡す）", [], BuildExcerpt(path, diffTitle, lines));
    }

    private static string Lines(int start, int end) => start == end ? $"{start} 行" : $"{start}–{end} 行";

    /// <summary>抜き出しの文書。どのファイルのどの差分かを頭に書く（一時ファイルなので、Claude はこれだけを読む）。</summary>
    internal static string BuildExcerpt(string path, string diffTitle, IReadOnlyList<string> lines)
    {
        var text = new StringBuilder()
            .AppendLine("# Diff で選んだ行")
            .AppendLine()
            .Append("- ファイル: ").AppendLine(path);
        if (diffTitle.Length > 0)
            text.Append("- 差分: ").AppendLine(diffTitle);
        text.AppendLine("- `-` は前の版の行、`+` は後の版の行、空白で始まる行は変わっていない行")
            .AppendLine()
            .AppendLine("```diff");
        foreach (var line in lines)
            text.AppendLine(line);
        return text.AppendLine("```").ToString();
    }
}
