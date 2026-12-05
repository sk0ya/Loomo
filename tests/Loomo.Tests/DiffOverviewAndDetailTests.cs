using System;
using System.Linq;
using System.Threading;
using System.Windows.Controls;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.App.Views;
using sk0ya.Loomo.Core.Diff;

namespace sk0ya.Loomo.Tests;

/// <summary>
/// 左右並びの差分の「見取り図の帯」（<see cref="DiffOverviewStrip"/>）と「行の詳細」（<see cref="DiffLineDetailPresenter"/>）。
/// </summary>
public class DiffOverviewAndDetailTests
{
    [Fact]
    public void 帯は同じ見え方が続く行をまとめ変わっていない行は描かない()
    {
        var cells = new[]
        {
            DiffOverviewCell.None, DiffOverviewCell.Added, DiffOverviewCell.Added,
            DiffOverviewCell.None, DiffOverviewCell.Modified, DiffOverviewCell.Missing,
        };

        var runs = DiffOverviewStrip.Runs(cells);

        Assert.Equal(
            new[] { (1, 2, DiffOverviewCell.Added), (4, 1, DiffOverviewCell.Modified), (5, 1, DiffOverviewCell.Missing) },
            runs);
    }

    [Fact]
    public void 帯の位置は全体の行数の割合で1行の変更でも最小の高さを持つ()
    {
        var (top, height) = DiffOverviewStrip.Span(start: 500, count: 1, total: 1000, height: 400);
        Assert.Equal(200, top, 3);
        Assert.True(height >= 2);

        // 末尾の1行は帯の外へはみ出さない
        var (lastTop, lastHeight) = DiffOverviewStrip.Span(start: 999, count: 1, total: 1000, height: 400);
        Assert.True(lastTop + lastHeight <= 400 + 1e-9);
    }

    [Fact]
    public void 行の詳細は変わった範囲だけを分けて空白を見える記号にする()
    {
        RunSta(() =>
        {
            var runs = DiffLineDetailPresenter.Split("    return x;", [new TextSpan(0, 4)]);

            Assert.Equal(new[] { "····", "return x;" }, runs.Select(r => r.Text));
            Assert.NotNull(runs[0].Background);
            Assert.Null(runs[1].Background);
        });
    }

    [Fact]
    public void 行の詳細は書き換えを左右に出し片側に無い行はそう書く()
    {
        RunSta(() =>
        {
            var (leftNumber, leftText, rightNumber, rightText) = (new TextBlock(), new TextBlock(), new TextBlock(), new TextBlock());
            var detail = new DiffLineDetailPresenter(leftNumber, leftText, rightNumber, rightText);

            detail.Show(new DiffSideRowVm("Removed", "var total = Sum(items);", "Added", "var total = Sum(items, tax);", "12", "14"));
            Assert.Equal("12", leftNumber.Text);
            Assert.Equal("14", rightNumber.Text);
            Assert.Equal("var total = Sum(items);", Text(leftText));
            Assert.Contains("tax", Text(rightText));
            Assert.True(rightText.Inlines.Count > 1);   // 変わった範囲で割れている

            detail.Show(new DiffSideRowVm("Empty", "", "Added", "added line", "", "15"));
            Assert.Equal("", leftNumber.Text);
            Assert.Contains("無い", Text(leftText));
            Assert.Equal("added line", Text(rightText));

            detail.Show(null);
            Assert.Equal("", Text(leftText));
            Assert.Equal("", Text(rightText));
        });

        static string Text(TextBlock block)
            => string.Concat(block.Inlines.OfType<System.Windows.Documents.Run>().Select(r => r.Text)).Replace('·', ' ');
    }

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
