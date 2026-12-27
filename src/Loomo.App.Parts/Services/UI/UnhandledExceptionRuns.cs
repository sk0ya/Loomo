using System.Text;

namespace sk0ya.Loomo.App.Services;

/// <summary>
/// 同じ例外の連発をひとまとまりとして数える。描画・レイアウトで投げ続けると 1 秒に数十件になり、全文を毎回書くと crash.log が
/// 埋まって肝心の 1 件目が読めなくなる（2026-12-27）。全文は最初の 1 件だけ、続きは節目の回数と終わりの合計だけを書き、
/// ダイアログもまとまりにつき 1 回にする。間が <paramref name="gap"/> 空いたら別の出来事として、また全文とダイアログを出す
/// （押すたびに失敗するボタンを、2 回目から黙らせない）。例外はどのスレッドからも来る。
/// </summary>
public sealed class UnhandledExceptionRuns(TimeSpan gap)
{
    private sealed class Run
    {
        public required string Name { get; init; }
        public required DateTime First { get; init; }
        public DateTime Last { get; set; }
        public int Count { get; set; }
        public bool DialogShown { get; set; }
    }

    private readonly Dictionary<string, Run> _runs = new(StringComparer.Ordinal);
    private readonly object _gate = new();

    /// <summary>1 件を数え、crash.log へ書く文を返す（書かない回は空文字）。</summary>
    public string Record(Exception exception, string source, DateTime now)
    {
        lock (_gate)
        {
            var text = new StringBuilder();
            foreach (var (oldKey, old) in _runs.Where(r => now - r.Value.Last > gap).ToList())
            {
                text.Append(Total(old));
                _runs.Remove(oldKey);
            }

            var key = Key(exception);
            if (!_runs.TryGetValue(key, out var run))
            {
                _runs[key] = new Run { Name = Name(exception), First = now, Last = now, Count = 1 };
                return text.Append(UnhandledExceptionReport.LogEntry(exception, source, now)).ToString();
            }

            run.Count++;
            run.Last = now;
            // 途中で落とされても規模が残るよう、10・100・1000… 回目に 1 行だけ書く。
            if (IsPowerOfTen(run.Count))
                text.Append(Line(now, $"同じ例外が続いています（{run.Count} 回目）：{run.Name}"));
            return text.ToString();
        }
    }

    /// <summary>このまとまりのダイアログをまだ出していないか。</summary>
    public bool NeedsDialog(Exception exception)
    {
        lock (_gate)
            return !_runs.TryGetValue(Key(exception), out var run) || !run.DialogShown;
    }

    /// <summary>ダイアログを出した。</summary>
    public void MarkDialogShown(Exception exception)
    {
        lock (_gate)
            if (_runs.TryGetValue(Key(exception), out var run))
                run.DialogShown = true;
    }

    /// <summary>終わるときに、数えかけのまとまりの合計を返す。</summary>
    public string Flush()
    {
        lock (_gate)
        {
            var text = string.Concat(_runs.Values.Select(Total));
            _runs.Clear();
            return text;
        }
    }

    private static string Total(Run run)
        => run.Count == 1 ? "" : Line(run.Last, $"同じ例外は {run.First:HH:mm:ss} から計 {run.Count} 回で止まりました：{run.Name}");

    private static string Line(DateTime at, string text)
        => $"[{at:yyyy-MM-dd HH:mm:ss}] {text}{Environment.NewLine}{Environment.NewLine}";

    private static string Name(Exception exception)
    {
        var root = UnhandledExceptionReport.Innermost(exception);
        return $"{root.GetType().Name}: {root.Message}";
    }

    /// <summary>同じ例外か：種類・メッセージ・投げた所（スタックの上 3 行）。フォントのファイルが消えたときは、
    /// 描く文字によって投げる所が変わるので 1 つにまとめる。</summary>
    private static string Key(Exception exception)
    {
        if (UnhandledExceptionReport.IsFontFileMissing(exception))
            return "font";
        var root = UnhandledExceptionReport.Innermost(exception);
        var frames = (root.StackTrace ?? "").Split('\n', 4).Take(3);
        return $"{root.GetType().FullName}\n{root.Message}\n{string.Join('\n', frames)}";
    }

    private static bool IsPowerOfTen(int count)
    {
        while (count >= 10 && count % 10 == 0) count /= 10;
        return count == 1;
    }
}
