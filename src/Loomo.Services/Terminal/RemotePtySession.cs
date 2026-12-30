using System;
using System.Collections.Concurrent;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using sk0ya.Loomo.Core.Pty;
using Terminal.Sessions;

namespace sk0ya.Loomo.Services.Terminal;

/// <summary>
/// 常駐ホストが持つシェルへの接続（設計 §34）。端末ビューから見れば ConPtySession と同じ
/// <see cref="ITerminalSession"/> で、最初の出力がホストの組み立てた画面のスナップショットになる。
///
/// <para><b><see cref="Dispose"/> は「殺す」</b>（タブを閉じた・作り直した）。Loomo の終了ではビューは
/// セッションを Dispose しないので、プロセスが消えてパイプが切れる＝切り離しになり、シェルは残る（§34.6）。</para>
/// </summary>
public sealed class RemotePtySession : ITerminalSession
{
    /// <summary>プールを通さない読み書き（§34.16）。裏の仕事が立て込んでも、入力と出力を止めない。</summary>
    private readonly OverlappedPipeStream _pipe;
    private int _started;
    private int _disposed;
    private int _exitRaised;
    private readonly ManualResetEventSlim _readerDone = new(initialState: true);
    private Thread? _reader;

    /// <summary>
    /// 送るフレームの行列。打鍵は UI スレッドから来るが、パイプへの書き込みは専用スレッドだけがする。
    /// パイプは非同期ハンドルでホスト側に受けバッファーが無いので、同期の Write はホストが読み取るまで返らない。
    /// UI スレッドで書いていたころは1打鍵ごとにこの往復を待ち、
    /// キーを連打すると待ちが打鍵の間隔に食い込んで UI が詰まった（実測で1打鍵平均約23ms）。
    /// 書き手が1本なので、入力・リサイズ・Kill の順番はそのまま保たれる。
    /// </summary>
    private readonly BlockingCollection<(PtyProtocol.FrameType Type, byte[] Payload)> _outbox = new();
    private readonly ManualResetEventSlim _writerDone = new(initialState: false);
    private readonly Thread _writer;
    /// <summary>入力の種類と長さの記録（§34.14）。書き手のスレッドだけが触る。</summary>
    private readonly TerminalInputTrace? _inputTrace;

    /// <summary>タブを前に出した直後のスクロールの遅れの記録（§34.14）。<see cref="Start"/> の前に入れる。</summary>
    public TerminalScrollTrace? ScrollTrace { get; set; }

    internal RemotePtySession(NamedPipeClientStream pipe, bool created, int shellProcessId = 0, TerminalInputTrace? inputTrace = null)
    {
        _pipe = new OverlappedPipeStream(pipe);
        _inputTrace = inputTrace;
        Created = created;
        ShellProcessId = shellProcessId;
        _writer = new Thread(WriteLoop) { IsBackground = true, Name = "RemotePtySessionWriter" };
        _writer.Start();
    }

    /// <summary>新しく作ったシェルなら true、生きていたシェルに繋ぎ直したなら false。</summary>
    public bool Created { get; }

    /// <summary>ホストの上で動いているシェルの PID。古いホストは返さないので 0（分からない）。</summary>
    public int ShellProcessId { get; }

    public TerminalSessionCapabilities Capabilities { get; } = new(
        TerminalSessionKind.ConPty, SupportsResize: true, SupportsTerminalInput: true);

    public event EventHandler<string>? OutputReceived;
    public event EventHandler<int>? Exited;

    public void Start()
    {
        if (Interlocked.Exchange(ref _started, 1) != 0)
            return;
        // 読み取りはパイプの寿命ぶん塞がるので、スレッドプールではなく専用スレッド（§31.16）。
        _readerDone.Reset();
        _reader = new Thread(ReadLoop) { IsBackground = true, Name = "RemotePtySessionReader" };
        _reader.Start();
    }

    public void Write(string input) => Write(Encoding.UTF8.GetBytes(input));

    public void Write(byte[] input)
    {
        if (input.Length == 0)
            return;
        ScrollTrace?.Sent(input);
        Send(PtyProtocol.FrameType.Input, input);
    }

    public void Resize(short columns, short rows) =>
        Send(PtyProtocol.FrameType.Resize, PtyProtocol.EncodeResize(columns, rows));

    /// <summary>ConPTY はホストのプロセスにあるので、持ち主のウィンドウ（このタブを映している Loomo の窓）をホストへ運ぶ。
    /// これを知らない古いホストは読み捨てる（ダイアログが後ろに出るだけで、壊れはしない）。</summary>
    public void SetOwnerWindow(IntPtr ownerWindow) =>
        Send(PtyProtocol.FrameType.OwnerWindow, PtyProtocol.EncodeOwnerWindow(ownerWindow));

    /// <summary>ホストの向こうのシェルは止まって見えても読み取りは詰まらない（ホストが読み続ける）。</summary>
    public bool IsOutputStalled(TimeSpan initialOutputTimeout, TimeSpan idleOutputTimeout) => false;

