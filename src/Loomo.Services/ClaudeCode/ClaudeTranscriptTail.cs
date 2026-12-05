using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;

namespace sk0ya.Loomo.Services.ClaudeCode;

/// <summary>
/// Claude Code の会話の記録（jsonl）を、ターンのあいだだけ見張る（ターンの途中の札・§15.4）。始めた時点の末尾から先に
/// 足された行だけを読み、Claude がファイルを変えた行（<see cref="ClaudeWorkLineScanner"/>）が来たら <see cref="Changed"/> を起こす。
/// <para>フックを足さずに済むよう、記録の場所は SessionStart・UserPromptSubmit で既に知っているものを使う。ファイルの監視
/// （FileSystemWatcher）は追記を開いたまま書く相手だと知らせが遅れ・まとめられることがあるので、短い間隔で大きさを見る。
/// 見るのはターンのあいだだけ（Stop で止める）で、読むのは足された分だけ。</para>
/// <para><see cref="Changed"/> はスレッドプールから起きる。受け手が UI へ渡す。</para>
/// </summary>
public sealed class ClaudeTranscriptTail : IDisposable
{
    public static readonly TimeSpan DefaultInterval = TimeSpan.FromMilliseconds(500);

    private readonly string _path;
    private readonly ClaudeWorkLineScanner _scanner = new();
    private readonly List<byte> _partial = new();
    private readonly Timer _timer;
    private readonly object _gate = new();
    private long _offset;
    private bool _disposed;

    /// <summary>Claude がファイルを変えた（同じ読み取りで何行あっても 1 回）。</summary>
    public event Action? Changed;

    public ClaudeTranscriptTail(string path, TimeSpan? interval = null)
    {
        _path = path;
        _offset = Length(path);
        var period = interval ?? DefaultInterval;
        _timer = new Timer(_ => Poll(), null, period, period);
    }

    public string Path => _path;

    /// <summary>足された分を読む（タイマーから。テストからも直接呼べる）。</summary>
    public void Poll()
    {
        if (!Monitor.TryEnter(_gate))
            return;   // 前の読み取りがまだ終わっていない
        var changed = false;
        try
        {
            if (_disposed)
                return;
            using var stream = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (stream.Length < _offset)
            {
                // 書き直された（短くなった）：途中の行は捨てて、いまの末尾から見直す。
                _offset = stream.Length;
                _partial.Clear();
                return;
            }
            if (stream.Length == _offset)
                return;
            stream.Seek(_offset, SeekOrigin.Begin);
            var buffer = new byte[stream.Length - _offset];
            var read = 0;
            while (read < buffer.Length)
            {
                var n = stream.Read(buffer, read, buffer.Length - read);
                if (n == 0)
                    break;
                read += n;
            }
            _offset += read;
            var start = 0;
            for (var i = 0; i < read; i++)
            {
                if (buffer[i] != (byte)'\n')
                    continue;
                _partial.AddRange(new ArraySegment<byte>(buffer, start, i - start));
                var line = Encoding.UTF8.GetString(_partial.ToArray()).TrimEnd('\r');
                _partial.Clear();
                changed |= _scanner.Feed(line);
                start = i + 1;
            }
            _partial.AddRange(new ArraySegment<byte>(buffer, start, read - start));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 書いている最中・消えた：次の間隔でまた見る。
        }
        finally
        {
            Monitor.Exit(_gate);
        }
        if (changed)
            Changed?.Invoke();
    }

    private static long Length(string path)
    {
        try { return new FileInfo(path).Length; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return 0;
        }
    }

    public void Dispose()
    {
        lock (_gate)
            _disposed = true;
        _timer.Dispose();
    }
}
