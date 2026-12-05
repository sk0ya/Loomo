using System;
using System.Collections.Generic;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.Core.Diff;

namespace sk0ya.Loomo.App.Services;

/// <summary>
/// 左右並びの下の「行の詳細」（WinMerge の詳細ペイン）：キャレットのある行を、旧・新の2段に折り返して出す。
/// 左右のエディタは行を揃えるために折り返しを切っているので、長い行の違いは横へスクロールしないと読めなかった。
/// ここでは1行を丸ごと折り返し、変わった文字だけを濃く塗る。変わった範囲の中の空白は「·」「→」で見せる
/// ——字下げだけを直した行は、そうしないと何が違うのか見えない。
/// </summary>
internal sealed class DiffLineDetailPresenter
{
    // エディタの差分の色（Editor の EditorTheme の Diff*）と同じ色相。
    private static readonly Brush AddedLine = DiffFlowDocumentRenderer.FrozenBrush("#2E4CAF50");
    private static readonly Brush RemovedLine = DiffFlowDocumentRenderer.FrozenBrush("#2EE57373");
    private static readonly Brush ModifiedLine = DiffFlowDocumentRenderer.FrozenBrush("#44FFB74D");
    private static readonly Brush ModifiedChange = DiffFlowDocumentRenderer.FrozenBrush("#80FF9F30");

    private readonly TextBlock _leftNumber;
    private readonly TextBlock _leftText;
    private readonly TextBlock _rightNumber;
    private readonly TextBlock _rightText;

    internal DiffLineDetailPresenter(TextBlock leftNumber, TextBlock leftText, TextBlock rightNumber, TextBlock rightText)
    {
        _leftNumber = leftNumber;
        _leftText = leftText;
        _rightNumber = rightNumber;
        _rightText = rightText;
    }

    /// <summary>行 <paramref name="row"/> を出す。null なら（行が無い差分）空にする。</summary>
    internal void Show(DiffSideRowVm? row)
    {
        var change = row is not null && DiffEditorAlignment.IsChangedPair(row) ? DiffInlineHighlighter.ForSideRow(row) : null;
        Fill(_leftNumber, _leftText, row?.LeftLine, row?.LeftText, row?.LeftKind, change?.Left, otherHasLine: row?.RightLine.Length > 0, left: true);
        Fill(_rightNumber, _rightText, row?.RightLine, row?.RightText, row?.RightKind, change?.Right, otherHasLine: row?.LeftLine.Length > 0, left: false);
    }

    private static void Fill(
        TextBlock number, TextBlock text, string? line, string? body, string? kind,
        IReadOnlyList<TextSpan>? changes, bool otherHasLine, bool left)
    {
        text.Inlines.Clear();
        text.Background = null;
        if (line is not { Length: > 0 })
        {
            number.Text = "";
            if (otherHasLine)
                text.Inlines.Add(Dim(left ? "（旧い側にこの行は無い — 新しく足された行）" : "（新しい側にこの行は無い — 消された行）"));
            return;
        }
        number.Text = line;
        body ??= "";
        if (changes is not null)
        {
            text.Background = ModifiedLine;
            foreach (var part in Split(body, changes))
                text.Inlines.Add(part);
            return;
        }
        text.Background = kind switch
        {
            "Added" => AddedLine,
            "Removed" => RemovedLine,
            _ => null,
        };
        text.Inlines.Add(new Run(body.Length == 0 ? " " : body));
    }

    /// <summary>本文を変わった範囲で割り、範囲の中だけ濃く塗って空白を見える記号にする。</summary>
    internal static List<Run> Split(string body, IReadOnlyList<TextSpan> changes)
    {
        var runs = new List<Run>();
        var position = 0;
        foreach (var span in changes)
        {
            var start = Math.Clamp(span.Start, position, body.Length);
            var end = Math.Clamp(span.End, start, body.Length);
            if (start > position) runs.Add(new Run(body[position..start]));
            if (end > start) runs.Add(new Run(ShowWhitespace(body[start..end])) { Background = ModifiedChange });
            position = end;
        }
        if (position < body.Length) runs.Add(new Run(body[position..]));
        if (runs.Count == 0) runs.Add(new Run(" "));
        return runs;
    }

    internal static string ShowWhitespace(string text) => text.Replace(' ', '·').Replace('\t', '→');

    private static Run Dim(string text)
    {
        var run = new Run(text) { FontStyle = System.Windows.FontStyles.Italic };
        run.SetResourceReference(TextElement.ForegroundProperty, "FgDim");
        return run;
    }
}
