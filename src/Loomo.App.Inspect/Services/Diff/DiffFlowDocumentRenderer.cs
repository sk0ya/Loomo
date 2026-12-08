using Editor.Core.Syntax;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.Core.Diff;

namespace sk0ya.Loomo.App.Services;

internal readonly record struct DiffUnifiedDocumentBuild(FlowDocument Document, ChunkedAppendState Build);

/// <summary>差分行を FlowDocument へ描画し、幅を測る。</summary>
internal sealed class DiffFlowDocumentRenderer
{
    internal const double LineHeight = 16.0;
    // 増減は行の背景と行頭の +／- の色だけで言う。本文の文字は染めない——赤い地に赤い字はコントラストが落ち、
    // 構文色の付かない所（XAML の続きの行の属性など）だけ赤／緑になって、色の意味が 2 つに割れていた。
    private static readonly Brush AddedBackground = FrozenBrush("#264CAF50");
    private static readonly Brush AddedForeground = FrozenBrush("#FF81C784");
    private static readonly Brush RemovedBackground = FrozenBrush("#26E57373");
    private static readonly Brush RemovedForeground = FrozenBrush("#FFE57373");

    /// <summary>行番号の Run の印。コピーするときはこの Run を外す（<see cref="SelectedText"/>）。</summary>
    internal static readonly object GutterTag = new();
    // 行内差分（行の中で実際に変わった文字）。行の背景と同じ色相をずっと濃くして、行の色の上に重ねる。
    private static readonly Brush AddedChangeBackground = FrozenBrush("#664CAF50");
    private static readonly Brush RemovedChangeBackground = FrozenBrush("#66E57373");
    // 移動したブロック（§24.70）。赤／緑と見分けられる別の色相（移動元＝紫・移動先＝青）にし、左端に同じ色の帯を立てる。
    private static readonly Brush MovedSourceBackground = FrozenBrush("#249575CD");
    private static readonly Brush MovedTargetBackground = FrozenBrush("#244FA3F7");
    private static readonly Brush MovedSourceBar = FrozenBrush("#FF9575CD");
    private static readonly Brush MovedTargetBar = FrozenBrush("#FF4FA3F7");
    private static readonly Func<TokenKind, Brush?> ThemeForeground = EditorSyntaxColors.Foreground;

    private readonly FrameworkElement _owner;
    private Typeface? _monoTypeface;

    internal DiffFlowDocumentRenderer(FrameworkElement owner) => _owner = owner;

    internal DiffUnifiedDocumentBuild BuildUnified(
        IReadOnlyList<DiffRowVm> rows, IReadOnlyList<SyntaxToken[]?> syntax,
        IReadOnlyList<IReadOnlyList<TextSpan>?>? inline = null, IReadOnlyList<DiffMove?>? moves = null)
    {
        inline ??= DiffInlineHighlighter.None;
        moves ??= DiffMoveHighlighter.None;
        var numbers = DiffUnifiedGutter.LineNumbers(rows);
        var indent = DiffUnifiedGutter.CommonIndent(rows);
        var digits = numbers.Max(n => n?.ToString(CultureInfo.InvariantCulture).Length) ?? 0;
        string Gutter(int index) => digits == 0
            ? ""
            : (numbers[index]?.ToString(CultureInfo.InvariantCulture) ?? "").PadLeft(digits) + " ";
        // 左端のステージの帯（枠3＋余白3）のぶん広げる。足さないと最長の行が折り返す。
        var shown = rows.Select((row, i) => Gutter(i) + (row.Kind == "Gap"
            ? DiffUnifiedGutter.GapLabel(row.Text)
            : row.Text.Remove(DiffUnifiedGutter.MarkerLength(row), indent[i])));
        var document = NewDocument(MeasureMaxWidth(shown) + StagedBarWidth);
        var build = new ChunkedAppendState(rows.Count, (start, end) =>
        {
            for (var index = start; index < end; index++)
            {
                var paragraph = TextParagraph(
                    rows[index].Text, rows[index].Kind, TokensAt(syntax, index), rows[index].Staged,
                    index < inline.Count ? inline[index] : null,
                    DiffUnifiedGutter.MarkerLength(rows[index]), indent[index], Gutter(index));
                if (index < moves.Count && moves[index] is { } move)
                    MarkMoved(paragraph, move, rows[index].Staged, document);
                document.Blocks.Add(paragraph);
            }
        });
        return new DiffUnifiedDocumentBuild(document, build);
    }

