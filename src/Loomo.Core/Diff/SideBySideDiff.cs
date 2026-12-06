using System;
using System.Collections.Generic;

namespace sk0ya.Loomo.Core.Diff;

/// <summary>左右並び差分の1セルの種別。Empty は片側だけ行がある箇所の詰め物。</summary>
public enum SideCellKind
{
    Empty,
    Context,
    Added,
    Removed,
    Gap,     // 省略マーカー／ハンク見出し（左右共通の1行として表示する）
    Header   // git パッチのヘッダ行（左右共通の1行として表示する）
}

/// <summary>
/// 左右並び差分の1行。Gap / Header は左右共通行（両セルに同じ種別・同じテキストが入る）。
/// <paramref name="LeftLine"/> / <paramref name="RightLine"/> は1始まりの行番号（その側に行が無い
/// Empty セルや共通行では null）。実際のファイルのように行番号付きで対比するために使う。
/// </summary>
public sealed record SideBySideRow(
    SideCellKind LeftKind, string LeftText, SideCellKind RightKind, string RightText,
    int? LeftLine = null, int? RightLine = null)
{
    /// <summary>左右共通で表示する1行（ヘッダ・省略マーカー）を作る。</summary>
    public static SideBySideRow Shared(SideCellKind kind, string text) => new(kind, text, kind, text);
}

/// <summary>
/// 統合（unified）形式の差分を左右並び（side-by-side）の行列へ変換する。UI 非依存。
/// 削除行は左・追加行は右に置き、連続する削除／追加のかたまりを行単位で対にする。
/// </summary>
public static class SideBySideDiff
{
    /// <summary>
    /// <see cref="DiffUtil.Compute"/> / <see cref="DiffUtil.ComputeFull"/> の結果
    /// （Context/Added/Removed/Gap）を左右並びへ変換する。各行に1始まりの行番号を付ける。
    /// </summary>
    public static IReadOnlyList<SideBySideRow> Build(IReadOnlyList<DiffLine> lines)
    {
        var rows = new List<SideBySideRow>();
        var removed = new List<(string Text, int Line)>();
        var added = new List<(string Text, int Line)>();
        var oldLine = 1;
        var newLine = 1;

        foreach (var line in lines)
        {
            switch (line.Kind)
            {
                case DiffLineKind.Removed: removed.Add((line.Text, oldLine++)); break;
                case DiffLineKind.Added: added.Add((line.Text, newLine++)); break;
                case DiffLineKind.Gap:
                    FlushChanges(rows, removed, added);
                    rows.Add(SideBySideRow.Shared(SideCellKind.Gap, line.Text));
                    break;
                default:
                    FlushChanges(rows, removed, added);
                    // 空白を無視した比較では、文脈行でも左右の綴りが違うことがある（左は旧側の綴り）。
                    rows.Add(new SideBySideRow(
                        SideCellKind.Context, line.LeftText, SideCellKind.Context, line.Text,
                        oldLine++, newLine++));
                    break;
            }
        }
        FlushChanges(rows, removed, added);
        return rows;
    }

    /// <summary>
    /// git の unified diff テキストを左右並びへ変換する。行番号はハンク見出し（<c>@@</c>）から復元する。
    /// <paramref name="hideChrome"/> が true のときは git ヘッダ行・ハンク見出しを行に含めない
    /// （全文コンテキストの差分を「実際のファイルのように」見せる左右表示用）。
    /// </summary>
    public static IReadOnlyList<SideBySideRow> FromUnifiedPatch(string patchText, bool hideChrome = false)
    {
        var rows = new List<SideBySideRow>();
        var removed = new List<(string Text, int Line)>();
        var added = new List<(string Text, int Line)>();
        var oldLine = 0;
        var newLine = 0;
        // ハンクの中かどうか。中では先頭1文字だけで分類する（本文の `---`/`+++` をヘッダと読まないため）。
        var inHunk = false;

        var lines = patchText.Replace("\r\n", "\n").Split('\n');
        // パッチは改行で終わるので、割ると最後に空の要素が残る。それは行ではない——文脈行として数えると、
        // 削除されたファイルの右（新側）に「0 行目」が生える（§24.117 で片側だけを出す判定を狂わせた）。
        var count = lines.Length > 0 && lines[^1].Length == 0 ? lines.Length - 1 : lines.Length;
        foreach (var raw in lines.AsSpan(0, count))
        {
            switch (ClassifyPatchLine(raw, inHunk))
            {
                case SideCellKind.Removed: removed.Add((raw[1..], oldLine++)); break;
                case SideCellKind.Added: added.Add((raw[1..], newLine++)); break;
                case SideCellKind.Gap:
                    FlushChanges(rows, removed, added);
                    if (TryParseHunkStarts(raw, out var o, out var n)) { oldLine = o; newLine = n; }
                    if (!hideChrome) rows.Add(SideBySideRow.Shared(SideCellKind.Gap, raw));
                    inHunk = true;
                    break;
                case SideCellKind.Header:
                    FlushChanges(rows, removed, added);
                    if (!hideChrome) rows.Add(SideBySideRow.Shared(SideCellKind.Header, raw));
                    // 「\ No newline at end of file」はハンクの中のマーカー（ハンクはまだ続く）。
                    if (!raw.StartsWith("\\", StringComparison.Ordinal)) inHunk = false;
                    break;
                default:
                    FlushChanges(rows, removed, added);
                    var text = raw.Length > 0 ? raw[1..] : "";
                    rows.Add(new SideBySideRow(
                        SideCellKind.Context, text, SideCellKind.Context, text, oldLine++, newLine++));
                    break;
            }
        }
        FlushChanges(rows, removed, added);
        return rows;
    }

