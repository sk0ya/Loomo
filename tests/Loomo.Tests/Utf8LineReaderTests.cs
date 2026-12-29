using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using sk0ya.Loomo.Core.Files;
using Xunit;

namespace sk0ya.Loomo.Tests;

public class Utf8LineReaderTests
{
    private static (List<string> Lines, long Consumed) Read(byte[] bytes, bool tail = false, int chunk = int.MaxValue)
    {
        using var reader = new Utf8LineReader(new ChunkedStream(bytes, chunk));
        var lines = new List<string>();
        while (reader.TryRead(out var line, tail))
            lines.Add(Encoding.UTF8.GetString(line.Span));
        return (lines, reader.Consumed);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(int.MaxValue)]
    public void Lines_LikeReadLine_AndUnterminatedTailIsLeft(int chunk)
    {
        var bytes = "\uFEFFa\r\nb\n\n日本語\n書きかけ"u8.ToArray();
        var (lines, consumed) = Read(bytes, chunk: chunk);
        Assert.Equal(["a", "b", "", "日本語"], lines);
        Assert.Equal(bytes.Length - "書きかけ"u8.Length, consumed);   // 続きはここから読めばよい
        Assert.Equal(["a", "b", "", "日本語", "書きかけ"], Read(bytes, tail: true, chunk).Lines);
        Assert.Empty(Read([]).Lines);
        Assert.Empty(Read([], tail: true).Lines);
    }

    [Fact]
    public void LineLongerThanTheBuffer_IsReadWhole()
    {
        var big = new string('x', 300_000);
        Assert.Equal(["a", big, "b"], Read(Encoding.UTF8.GetBytes($"a\n{big}\nb\n"), chunk: 50_000).Lines);
    }

    [Fact]
    public void BrokenUtf8_BecomesReplacementCharacter()
        => Assert.Equal(["a\uFFFDb"], Read([(byte)'a', 0xFF, (byte)'b', (byte)'\n']).Lines);

    /// <summary>何十 MB の記録を読んでも、行ごとの配列や文字列を作らない（LOH を膨らませない・§31.21）。</summary>
    [Fact]
    public void ReadingManyBigLines_DoesNotAllocatePerLine()
    {
        var line = Encoding.UTF8.GetBytes(new string('x', 200_000) + "\n");
        var bytes = Enumerable.Repeat(line, 50).SelectMany(b => b).ToArray();   // 10MB
        using var stream = new MemoryStream(bytes);
        var before = GC.GetAllocatedBytesForCurrentThread();
        var count = 0;
        using (var reader = new Utf8LineReader(stream))
        {
            while (reader.TryRead(out _))
                count++;
        }
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(50, count);
        Assert.True(allocated < 2_000_000, $"{allocated:N0} バイト確保した");
    }

    private sealed class ChunkedStream(byte[] bytes, int chunk) : MemoryStream(bytes)
    {
        public override int Read(byte[] buffer, int offset, int count) => base.Read(buffer, offset, Math.Min(count, chunk));
    }
}
