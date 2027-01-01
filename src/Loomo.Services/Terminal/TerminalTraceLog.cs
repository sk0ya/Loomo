using System;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using sk0ya.Loomo.Core.Settings;

namespace sk0ya.Loomo.Services.Terminal;

/// <summary>
/// 再現しない端末の不具合（タブ名の入れ替わり・Alt+V で変な文字が入る）が次に起きたとき、原因を絞るための小さな記録（設計 §34.14）。
/// 普段使いの版で最初から動く。残すのは時刻・タブの ID・種類・長さだけで、<b>打った文字・送ったバイト・タブの名前は残さない</b>。
/// 書き込みは呼び出し元を待たせない（順番は保つ）。<see cref="MaxBytes"/> を超えたら 1 世代だけ <c>.old</c> へ回す。
/// </summary>
public sealed class TerminalTraceLog
{
    internal const long MaxBytes = 1024 * 1024;

    private readonly string _path;
    private readonly object _gate = new();
    private Task _tail = Task.CompletedTask;

    public TerminalTraceLog(string path) => _path = path;

    /// <summary>この Loomo の記録先。起動時に <see cref="Start"/> で入る。null（テスト）なら何も残さない。</summary>
    public static TerminalTraceLog? Current { get; private set; }

    public static void Start() => Start("terminal-trace.jsonl");

    /// <summary>箱の記録先。部屋と同じファイルへ書くと、同時に書いたときに行が落ちるので分ける。</summary>
    public static void StartBox() => Start("box-trace.jsonl");

    private static void Start(string file) => Current = new TerminalTraceLog(Path.Combine(LoomoDataPaths.Roaming, file));

    /// <summary>端末へ送ったひとかたまり。<paramref name="length"/> はバイト数。</summary>
    internal void Input(DateTime timeUtc, Guid tab, string kind, int length)
        => Append(JsonSerializer.Serialize(new { t = timeUtc, tab, kind, n = length }));

    /// <summary>タブの名前まわりの出来事。<paramref name="name"/> は人や Claude が付けた名前、<paramref name="title"/> は見出し（長さだけ残す）。</summary>
    public void Tab(Guid tab, string kind, string? name = null, string? title = null)
        => Append(JsonSerializer.Serialize(new { t = DateTime.UtcNow, tab, kind, name = name?.Length ?? 0, title = title?.Length ?? 0 }));

    /// <summary>タブを前に出した直後のスクロールの遅れ（<see cref="TerminalScrollTrace"/>）。長さは ms。測っていない所は書かない。</summary>
    internal void Scroll(Guid tab, string kind, long shown, long? late = null, long? reply = null, long? sinceLast = null, int? wheels = null, long? draw = null, long? pool = null)
        => Append(JsonSerializer.Serialize(new { t = DateTime.UtcNow, tab, kind, shown, late, reply, sinceLast, wheels, draw, pool }, SkipNull));

    private static readonly JsonSerializerOptions SkipNull = new()
    {
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
    };

    /// <summary>UI スレッドの停止。<paramref name="ms"/> は長さ、<paramref name="work"/> は走っていた処理のメソッド名、<paramref name="note"/> は
    /// 直前の節目とそこからの ms、<paramref name="overshoot"/> は見張り役のスレッド自身の遅れ（大きければ PC 全体が止まっていた）。
    /// <paramref name="msg"/>／<paramref name="sent"/> は最後に列から取り出した／直に送られてきた窓メッセージの種類の番号と、止まりに気づいた時点での経過 ms。</summary>
    public void UiStall(long ms, string work, string note, long noteAgo, long overshoot, int gen2,
        int msg = 0, long msgAgo = 0, int sent = 0, long sentAgo = 0)
        => Append(JsonSerializer.Serialize(new { t = DateTime.UtcNow, kind = "ui-stall", ms, work, note, noteAgo, overshoot, gen2, msg, msgAgo, sent, sentAgo }));

    /// <summary>箱と部屋の窓の重なり（§21.6.1）。<paramref name="front"/> は前面の窓の種類、<paramref name="holds"/> は箱が前面を渡さずにいるか。</summary>
    public void Box(string kind, string front, bool raised, bool giving, bool holds, bool boxTop, bool roomTop, long ms, int tries)
        => Append(JsonSerializer.Serialize(new { t = DateTime.UtcNow, kind, front, raised, giving, holds, boxTop, roomTop, ms, tries }));

    /// <summary>映す部屋の入れ替え（§21.6.1）。長さは ms：<paramref name="held"/> は前の部屋を残した長さ、<paramref name="ms"/> は新しい部屋が
    /// 描き終えたと返すまで。<paramref name="shown"/>・<paramref name="painted"/> は部屋が頼みを受けてから窓が出るまで・描き終えるまで
    /// （<paramref name="ms"/> との差が、部屋の手が空くのを待った長さ。返事が無ければ書かない）。</summary>
    public void RoomSwap(long held, long ms, long? shown, long? painted)
        => Append(JsonSerializer.Serialize(new { t = DateTime.UtcNow, kind = "room-swap", held, ms, shown, painted }, SkipNull));

    /// <summary>積んだぶんを書き終えるまで待つ（テスト用）。</summary>
    internal void Flush()
    {
        Task tail;
        lock (_gate) tail = _tail;
        tail.Wait();
    }

    private void Append(string line)
    {
        lock (_gate)
            _tail = _tail.ContinueWith(_ => Write(line), CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
    }

    private void Write(string line)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            if (new FileInfo(_path) is { Exists: true, Length: > MaxBytes })
                File.Move(_path, _path + ".old", overwrite: true);
            File.AppendAllText(_path, line + "\n");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 記録のために端末を止めない（ほかの Loomo が同時に書いている等）。
        }
    }
}
