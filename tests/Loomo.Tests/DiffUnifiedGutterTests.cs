using System.Windows.Controls;
using System.Windows.Documents;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.Core.Diff;

namespace sk0ya.Loomo.Tests;

/// <summary>統合表示の行番号の欄・共通の字下げ詰め・@@ の区切り・空白だけの行内差分の扱い。</summary>
public class DiffUnifiedGutterTests
{
    private static DiffRowVm P(string kind, string text) => new(kind, text) { Prefixed = true };

    [Fact]
    public void 行番号は追加と文脈は新しいファイル_削除は元のファイルの行()
    {
        var rows = new[]
        {
            P("Gap", "@@ -10,3 +20,3 @@ void F()"),
            P("Context", " a"),
            P("Removed", "-b"),
            P("Added", "+B"),
            P("Context", " c"),
            P("Context", ""),   // パッチ末尾の改行が残す空の行
        };
        Assert.Equal(new int?[] { null, 20, 11, 21, 22, null }, DiffUnifiedGutter.LineNumbers(rows));
    }

    [Fact]
    public void 通しで読むときはファイルの見出しごとに数え直す()
    {
        var rows = new[]
        {
            new DiffRowVm("Header", "━━ a.cs　+1 −0"),
            P("Gap", "@@ -5 +5,2 @@"),
            P("Context", " x"),
            P("Added", "+y"),
            new DiffRowVm("Header", "━━ b.cs　+1 −0"),
            P("Added", "+z"),   // @@ の無い並び（全文）は 1 行目から
        };
        Assert.Equal(new int?[] { null, null, 5, 6, null, 1 }, DiffUnifiedGutter.LineNumbers(rows));
    }

    [Fact]
    public void アドホック比較の省略は両側とも進める()
    {
        var rows = new[]
        {
            new DiffRowVm("Context", "a"),
            new DiffRowVm("Gap", " … 10 行省略 …"),
            new DiffRowVm("Removed", "b"),
            new DiffRowVm("Added", "B"),
        };
        Assert.Equal(new int?[] { 1, null, 12, 12 }, DiffUnifiedGutter.LineNumbers(rows));
    }

    [Fact]
    public void ハンクに共通の字下げだけを詰め_行どうしの差は残す()
    {
        var rows = new[]
        {
            P("Gap", "@@ -1 +1 @@"),
            P("Context", "         <Grid>"),       // 行頭の 1 文字はパッチの印、本文の字下げは 8
            P("Removed", "-            <Border>"),
            P("Added", "+            <Popup>"),
            P("Context", "   "),                    // 空白だけの行は字下げを決めず、持っているぶん（2）だけ詰める
            P("Context", "         </Grid>"),
            P("Gap", "@@ -50 +50 @@"),
            P("Context", " x"),                     // 次のハンクは字下げ無し
        };
        Assert.Equal(new[] { 0, 7, 7, 7, 2, 7, 0, 0 }, DiffUnifiedGutter.CommonIndent(rows));   // 8 のうち 1 文字は残す
    }

    [Fact]
    public void タブと空白が違う字下げは共通の並びまでしか詰めない()
    {
        var rows = new[] { P("Context", " \t\t\tA"), P("Context", " \t\t  B") };
        Assert.Equal(new[] { 1, 1 }, DiffUnifiedGutter.CommonIndent(rows));   // 共通は \t\t、1 文字は残す
    }

    [Theory]
    [InlineData("@@ -1,2 +1,3 @@ void F()", "⋯ void F()")]
    [InlineData("@@ -1 +1 @@", "⋯")]
    [InlineData(" … 3 行省略 …", "… 3 行省略 …")]
    public void at_at_の行は関数名の見出しだけの区切りにする(string text, string expected)
        => Assert.Equal(expected, DiffUnifiedGutter.GapLabel(text));

    [Fact]
    public void 字下げを付け直しただけの行には行内の印を付けない()
    {
        var rows = new[]
        {
            P("Removed", "-    IsChecked=\"{Binding X}\" />"),
            P("Added", "+        IsChecked=\"{Binding X}\" />"),
        };
        var inline = DiffInlineHighlighter.ForUnified(rows, hasPatchPrefix: true);
        Assert.True(inline.Count == 0 || inline.All(spans => spans is null));
    }

    [Fact]
    public void 行内の印は両端の空白を削って中身だけに付ける()
    {
        var rows = new[]
        {
            P("Removed", "-    <StackPanel Orientation=\"Horizontal\">"),
            P("Added", "+        <StackPanel KeyboardNavigation.DirectionalNavigation=\"Cycle\">"),
        };
        var inline = DiffInlineHighlighter.ForUnified(rows, hasPatchPrefix: true);
        foreach (var (row, spans) in rows.Zip(inline))
            foreach (var span in spans!)
            {
                var marked = row.Text.Substring(span.Start, span.Length);
                Assert.False(char.IsWhiteSpace(marked[0]) || char.IsWhiteSpace(marked[^1]), $"「{marked}」");
            }
    }

    [Fact]
    public void 行番号の欄はコピーに載らず_本文は詰めた字下げのまま行ごとに改行する() => RunSta(() =>
    {
        var renderer = new DiffFlowDocumentRenderer(new Border());
        var rows = new List<DiffRowVm>
        {
            P("Gap", "@@ -1002,2 +1002,2 @@"),
            P("Removed", "-    old();"),
            P("Added", "+    new();"),
        };
        var built = renderer.BuildUnified(rows, DiffSyntaxHighlighter.None);
        built.Build.Finish();
        var box = new RichTextBox { Document = built.Document };
        box.Selection.Select(built.Document.ContentStart, built.Document.ContentEnd);

        var text = DiffFlowDocumentRenderer.SelectedText(box.Selection);

        Assert.Equal(string.Join(Environment.NewLine, "⋯", "- old();", "+ new();"), text);
        // 画面には行番号が出ている
        Assert.Contains("1002", new TextRange(built.Document.ContentStart, built.Document.ContentEnd).Text);
    });

    private static void RunSta(Action action)
    {
        Exception? exception = null;
        var thread = new Thread(() =>
        {
            try { action(); }
            catch (Exception ex) { exception = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (exception is not null)
            throw exception;
    }
}