    /// <summary>
    /// 全文の左右並び（<see cref="FromUnifiedPatch"/> の <c>hideChrome</c> など、全行を持つもの）から左右の本文を
    /// 組み直し、<paramref name="options"/> で比べ直す。git の出力をそのまま使えない比べ方（空白の無視で、
    /// 左に旧側の本当の綴りを残したいとき）のための入口。行番号は組み直した本文の行＝実ファイルの行のまま。
    /// </summary>
    public static IReadOnlyList<SideBySideRow> Rediff(IReadOnlyList<SideBySideRow> rows, DiffOptions options)
    {
        var left = new List<string>();
        var right = new List<string>();
        foreach (var row in rows)
        {
            if (row.LeftLine is not null) left.Add(row.LeftText);
            if (row.RightLine is not null) right.Add(row.RightText);
        }
        return Build(DiffUtil.ComputeFull(string.Join("\n", left), string.Join("\n", right), options));
    }

    /// <summary>ハンク見出し <c>@@ -a,b +c,d @@</c> から左右の開始行番号（a, c）を取り出す。</summary>
    public static bool TryParseHunkStarts(string line, out int oldStart, out int newStart)
    {
        oldStart = newStart = 0;
        var m = System.Text.RegularExpressions.Regex.Match(
            line, @"^@@ -(\d+)(?:,\d+)? \+(\d+)(?:,\d+)? @@");
        if (!m.Success) return false;
        oldStart = int.Parse(m.Groups[1].Value);
        newStart = int.Parse(m.Groups[2].Value);
        return true;
    }

    /// <summary>
    /// git の unified diff 1行を表示種別へ分類する（Empty は返さない）。
    ///
    /// <para><paramref name="inHunk"/> は「この行はハンク（<c>@@</c> のあと）の中か」。<b>ハンクの中では
    /// 先頭1文字だけで決める</b>——本文にはプレフィックス1文字が付くので、<c>---</c> という本文の削除行は
    /// <c>----</c>、<c>+++</c> の追加行は <c>++++</c> になり、ヘッダの綴り（<c>---</c>/<c>+++</c>）と
    /// 見分けが付かなくなる。ハンクの中身をヘッダと読むと、水平線・フロントマターの囲み・setext 見出しの
    /// 下線が<b>行ごと消えて</b>別の文書になる（Markdown レンダリング差分＝§24.10 はそれを再構成するので、
    /// 誤りが見えない形で紛れ込む）。既定の <c>false</c> は従来どおりの綴りによる判定。</para>
    /// </summary>
    public static SideCellKind ClassifyPatchLine(string line, bool inHunk)
    {
        if (!inHunk)
            return ClassifyPatchLine(line);
        if (line.StartsWith("@@", StringComparison.Ordinal)) return SideCellKind.Gap;   // 次のハンク
        if (line.Length == 0) return SideCellKind.Context;
        switch (line[0])
        {
            case ' ': return SideCellKind.Context;
            case '+': return SideCellKind.Added;
            case '-': return SideCellKind.Removed;
            case '\\': return SideCellKind.Header;   // 「\ No newline at end of file」
            default: return ClassifyPatchLine(line);     // ハンクが終わって次のファイルの見出しへ入った
        }
    }

    /// <summary>綴りだけで分類する（ハンクの外＝ファイルの見出し・ハンク見出し）。</summary>
    public static SideCellKind ClassifyPatchLine(string line)
    {
        if (line.StartsWith("+++", StringComparison.Ordinal)
            || line.StartsWith("---", StringComparison.Ordinal)
            || line.StartsWith("diff ", StringComparison.Ordinal)
            || line.StartsWith("index ", StringComparison.Ordinal)
            || line.StartsWith("new file", StringComparison.Ordinal)
            || line.StartsWith("deleted file", StringComparison.Ordinal)
            || line.StartsWith("rename ", StringComparison.Ordinal)
            || line.StartsWith("similarity ", StringComparison.Ordinal)
            || line.StartsWith("Binary files", StringComparison.Ordinal)
            || line.StartsWith("\\", StringComparison.Ordinal)
            || line.StartsWith("#", StringComparison.Ordinal))
            return SideCellKind.Header;
        if (line.StartsWith("@@", StringComparison.Ordinal)) return SideCellKind.Gap;
        if (line.StartsWith("+", StringComparison.Ordinal)) return SideCellKind.Added;
        if (line.StartsWith("-", StringComparison.Ordinal)) return SideCellKind.Removed;
        return SideCellKind.Context;
    }

    /// <summary>
    /// 溜めた削除（左）と追加（右）を左右に並べて吐き出す。似ている行どうしを同じ高さに置き
    /// （<see cref="LinePairing"/>）、足りない側は Empty で埋める。
    /// </summary>
    private static void FlushChanges(
        List<SideBySideRow> rows,
        List<(string Text, int Line)> removed,
        List<(string Text, int Line)> added)
    {
        if (removed.Count == 0 && added.Count == 0)
            return;
        var pairs = LinePairing.Pair(removed.ConvertAll(r => r.Text), added.ConvertAll(a => a.Text));
        foreach (var (r, a) in pairs)
        {
            var (leftKind, leftText, leftLine) = r >= 0
                ? (SideCellKind.Removed, removed[r].Text, (int?)removed[r].Line)
                : (SideCellKind.Empty, "", (int?)null);
            var (rightKind, rightText, rightLine) = a >= 0
                ? (SideCellKind.Added, added[a].Text, (int?)added[a].Line)
                : (SideCellKind.Empty, "", (int?)null);
            rows.Add(new SideBySideRow(leftKind, leftText, rightKind, rightText, leftLine, rightLine));
        }
        removed.Clear();
        added.Clear();
    }
}
