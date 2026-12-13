using System;
using System.Linq;
namespace sk0ya.Loomo.Services;

/// <summary>ある行を入れたコミット（<paramref name="Hash"/>）と、そのコミットでの行番号（1 始まり）・ファイル名（リポジトリからの相対）。</summary>
public sealed record GitLineOrigin(string Hash, int Line, string Path)
{
    /// <summary>
    /// <c>git blame -L n,n --porcelain</c> の出力を読む。1 行目は「hash 元の行 今の行 [行数]」、続くヘッダーの
    /// <c>filename</c> がそのコミットでのファイル名。ハッシュが 40 桁（SHA-1）か 64 桁（SHA-256）でなければ null。
    /// </summary>
    public static GitLineOrigin? ParsePorcelain(string output)
    {
        var lines = output.Replace("\r", "").Split('\n');
        if (lines.Length == 0)
            return null;
        var head = lines[0].Split(' ');
        if (head.Length < 3 || head[0].Length is not (40 or 64) || !int.TryParse(head[1], out var line))
            return null;
        string? path = null;
        foreach (var header in lines.Skip(1))
        {
            if (header.StartsWith('\t'))
                break;   // 行の本文。ヘッダーはここまで
            if (header.StartsWith("filename ", StringComparison.Ordinal))
                path = header["filename ".Length..];
        }
        return path is null ? null : new GitLineOrigin(head[0], line, path);
    }
}
