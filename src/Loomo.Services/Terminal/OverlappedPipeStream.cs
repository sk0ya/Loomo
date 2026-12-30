using System;
using System.ComponentModel;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Threading;

namespace sk0ya.Loomo.Services.Terminal;

/// <summary>
/// 非同期ハンドルの名前付きパイプを、<b>スレッドプールを通さずに</b>同期で読み書きする（設計 §34.16）。
/// <para>.NET の <see cref="PipeStream"/> は、非同期ハンドルへの同期の Read / Write でも完了をプールのスレッドで受け取る。
/// 専用スレッドで読んでいても、裏の仕事がプールを塞ぐと、届いている出力も送った入力も数秒止まる（実測で往復 0.1ms → 2 秒）。
/// 同期ハンドルにすると読み待ちが書きを塞ぐ（両端で固まる）ので、非同期ハンドルのまま、完了をイベントで直に待つ。</para>
/// <para>読みと書きは同時に呼べる。読みどうし・書きどうしは順番に並ぶ。</para>
/// </summary>
internal sealed unsafe class OverlappedPipeStream(PipeStream pipe) : Stream
{
    private const int ErrorBrokenPipe = 109;
    private const int ErrorNoData = 232;
    private const int ErrorPipeNotConnected = 233;
    private const int ErrorOperationAborted = 995;
    private const int ErrorIoPending = 997;

    private readonly SafeHandle _handle = pipe.SafePipeHandle;
    private readonly object _readGate = new();
    private readonly object _writeGate = new();
    private int _disposed;

    public override bool CanRead => true;
    public override bool CanWrite => true;
    public override bool CanSeek => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override void Flush() { }   // 書き込みは相手が受け取るまで返らないので、溜めているものは無い
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();

    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));
    public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));

    /// <summary>相手が閉じていたら 0。</summary>
    public override int Read(Span<byte> buffer)
    {
        if (buffer.IsEmpty) return 0;
        lock (_readGate)
            fixed (byte* p = buffer)
                return Transfer(p, buffer.Length, write: false);
    }

    public override void Write(ReadOnlySpan<byte> buffer)
    {
        lock (_writeGate)
            fixed (byte* p = buffer)
                for (var done = 0; done < buffer.Length;)
                    done += Transfer(p + done, buffer.Length - done, write: true);
    }

    private int Transfer(byte* data, int length, bool write)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        var held = false;
        try
        {
            _handle.DangerousAddRef(ref held);   // 終わるまでハンドルを閉じさせない（番号の使い回しを防ぐ）
            var handle = _handle.DangerousGetHandle();
            using var completed = new ManualResetEvent(false);
            // イベントの最下位ビットを立てると、完了がプールの完了ポートへは届かない（GetQueuedCompletionStatus の仕様）。
            var overlapped = new NativeOverlapped { EventHandle = completed.SafeWaitHandle.DangerousGetHandle() | 1 };
            var ok = write ? WriteFile(handle, data, length, null, &overlapped) : ReadFile(handle, data, length, null, &overlapped);
            var error = ok ? 0 : Marshal.GetLastPInvokeError();
            if (!ok && error == ErrorIoPending)
            {
                // Dispose の取り消しが、この呼び出しを積む前に済んでいたかもしれない。
                Interlocked.MemoryBarrier();
                if (Volatile.Read(ref _disposed) != 0) CancelIoEx(handle, &overlapped);
                completed.WaitOne();
                error = 0;
            }
            var transferred = 0;
            if (error == 0 && !GetOverlappedResult(handle, &overlapped, &transferred, false))
                error = Marshal.GetLastPInvokeError();
            return error switch
            {
                0 => transferred,
                ErrorBrokenPipe or ErrorPipeNotConnected or ErrorNoData when !write => 0,
                ErrorOperationAborted when Volatile.Read(ref _disposed) != 0 => throw new ObjectDisposedException(nameof(OverlappedPipeStream)),
                _ => throw new IOException("端末の常駐ホストとのやり取りに失敗しました。", new Win32Exception(error)),
            };
        }
        finally
        {
            if (held) _handle.DangerousRelease();
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0 && disposing)
        {
            // 待っている読み書きを起こす。起こさないとハンドルが閉じず、ホストから見て繋がったままになる。
            var held = false;
            try
            {
                _handle.DangerousAddRef(ref held);
                CancelIoEx(_handle.DangerousGetHandle(), null);
            }
            catch (ObjectDisposedException)
            {
            }
            finally
            {
                if (held) _handle.DangerousRelease();
            }
            pipe.Dispose();
        }
        base.Dispose(disposing);
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ReadFile(nint file, byte* buffer, int length, int* read, NativeOverlapped* overlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool WriteFile(nint file, byte* buffer, int length, int* written, NativeOverlapped* overlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetOverlappedResult(nint file, NativeOverlapped* overlapped, int* transferred, [MarshalAs(UnmanagedType.Bool)] bool wait);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CancelIoEx(nint file, NativeOverlapped* overlapped);
}
