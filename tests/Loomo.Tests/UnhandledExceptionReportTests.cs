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

    private static Exception Thrown(Action action)
    {
        try { action(); }
        catch (Exception ex) { return ex; }
        throw new InvalidOperationException("投げなかった");
    }
}
