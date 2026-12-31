using Editor.Core.Syntax;
using sk0ya.Loomo.Core.Diff;

namespace sk0ya.Loomo.App.Services;

/// <summary>統合表示の組み立て結果（行＋その行の構文トークン）。行と色付けを一組で運ぶための器。</summary>
internal sealed record UnifiedContent(
    List<DiffRowVm> Rows, IReadOnlyList<SyntaxToken[]?> Syntax, IReadOnlyList<IReadOnlyList<TextSpan>?> Inline)
{
    /// <summary>移動したブロックの印（§24.70）。行内差分は移動の行から外してある。</summary>
    public IReadOnlyList<DiffMove?> Moves { get; init; } = DiffMoveHighlighter.None;

    public string LineEndingNotice { get; init; } = "";

    /// <summary>移動の印を付け、移動の行の行内差分を外した組（同じかたまりの無関係な行と対になった範囲を出さない）。</summary>
    public UnifiedContent WithMoves()
    {
        var moves = DiffMoveHighlighter.ForUnified(Rows);
        return this with { Moves = moves, Inline = DiffMoveHighlighter.WithoutMovedInline(Inline, moves) };
    }
}

/// <summary>左右並び表示の組み立て結果。構文の色はエディタ自身が付ける。</summary>
internal sealed record SideContent(List<DiffSideRowVm> Rows)
{
    public string LineEndingNotice { get; init; } = "";
}

/// <summary>1 ファイル分の行と、その行の構文・行内差分。</summary>
internal sealed record ContinuousPart(
    DiffFileItem Item, IReadOnlyList<DiffRowVm> Rows,
    IReadOnlyList<SyntaxToken[]?> Syntax, IReadOnlyList<IReadOnlyList<TextSpan>?> Inline, bool Viewed = false);

/// <summary>差分の本文の行を組み立てる計算。画面の状態には触れない。</summary>
internal static class DiffContent
{
    /// <summary>git のパッチを統合表示の行にする（どのファイルかを言うだけの先頭の行は隠す）。</summary>
    internal static List<DiffRowVm> PatchRows(string patch, int context)
        => patch.Replace("\r\n", "\n").Split('\n').Skip(HiddenPatchRows(patch, context))
            .Select(raw => new DiffRowVm(SideBySideDiff.ClassifyPatchLine(raw).ToString(), raw) { Prefixed = true }).ToList();

    internal static (int Added, int Removed) Count(IEnumerable<DiffRowVm> rows)
    {
        var kinds = rows.CountBy(row => row.Kind).ToDictionary();
        return (kinds.GetValueOrDefault(nameof(DiffLineKind.Added)), kinds.GetValueOrDefault(nameof(DiffLineKind.Removed)));
    }

    /// <summary>左右並びの全文表示で使うコンテキスト行数（ファイル全体を含めるための大きな値）。</summary>
    internal const int FullFileContext = 1_000_000;

    internal const string NoDiffMessage = "（差分はありません）";

