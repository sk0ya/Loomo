using System;
using System.Buffers;
using System.IO;
using System.Text;
using System.Text.Unicode;

namespace sk0ya.Loomo.Core.Files;

/// <summary>
/// UTF-8 のファイルを1行ずつ、<b>文字列にせずバイト列のまま</b>読む。Claude Code の会話の記録（jsonl）は数十 MB になり、
/// 画像の載った1行だけで数 MB ある。全文や行を配列・文字列に取ると、そのたびに LOH が数十 MB 膨らみ、次の gen2 の GC まで
/// 戻らない（§31.21）。ここではいちばん長い行のぶんのバッファ1つを使い回す。
/// <para>渡す行は<b>次の <see cref="TryRead"/> か <see cref="Dispose"/> まで</b>しか読めない。</para>
/// </summary>
public sealed class Utf8LineReader : IDisposable
{
    private const int InitialSize = 64 * 1024;
    private readonly Stream _stream;
    private byte[] _buffer = ArrayPool<byte>.Shared.Rent(InitialSize);
    private int _start;
    private int _end;
    private bool _atFileStart;
    private bool _disposed;

    /// <param name="stream">読み始める位置に置いたストリーム。閉じるのは呼び手。先頭からなら BOM を飛ばす。</param>
    public Utf8LineReader(Stream stream)
    {
        _stream = stream;
        _atFileStart = stream.Position == 0;
    }

    /// <summary>改行で終わった行として渡し終えたバイト数（改行と BOM を含む）。書きかけの最後の行は入らない。</summary>
    public long Consumed { get; private set; }

    /// <summary>次の行（改行は含まない。<c>\r\n</c> も1つの区切り）。</summary>
    /// <param name="includeUnterminated">改行で終わっていない最後の行も渡すか。</param>
    public bool TryRead(out ReadOnlyMemory<byte> line, bool includeUnterminated = false)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var scanned = 0;
        while (true)
        {
            var at = _buffer.AsSpan(_start + scanned, _end - _start - scanned).IndexOf((byte)'\n');
            if (at >= 0)
            {
                var length = scanned + at;
                line = Take(length);
                _start += length + 1;
                Consumed += length + 1;
                return true;
            }
            scanned = _end - _start;
            if (Fill())
                continue;
            line = includeUnterminated ? Take(scanned) : default;
            if (includeUnterminated)
                _start = _end;
            return includeUnterminated && scanned > 0;
        }
    }

    private ReadOnlyMemory<byte> Take(int length)
    {
        var line = _buffer.AsMemory(_start, length);
        if (_atFileStart)
        {
            _atFileStart = false;
            if (line.Span.StartsWith("\uFEFF"u8))
                line = line[3..];
        }
        if (line.Length > 0 && line.Span[^1] == (byte)'\r')
            line = line[..^1];
        // 壊れた UTF-8 は、文字列に読んだときと同じく置き換えの文字にする（JsonElement.GetString は壊れた列で例外になる）。
        return Utf8.IsValid(line.Span) ? line : Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(line.Span));
    }

    private bool Fill()
    {
        if (_start > 0)
        {
            _buffer.AsSpan(_start, _end - _start).CopyTo(_buffer);
            _end -= _start;
            _start = 0;
        }
        if (_end == _buffer.Length)
        {
            var larger = ArrayPool<byte>.Shared.Rent(checked(_buffer.Length * 2));
            _buffer.AsSpan(0, _end).CopyTo(larger);
            ArrayPool<byte>.Shared.Return(_buffer);
            _buffer = larger;
        }
        var read = _stream.Read(_buffer, _end, _buffer.Length - _end);
        _end += read;
        return read > 0;
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        ArrayPool<byte>.Shared.Return(_buffer);
        _buffer = [];
    }
}