    public bool TryForceUnlock(uint exitCode = 1)
    {
        Send(PtyProtocol.FrameType.Kill, []);
        return true;
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;
        Send(PtyProtocol.FrameType.Kill, [], evenIfDisposed: true);
        DrainOutbox();
        // ホストが Kill を読み終える（＝接続を閉じる）まで待つ。待たないと、すぐ後に同じタブ ID で
        // 作り直しに来た Open が、まだ殺される前のシェルを掴んでしまう（再起動ボタン）。
        if (!ReferenceEquals(Thread.CurrentThread, _reader))
            _readerDone.Wait(TimeSpan.FromSeconds(2));
        try { _pipe.Dispose(); } catch { }
    }

    /// <summary>積んだフレーム（最後の Kill / Park まで）を書き切らせる。閉じる前に呼ぶ。</summary>
    private void DrainOutbox()
    {
        _outbox.CompleteAdding();
        if (!ReferenceEquals(Thread.CurrentThread, _writer))
            _writerDone.Wait(TimeSpan.FromSeconds(2));
    }

    /// <summary>
    /// タブを閉じたが、<paramref name="keepFor"/> のあいだ殺さずにホストへ預ける（§24.41）。この接続は閉じるので、
    /// 以後の <see cref="Dispose"/> は何もしない（殺さない）。開き直すときは同じ ID で新しく繋ぐ。
    /// </summary>
    public void Park(TimeSpan keepFor)
    {
        var seconds = (int)Math.Clamp(keepFor.TotalSeconds, 1, 3600);
        var payload = new byte[4];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(payload, seconds);
        // 先に破棄済みにしてから送る。送った後にすると、ホストが Park を読んで接続を閉じたのを読み取り側が先に
        // 見て、預けただけのシェルを「終わった（-1）」と知らせてしまう（全テストを並べて流すとときどき落ちた）。
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;
        Send(PtyProtocol.FrameType.Park, payload, evenIfDisposed: true);
        DrainOutbox();
        // ホストが Park を読み終える（＝接続を閉じる）まで待つ。待たずに捨てると、Park が届く前に切れて
        // ただの切り離し（期限なし）になりうる。
        if (!ReferenceEquals(Thread.CurrentThread, _reader))
            _readerDone.Wait(TimeSpan.FromSeconds(2));
        try { _pipe.Dispose(); } catch { }
    }

    /// <summary>殺さずに接続だけ捨てる——Loomo のプロセスが消えたときと同じ（テスト用）。</summary>
    internal void Abandon()
    {
        Interlocked.Exchange(ref _disposed, 1);
        _outbox.CompleteAdding();
        try { _pipe.Dispose(); } catch { }
    }

    public ValueTask DisposeAsync()
    {
        Dispose();
        return ValueTask.CompletedTask;
    }

    private void Send(PtyProtocol.FrameType type, byte[] payload, bool evenIfDisposed = false)
    {
        if (!evenIfDisposed && Volatile.Read(ref _disposed) != 0)
            return;
        try
        {
            _outbox.Add((type, payload));
        }
        catch (InvalidOperationException)
        {
            // もう閉じた（Kill / Park を送り終えた・接続が切れた）。
        }
    }

    private void WriteLoop()
    {
        try
        {
            bool broken = false;
            foreach (var (type, payload) in _outbox.GetConsumingEnumerable())
            {
                if (broken)
                    continue;
                if (type == PtyProtocol.FrameType.Input)
                    _inputTrace?.Feed(payload, DateTime.UtcNow);
                try
                {
                    PtyProtocol.WriteFrame(_pipe, type, payload);
                }
                catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException)
                {
                    // ホストが落ちた。読み取り側が終了として伝える。残りは読み捨てる。
                    broken = true;
                }
            }
        }
        finally
        {
            _writerDone.Set();
        }
    }

    private void ReadLoop()
    {
        int exitCode = -1;
        try
        {
            while (PtyProtocol.ReadFrame(_pipe) is { } frame)
            {
                if (frame.Type == PtyProtocol.FrameType.Output)
                {
                    var text = PtyProtocol.DecodeText(frame.Payload);
                    OutputReceived?.Invoke(this, text);
                    ScrollTrace?.Output(text.Length);   // 端末が描画を予約した後（描き終わりを測るため）
                }
                else if (frame.Type == PtyProtocol.FrameType.Exited)
                {
                    exitCode = PtyProtocol.DecodeExitCode(frame.Payload);
                    break;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidDataException)
        {
        }
        finally
        {
            // 終了を知らせる前に：受け手が UI スレッドへ同期で回すと、Dispose で待っている UI スレッドと詰む。
            _readerDone.Set();
            // 接続が切れた後に積むものは届かない。書き手のスレッドも終わらせる。
            _outbox.CompleteAdding();
        }

        RaiseExited(exitCode);
    }

    private void RaiseExited(int exitCode)
    {
        if (Volatile.Read(ref _disposed) != 0 || Interlocked.Exchange(ref _exitRaised, 1) != 0)
            return;
        Exited?.Invoke(this, exitCode);
    }
}