    /// <summary>移動したブロックの行の見た目と、ダブルクリックで相手の側へ飛ぶ口（§24.70）。相手の段落は分割して組み立てる途中で
    /// まだ無いことがあるので、押された時点で文書から引く（行と段落は 1 対 1・同じ順）。</summary>
    private static void MarkMoved(Paragraph paragraph, DiffMove move, bool staged, FlowDocument document)
    {
        paragraph.Background = move.IsSource ? MovedSourceBackground : MovedTargetBackground;
        if (!staged)
            paragraph.BorderBrush = move.IsSource ? MovedSourceBar : MovedTargetBar;
        paragraph.ToolTip = DiffMoveHighlighter.ToolTip(move);
        paragraph.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount != 2) return;
            if (document.Blocks.ElementAtOrDefault(move.CounterpartRow) is { } target)
            {
                target.BringIntoView();
                e.Handled = true;
            }
        };
    }

    internal static List<Run> SyntaxRuns(
        string text, SyntaxToken[] tokens, Func<TokenKind, Brush?>? foreground = null,
        IReadOnlyList<TextSpan>? changes = null, Brush? changeBackground = null)
    {
        foreground ??= ThemeForeground;
        var segments = DiffSyntaxRunMapper.SplitByChanges(
            DiffSyntaxRunMapper.Map(text, tokens, token => foreground(token)), changes);
        var runs = new List<Run>(segments.Count);
        foreach (var segment in segments)
        {
            var run = new Run(text[segment.Start..segment.End]);
            if (segment.ForegroundKey is Brush brush) run.Foreground = brush;
            else run.SetResourceReference(TextElement.ForegroundProperty, "Fg");
            if (segment.Changed && changeBackground is not null) run.Background = changeBackground;
            runs.Add(run);
        }
        return runs;
    }

    /// <summary>行内差分の範囲だけ背景を濃くした、構文色なしの Run 列（文字は本文の色）。</summary>
    internal static List<Run> PlainRuns(string text, IReadOnlyList<TextSpan> changes, Brush changeBackground)
    {
        var whole = new[] { new DiffSyntaxRun(0, text.Length, null) };
        var runs = new List<Run>();
        foreach (var segment in DiffSyntaxRunMapper.SplitByChanges(whole, changes))
        {
            var run = new Run(text[segment.Start..segment.End]);
            run.SetResourceReference(TextElement.ForegroundProperty, "Fg");
            if (segment.Changed) run.Background = changeBackground;
            runs.Add(run);
        }
        return runs;
    }

    private FlowDocument NewDocument(double? pageWidth)
    {
        var document = new FlowDocument
        {
            PagePadding = new Thickness(0),
            FontFamily = new FontFamily("Cascadia Mono, Consolas"),
            FontSize = UiFontManager.Scaled(12),
        };
        if (pageWidth is double width) document.PageWidth = width;
        return document;
    }

    private double MeasureMaxWidth(IEnumerable<string> lines)
    {
        var typeface = _monoTypeface ??= new Typeface(
            new FontFamily("Cascadia Mono, Consolas"),
            FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        return MonospacePageWidth.Measure(
            lines, typeface, UiFontManager.Scaled(12), VisualTreeHelper.GetDpi(_owner).PixelsPerDip);
    }

    /// <summary>ステージ済みの行の左端の帯（左右並びの中央の帯と同じ色）。追加／削除の色はそのまま残す——
    /// 「何が変わったか」と「インデックスに入ったか」は別の軸。</summary>
    private static readonly Brush StagedBar = FrozenBrush("#FF42A5F5");
    private const double StagedBarWidth = 6;

    /// <param name="markerLength">行頭の +／-／空白の 1 文字（git のパッチ）の長さ。本文と分けて、増減の色はここにだけ付ける。</param>
    /// <param name="strip">本文の頭から詰める共通の字下げの文字数（<see cref="DiffUnifiedGutter.CommonIndent"/>）。</param>
    /// <param name="gutter">行番号の欄（桁を揃えた文字列。空なら出さない）。</param>
    private static Paragraph TextParagraph(
        string text, string kind, SyntaxToken[]? tokens = null, bool staged = false,
        IReadOnlyList<TextSpan>? changes = null, int markerLength = 0, int strip = 0, string gutter = "")
    {
        var paragraph = NewParagraph();
        // 帯の幅ぶん、ステージしていない行も左を空けて桁を揃える。
        paragraph.BorderThickness = new Thickness(3, 0, 0, 0);
        paragraph.Padding = new Thickness(3, 0, 0, 0);
        paragraph.BorderBrush = staged ? StagedBar : Brushes.Transparent;
        paragraph.Background = kind switch
        {
            "Added" => AddedBackground,
            "Removed" => RemovedBackground,
            _ => null,
        };
        if (gutter.Length > 0)
        {
            var number = new Run(gutter) { Tag = GutterTag };
            number.SetResourceReference(TextElement.ForegroundProperty, "FgDim");
            paragraph.Inlines.Add(number);
        }
        if (kind is "Gap" or "Header")
        {
            var label = new Run(kind == "Gap" ? DiffUnifiedGutter.GapLabel(text) : text);
            label.SetResourceReference(TextElement.ForegroundProperty, "FgDim");
            if (text.StartsWith("━━", StringComparison.Ordinal))
            {
                // 通しで読むときのファイルの見出し：本文の色・太字で、ファイルの切れ目を目立たせる
                label.SetResourceReference(TextElement.ForegroundProperty, "Fg");
                label.FontWeight = FontWeights.SemiBold;
            }
            paragraph.Inlines.Add(label);
            return paragraph;
        }

        markerLength = Math.Clamp(markerLength, 0, text.Length);
        strip = Math.Clamp(strip, 0, text.Length - markerLength);
        if (markerLength > 0)
        {
            var marker = new Run(text[..markerLength]);
            switch (kind)
            {
                case "Added": marker.Foreground = AddedForeground; break;
                case "Removed": marker.Foreground = RemovedForeground; break;
                default: marker.SetResourceReference(TextElement.ForegroundProperty, "FgDim"); break;
            }
            paragraph.Inlines.Add(marker);
        }
        var offset = markerLength + strip;
        var body = text[offset..];
        var changeBackground = kind switch
        {
            "Added" => AddedChangeBackground,
            "Removed" => RemovedChangeBackground,
            _ => null,
        };
        var bodyChanges = ShiftSpans(changes, offset, body.Length);
        if (tokens is { Length: > 0 })
        {
            paragraph.Inlines.AddRange(SyntaxRuns(
                body, ShiftTokens(tokens, offset), changes: bodyChanges, changeBackground: changeBackground));
            return paragraph;
        }
        if (bodyChanges is { Count: > 0 } && changeBackground is not null)
        {
            paragraph.Inlines.AddRange(PlainRuns(body, bodyChanges, changeBackground));
            return paragraph;
        }

        var run = new Run(body);
        run.SetResourceReference(TextElement.ForegroundProperty, "Fg");
        paragraph.Inlines.Add(run);
        return paragraph;
    }

    /// <summary>表示行の桁のトークンを、頭の <paramref name="offset"/> 文字を落とした本文の桁へ移す（落ちた所に掛かる分は切る）。</summary>
    private static SyntaxToken[] ShiftTokens(SyntaxToken[] tokens, int offset)
    {
        if (offset == 0) return tokens;
        var shifted = new List<SyntaxToken>(tokens.Length);
        foreach (var token in tokens)
        {
            var start = Math.Max(token.StartColumn - offset, 0);
            var end = token.StartColumn + token.Length - offset;
            if (end > start) shifted.Add(token with { StartColumn = start, Length = end - start });
        }
        return shifted.ToArray();
    }

    private static IReadOnlyList<TextSpan>? ShiftSpans(IReadOnlyList<TextSpan>? spans, int offset, int length)
    {
        if (spans is not { Count: > 0 } || offset == 0) return spans;
        var shifted = new List<TextSpan>(spans.Count);
        foreach (var span in spans)
        {
            var start = Math.Clamp(span.Start - offset, 0, length);
            var end = Math.Clamp(span.End - offset, start, length);
            if (end > start) shifted.Add(new TextSpan(start, end - start));
        }
        return shifted;
    }

    /// <summary>
    /// 選んだ範囲の文字（行番号の欄を除く）。行番号は本文ではないので、コピーやクリップボードとの比較に混ぜない。
    /// 段落（＝差分の 1 行）ごとに改行でつなぐ。
    /// </summary>
    internal static string SelectedText(TextSelection selection)
    {
        if (selection.IsEmpty) return "";
        var (start, end) = (selection.Start, selection.End);
        if (start.Paragraph is not { } first) return selection.Text;
        var lines = new List<string>();
        for (Block? block = first; block is not null; block = block.NextBlock)
        {
            if (block.ContentStart.CompareTo(end) >= 0) break;
            if (block is not Paragraph paragraph) continue;
            var line = new System.Text.StringBuilder();
            foreach (var inline in paragraph.Inlines)
            {
                if (inline is Run { Tag: var tag } && ReferenceEquals(tag, GutterTag)) continue;
                var from = inline.ContentStart.CompareTo(start) < 0 ? start : inline.ContentStart;
                var to = inline.ContentEnd.CompareTo(end) > 0 ? end : inline.ContentEnd;
                if (from.CompareTo(to) < 0) line.Append(new TextRange(from, to).Text);
            }
            lines.Add(line.ToString());
        }
        return string.Join(Environment.NewLine, lines);
    }

    private static Paragraph NewParagraph() => new()
    {
        Margin = new Thickness(0),
        LineHeight = LineHeight,
        LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
    };

    private static SyntaxToken[]? TokensAt(IReadOnlyList<SyntaxToken[]?> syntax, int index)
        => index < syntax.Count ? syntax[index] : null;

    internal static Brush FrozenBrush(string hex)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)!);
        brush.Freeze();
        return brush;
    }
}
