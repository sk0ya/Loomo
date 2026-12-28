using System;
using System.Collections.Generic;

namespace sk0ya.Loomo.Core.Diff;

/// <summary>パッチの中の、改行コード（LF／CRLF）だけが変わった行（§24.137）。差分の行は改行を揃えて見せるので、
/// 言わないと「変更ありなのに差分が無い」「同じ文字が消えて足された」に見える。</summary>
/// <param name="ToCrLf">LF から CRLF へ変わった行数。</param>
/// <param name="ToLf">CRLF から LF へ変わった行数。</param>
/// <param name="HasOtherChanges">改行コード以外の変更もあるか。</param>
public readonly record struct PatchLineEndings(int ToCrLf, int ToLf, bool HasOtherChanges)
{
    public bool Any => ToCrLf + ToLf > 0;

    /// <summary>「LF → CRLF」。両方向が混ざっていれば「LF と CRLF が入れ替わった行あり」。無ければ空。</summary>
    public string Direction => (ToCrLf, ToLf) switch
    {
        (0, 0) => "",
        (_, 0) => "LF → CRLF",
        (0, _) => "CRLF → LF",
        _ => "LF ↔ CRLF",
    };

    /// <summary>unified パッチを読む。ひと続きの変更の中で、行末の <c>\r</c> だけが違う消えた行と足された行を対にする。</summary>
    public static PatchLineEndings Read(string patch)
    {
        int toCrLf = 0, toLf = 0;
        bool other = false, inHunk = false;
        var removed = new List<string>();
        var added = new List<string>();

        void Flush()
        {
            if (removed.Count == 0 && added.Count == 0) return;
            var waiting = new Dictionary<string, Queue<bool>>(StringComparer.Ordinal);
            foreach (var line in removed)
            {
                var key = line.TrimEnd('\r');
                if (!waiting.TryGetValue(key, out var queue)) waiting[key] = queue = new Queue<bool>();
                queue.Enqueue(line.EndsWith('\r'));
            }
            var paired = 0;
            foreach (var line in added)
            {
                if (!waiting.TryGetValue(line.TrimEnd('\r'), out var queue) || queue.Count == 0) { other = true; continue; }
                paired++;
                var wasCrLf = queue.Dequeue();
                if (wasCrLf == line.EndsWith('\r')) other = true;
                else if (wasCrLf) toLf++;
                else toCrLf++;
            }
            if (paired < removed.Count) other = true;
            removed.Clear();
            added.Clear();
        }

        foreach (var line in patch.Split('\n'))
        {
            if (line.StartsWith("@@", StringComparison.Ordinal)) { Flush(); inHunk = true; }
            else if (line.StartsWith("diff --git ", StringComparison.Ordinal)) { Flush(); inHunk = false; }
            else if (!inHunk) continue;
            else if (line.StartsWith('-')) { if (added.Count > 0) Flush(); removed.Add(line[1..]); }
            else if (line.StartsWith('+')) added.Add(line[1..]);
            else if (!line.StartsWith('\\')) Flush();
        }
        Flush();
        return new PatchLineEndings(toCrLf, toLf, other);
    }
}