    /// <summary>
    /// 統合表示で隠すパッチ先頭の行数。<c>diff --git</c>・<c>index</c>・<c>---</c>/<c>+++</c>（と新規・削除のモード行）は、
    /// どのファイルかを一覧と見出しが既に言っているので、読む邪魔でしかない（左右の表示も隠している）。
    /// 全文はハンクが 1 つでファイルの 1 行目から始まるので、唯一の <c>@@</c> まで隠す（行番号は @@ が無ければ 1 行目から
    /// 数える＝<see cref="DiffRowLineMapper.LineForUnifiedRow"/>）。折りたたむ表示はハンクの切れ目に @@ が要るので、その手前まで。
    /// 行の添字をパッチの行へ戻す所（ステージの印・選んだ行の行番号）は、必ずこの数だけずらして数える。
    /// 折りたたむ表示で、名前の変更・モードの変更などを言う行が混じる見出しは、それが中身なので残す（0）。
    /// </summary>
    internal static int HiddenPatchRows(string patch, int context)
    {
        var lines = patch.Replace("\r\n", "\n").Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            if (lines[i].StartsWith("@@", StringComparison.Ordinal))
                return context == FullFileContext ? i + 1 : i;
            if (context != FullFileContext && !IsPlainPatchChrome(lines[i]))
                return 0;
        }
        return 0;   // ハンクの無いパッチ（バイナリ・モード変更だけ）は見出しが中身なので残す
    }

    private static bool IsPlainPatchChrome(string line)
        => line.StartsWith("diff --git ", StringComparison.Ordinal)
           || line.StartsWith("index ", StringComparison.Ordinal)
           || line.StartsWith("--- ", StringComparison.Ordinal)
           || line.StartsWith("+++ ", StringComparison.Ordinal)
           || line.StartsWith("new file mode ", StringComparison.Ordinal)
           || line.StartsWith("deleted file mode ", StringComparison.Ordinal);

    internal static UnifiedContent UnifiedMessage(string message)
        => new([new DiffRowVm("Header", message)], DiffSyntaxHighlighter.None, DiffInlineHighlighter.None);

    internal static SideContent SideMessage(string message)
        => new([SharedRow("Header", message)]);

    internal static List<DiffSideRowVm> MarkStaged(List<DiffSideRowVm> rows, StagedChangeMap map)
        => rows.Select(row => row with
        {
            LeftStaged = row.LeftKind == "Removed" && int.TryParse(row.LeftLine, out var head) && map.IsStagedRemoval(head),
            RightStaged = row.RightKind == "Added" && int.TryParse(row.RightLine, out var work) && map.IsStagedAddition(work),
        }).ToList();

    /// <summary>統合表示の行（パッチを改行で分割したものと1対1）へ印を付ける。</summary>
    internal static List<DiffRowVm> MarkStaged(List<DiffRowVm> rows, string patch, int context, StagedChangeMap map)
    {
        var lines = UnifiedPatchEditor.DescribeLines(patch);
        var hidden = HiddenPatchRows(patch, context);   // 全文で隠した先頭の行ぶん、行の添字とパッチの行がずれる
        return rows.Select((row, i) => i + hidden < lines.Count && lines[i + hidden] is { Marker: not '\0' } line
            ? row with
            {
                Staged = line.Marker == '-' ? map.IsStagedRemoval(line.OldLine) : map.IsStagedAddition(line.NewLine),
            }
            : row).ToList();
    }

    /// <summary>ファイルの見出しの行。どのファイルか・増減の行数。</summary>
    internal static DiffRowVm FileHeader(DiffFileItem item, IEnumerable<DiffRowVm> rows, bool viewed = false)
    {
        var (added, removed) = Count(rows);
        return new("Header", viewed
            ? $"━━ {item.DisplayPath}　+{added} −{removed}　✓ 見た（畳んだ）"
            : $"━━ {item.DisplayPath}　+{added} −{removed}", Owner: item);
    }

    /// <summary>ファイルごとの行を、見出しを挟んで 1 本につなぐ。構文・行内差分は行と 1 対 1 のまま（見出しは色なし）。</summary>
    internal static UnifiedContent Join(IReadOnlyList<ContinuousPart> parts, int omittedFiles)
    {
        var rows = new List<DiffRowVm>();
        var syntax = new List<SyntaxToken[]?>();
        var inline = new List<IReadOnlyList<TextSpan>?>();
        foreach (var part in parts)
        {
            rows.Add(FileHeader(part.Item, part.Rows, part.Viewed));
            syntax.Add(null);
            inline.Add(null);
            if (part.Viewed)
                continue;
            for (var i = 0; i < part.Rows.Count; i++)
            {
                rows.Add(part.Rows[i] with { Owner = part.Item });
                syntax.Add(i < part.Syntax.Count ? part.Syntax[i] : null);
                inline.Add(i < part.Inline.Count ? part.Inline[i] : null);
            }
        }
        if (omittedFiles > 0)
        {
            rows.Add(new DiffRowVm("Header", $"…ここまで（残り {omittedFiles} ファイルは一覧から 1 つずつ開いてください）"));
            syntax.Add(null);
            inline.Add(null);
        }
        return rows.Count == 0 ? UnifiedMessage(NoDiffMessage) : new UnifiedContent(rows, syntax, inline);
    }

    private static DiffSideRowVm SharedRow(string kind, string text) => new(kind, text, kind, text, "", "");

    internal static List<DiffSideRowVm> ToSideRows(IReadOnlyList<SideBySideRow> source)
    {
        var rows = new List<DiffSideRowVm>(source.Count);
        foreach (var row in source)
            rows.Add(new DiffSideRowVm(
                row.LeftKind.ToString(), row.LeftText, row.RightKind.ToString(), row.RightText,
                row.LeftLine?.ToString() ?? "", row.RightLine?.ToString() ?? ""));
        return rows;
    }
}
