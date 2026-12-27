using System.IO;
using sk0ya.Loomo.App.Services;

namespace sk0ya.Loomo.Tests;

/// <summary>未処理例外を落とさずに見せる文面（App の未処理例外の受け口）と、ダイアログを積み重ねない抑え。</summary>
public sealed class UnhandledExceptionReportTests
{
    [Fact]
    public void 本文は種類とメッセージ_Loomoのコードの行_全文の場所を出す()
    {
        var exception = Thrown(() => throw new ArgumentException("The path is empty."));

        var text = UnhandledExceptionReport.DialogText(exception, "Dispatcher（UI スレッド）", @"C:\data\crash.log", continuing: true);

        Assert.Contains("Loomo はこのまま動き続けます", text);
        Assert.Contains("System.ArgumentException: The path is empty.", text);
        Assert.Contains("起きた場所：", text);
        Assert.Contains("sk0ya.Loomo.Tests.UnhandledExceptionReportTests", text);
        Assert.Contains("出どころ：Dispatcher（UI スレッド）", text);
        Assert.Contains(@"全文：C:\data\crash.log", text);
    }

    [Fact]
    public void 終了するときはそう言う()
    {
        var text = UnhandledExceptionReport.DialogText(new InvalidOperationException("x"), "AppDomain", "log", continuing: false);
        Assert.Contains("Loomo を終了します", text);
        Assert.DoesNotContain("起きた場所：", text);   // スタックの無い例外は場所を出さない
    }

    [Fact]
    public void 包みの例外は中身を見せる()
    {
        var inner = Thrown(() => throw new NotSupportedException("中身"));
        var aggregate = new AggregateException(new System.Reflection.TargetInvocationException(inner));

        Assert.Equal("裏の処理で例外が起きました（crash.log に記録）：NotSupportedException: 中身", UnhandledExceptionReport.ToastText(aggregate));
    }

    [Fact]
    public void 記録の1件は時刻と出どころと全文()
    {
        var exception = Thrown(() => throw new InvalidOperationException("壊れた"));
        var entry = UnhandledExceptionReport.LogEntry(exception, "未観測 Task", new DateTime(2026, 12, 7, 9, 5, 3));

        Assert.StartsWith("[2026-12-07 09:05:03] 未処理例外（未観測 Task）", entry);
        Assert.Contains("System.InvalidOperationException: 壊れた", entry);
        Assert.Contains(" at ", entry);
    }

    [Fact]
    public void 出している間と閉じた直後は次を出さない()
    {
        var throttle = new UnhandledExceptionThrottle(TimeSpan.FromMilliseconds(200));

        Assert.True(throttle.TryBegin());
        Assert.False(throttle.TryBegin());   // 出している間
        throttle.Closed();
        Assert.False(throttle.TryBegin());   // 閉じた直後（同じ所で投げ続けている）
        Thread.Sleep(250);
        Assert.True(throttle.TryBegin());
    }

    [Fact]
    public void 同じ例外の連発は全文を1回だけ書き_節目と合計を残す()
    {
        var runs = new UnhandledExceptionRuns(TimeSpan.FromSeconds(30));
        var start = new DateTime(2026, 12, 27, 10, 42, 26);
        var exception = Thrown(() => throw new InvalidOperationException("壊れた"));

        Assert.Contains("未処理例外", runs.Record(exception, "UI", start));
        var written = Enumerable.Range(1, 119).Select(i => runs.Record(exception, "UI", start.AddMilliseconds(i * 20)))
            .Where(t => t.Length > 0).ToList();
        Assert.Equal(2, written.Count);
        Assert.Contains("10 回目", written[0]);
        Assert.Contains("100 回目", written[1]);

        // 途切れたあとの次は、前の合計を書いてから全文を書き直す。
        var next = runs.Record(exception, "UI", start.AddMinutes(5));
        Assert.Contains("計 120 回", next);
        Assert.Contains("未処理例外", next);
        Assert.Equal("", runs.Flush());
    }

    [Fact]
    public void ダイアログは連発につき1回_別の例外と途切れたあとは出す()
    {
        var runs = new UnhandledExceptionRuns(TimeSpan.FromSeconds(30));
        var start = new DateTime(2026, 12, 27, 10, 42, 26);
        var first = Thrown(() => throw new InvalidOperationException("壊れた"));
        var other = Thrown(() => throw new NotSupportedException("別"));

        runs.Record(first, "UI", start);
        Assert.True(runs.NeedsDialog(first));
        runs.MarkDialogShown(first);
        runs.Record(first, "UI", start.AddSeconds(20));
        Assert.False(runs.NeedsDialog(first));
        runs.Record(other, "UI", start.AddSeconds(21));
        Assert.True(runs.NeedsDialog(other));
        runs.Record(first, "UI", start.AddMinutes(2));
        Assert.True(runs.NeedsDialog(first));
    }

    [Fact]
    public void フォントのファイルが消えたときは開き直すよう案内し_投げた所が違っても1つに数える()
    {
        var measure = new FontException("   at MS.Internal.Text.TextInterface.Native.Util.ConvertHresultToException(Int32 hr)\n   at A()");
        var typeface = new NullReferenceException("x",
            new FontException("   at MS.Internal.Text.TextInterface.Native.Util.ConvertHresultToException(Int32 hr)\n   at B()"));

        Assert.Contains("Loomo を開き直すと直ります", UnhandledExceptionReport.DialogText(measure, "UI", "log", continuing: true));
        Assert.DoesNotContain("開き直す", UnhandledExceptionReport.DialogText(new FileNotFoundException("別のファイル"), "UI", "log", continuing: true));

        var runs = new UnhandledExceptionRuns(TimeSpan.FromSeconds(30));
        Assert.NotEqual("", runs.Record(measure, "UI", DateTime.Now));
        Assert.Equal("", runs.Record(typeface, "UI", DateTime.Now));
    }

    private sealed class FontException(string stack) : FileNotFoundException
    {
        public override string StackTrace => stack;
    }

    private static Exception Thrown(Action action)
    {
        try { action(); }
        catch (Exception ex) { return ex; }
        throw new InvalidOperationException("投げなかった");
    }
}
