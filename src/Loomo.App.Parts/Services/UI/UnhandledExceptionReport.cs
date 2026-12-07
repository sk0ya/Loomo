using System.Diagnostics;
using System.Text;

namespace sk0ya.Loomo.App.Services;

/// <summary>
/// 未処理例外を人に見せる文面（App の未処理例外の受け口が使う）。落とさずに続けるときも、何が起きたかを
/// その場で読めるようにする：例外の種類・メッセージ・Loomo のコードのどこで起きたか（数行）・全文の置き場所。
/// </summary>
public static class UnhandledExceptionReport
{
    /// <summary>ダイアログに載せる「どこで」の行数。全文は crash.log にある。</summary>
    private const int FrameLines = 6;

    /// <summary>crash.log に追記する 1 件（時刻・出どころ・例外の全文）。</summary>
    public static string LogEntry(Exception exception, string source, DateTime now)
        => $"[{now:yyyy-MM-dd HH:mm:ss}] 未処理例外（{source}）{Environment.NewLine}{exception}{Environment.NewLine}{Environment.NewLine}";

    /// <summary>ダイアログの本文。<paramref name="continuing"/> は Loomo がこのまま動き続けるか（UI スレッドの例外）。</summary>
    public static string DialogText(Exception exception, string source, string logPath, bool continuing)
    {
        var root = Innermost(exception);
        var text = new StringBuilder();
        text.AppendLine(continuing
            ? "処理の途中で例外が起きました。Loomo はこのまま動き続けますが、いまの操作は途中で止まっています。"
            : "処理の途中で例外が起きました。Loomo を終了します。");
        text.AppendLine();
        text.AppendLine($"{root.GetType().FullName}: {root.Message}");
        var frames = LoomoFrames(root).ToList();
        if (frames.Count > 0)
        {
            text.AppendLine();
            text.AppendLine("起きた場所：");
            foreach (var frame in frames)
                text.AppendLine("  " + frame);
        }
        text.AppendLine();
        text.AppendLine($"出どころ：{source}");
        text.Append($"全文：{logPath}");
        return text.ToString();
    }

    /// <summary>トースト 1 行（裏の処理の例外：落ちないので、知らせるだけ）。</summary>
    public static string ToastText(Exception exception)
    {
        var root = Innermost(exception);
        return $"裏の処理で例外が起きました（crash.log に記録）：{root.GetType().Name}: {root.Message}";
    }

    /// <summary>まとめ・包みの例外（AggregateException・TargetInvocationException）は中身を見せる。</summary>
    internal static Exception Innermost(Exception exception)
    {
        var current = exception;
        while (true)
        {
            if (current is AggregateException { InnerExceptions.Count: 1 } aggregate)
                current = aggregate.InnerExceptions[0];
            else if (current is System.Reflection.TargetInvocationException { InnerException: { } inner })
                current = inner;
            else
                return current;
        }
    }

    /// <summary>スタックのうち Loomo のコード（sk0ya.*）の行を上から数行。無ければスタックの先頭の数行。</summary>
    internal static IEnumerable<string> LoomoFrames(Exception exception)
    {
        var lines = (exception.StackTrace ?? "")
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(line => line.StartsWith("at ", StringComparison.Ordinal))
            .Select(line => line[3..])
            .ToList();
        var ours = lines.Where(line => line.StartsWith("sk0ya.", StringComparison.Ordinal)).ToList();
        return (ours.Count > 0 ? ours : lines).Take(FrameLines);
    }
}

/// <summary>
/// 続けて同じ所で落ちるとき（描画・レイアウトのたびに投げる等）、ダイアログを積み重ねない。出している間と、
/// 閉じてすぐの間は出さずに記録だけにする。
/// </summary>
public sealed class UnhandledExceptionThrottle(TimeSpan quietAfterClose)
{
    private bool _showing;
    private long _closedAt = long.MinValue;

    /// <summary>いまダイアログを出してよいか。よければ「出している」にする（<see cref="Closed"/> で戻す）。</summary>
    public bool TryBegin()
    {
        if (_showing) return false;
        if (_closedAt != long.MinValue && Stopwatch.GetElapsedTime(_closedAt) < quietAfterClose) return false;
        _showing = true;
        return true;
    }

    public void Closed()
    {
        _showing = false;
        _closedAt = Stopwatch.GetTimestamp();
    }
}
