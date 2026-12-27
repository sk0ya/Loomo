using System;
using System.Collections.Generic;
using System.Text;

namespace sk0ya.Loomo.Services.Terminal;

/// <summary>
/// 1 つのタブが端末へ送った入力を種類に分け、怪しい所の<b>前後だけ</b>を <see cref="TerminalTraceLog"/> へ残す（設計 §34.14）。
/// 普段の打鍵はメモリに直近 <see cref="Before"/> 件を持つだけで、ファイルには出ない。残すきっかけは、Alt+V（画像の貼り付け）と、
/// 文字として入力に紛れ込みうる形——途中で切れた制御列・ESC の無い制御列の残り・座標を生の文字で送る古い形式のマウス報告・
/// 壊れた UTF-8・マウス報告の直後の全角文字。1 本のスレッドから呼ぶ。
/// </summary>
internal sealed class TerminalInputTrace(Guid tab, TerminalTraceLog log)
{
    private const int Before = 40;
    private const int After = 60;
    private static readonly TimeSpan FollowFor = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan MouseNear = TimeSpan.FromMilliseconds(200);
    /// <summary>Alt+V 以外のきっかけの間隔。古い形式のマウス報告を使うアプリでは、動かすたびに当たるため。</summary>
    private static readonly TimeSpan Cooldown = TimeSpan.FromSeconds(10);

    private readonly Queue<(DateTime Time, string Kind, int Length)> _recent = new();
    private DateTime _followUntil;
    private int _followLeft;
    private DateTime _nextAnomaly;
    private DateTime _lastMouse;
    private bool _inPaste;

    public void Feed(ReadOnlySpan<byte> input, DateTime now)
    {
        foreach (var (kind, length) in Classify(input, ref _inPaste))
        {
            if (now < _followUntil && _followLeft > 0)
            {
                _followLeft--;
                log.Input(now, tab, kind, length);
            }
            else
            {
                _recent.Enqueue((now, kind, length));
                if (_recent.Count > Before) _recent.Dequeue();
            }

            if (kind == "alt-v" || (IsSuspicious(kind, now) && now >= _nextAnomaly))
            {
                while (_recent.TryDequeue(out var e)) log.Input(e.Time, tab, e.Kind, e.Length);
                _followUntil = now + FollowFor;
                _followLeft = After;
                if (kind != "alt-v") _nextAnomaly = now + Cooldown;
            }
            if (kind.StartsWith("mouse", StringComparison.Ordinal)) _lastMouse = now;
        }
    }

    private bool IsSuspicious(string kind, DateTime now)
        => kind is "broken" or "tail-without-esc" or "mouse-old" or "bad-utf8" || (kind == "wide" && now - _lastMouse < MouseNear);

    /// <summary>送ったひとかたまりを種類と長さ（バイト）へ分ける。中身は返さない。</summary>
    internal static List<(string Kind, int Length)> Classify(ReadOnlySpan<byte> s, ref bool inPaste)
    {
        var result = new List<(string, int)>();
        var i = 0;
        while (i < s.Length)
        {
            if (inPaste)
            {
                var end = s[i..].IndexOf("\e[201~"u8);
                var length = end < 0 ? s.Length - i : end;
                if (length > 0) result.Add(("paste", length));
                i += length;
                if (end < 0) break;
                inPaste = false;
                continue;
            }

            var start = i;
            string kind;
            if (s[i] == 0x1b)
            {
                kind = Escape(s, ref i);
                if (kind == "paste-begin") inPaste = true;
            }
            else if (s[i] is < 0x20 or 0x7f)
            {
                i++;
                kind = "control";
            }
            else if (s[i] < 0x80)
            {
                while (i < s.Length && s[i] is >= 0x20 and < 0x7f) i++;
                kind = IsSequenceTail(s[start..i]) ? "tail-without-esc" : "text";
            }
            else
            {
                kind = "wide";
                while (i < s.Length && s[i] >= 0x80)
                {
                    if (Rune.DecodeFromUtf8(s[i..], out _, out var used) != System.Buffers.OperationStatus.Done) kind = "bad-utf8";
                    i += used;
                }
            }
            result.Add((kind, i - start));
        }
        return result;
    }

    private static string Escape(ReadOnlySpan<byte> s, ref int i)
    {
        i++;
        if (i >= s.Length) return "esc";
        var c = s[i];
        if (c == '[') return Csi(s, ref i);
        if (c is (byte)']' or (byte)'P' or (byte)'_')
        {
            // 端末からの返事（OSC / DCS / APC）。BEL か ESC \ で終わる。
            var rest = s[i..];
            var bel = rest.IndexOf((byte)0x07);
            var st = rest.IndexOf("\e\\"u8);
            if (bel < 0 && st < 0) { i = s.Length; return "broken"; }
            i += bel >= 0 && (st < 0 || bel < st) ? bel + 1 : st + 2;
            return "reply";
        }
        if (c == 'O' && i + 1 < s.Length) { i += 2; return "key"; }
        if (c == 0x1b) return "esc";   // ESC を続けて 2 回。次の ESC は次の列の頭
        Rune.DecodeFromUtf8(s[i..], out _, out var used);
        i += used;
        return c == 'v' ? "alt-v" : "alt-key";
    }

    private static string Csi(ReadOnlySpan<byte> s, ref int i)
    {
        i++;
        if (i < s.Length && s[i] == 'M')
        {
            // 古い形式のマウス報告：ボタンと座標が生の 3 文字で続く。
            i++;
            for (var n = 0; n < 3; n++)
            {
                if (i >= s.Length) return "broken";
                Rune.DecodeFromUtf8(s[i..], out _, out var used);
                i += used;
            }
            return "mouse-old";
        }
        var from = i;
        while (i < s.Length && s[i] is >= 0x30 and <= 0x3f) i++;
        var parameters = s[from..i];
        while (i < s.Length && s[i] is >= 0x20 and <= 0x2f) i++;
        if (i >= s.Length || s[i] is < 0x40 or > 0x7e) return "broken";
        var final = (char)s[i++];
        return final switch
        {
            'M' or 'm' when parameters.StartsWith("<"u8) => "mouse",
            '~' when parameters.SequenceEqual("200"u8) => "paste-begin",
            '~' when parameters.SequenceEqual("201"u8) => "paste-end",
            'u' when parameters.StartsWith("118;3"u8) => "alt-v",
            'I' or 'O' when parameters.IsEmpty => "focus",
            'R' or 'c' or 'n' or 'y' or 't' => "reply",
            _ => "key",
        };
    }

    /// <summary>先頭の ESC が落ちた制御列の残りか（<c>[&lt;35;12;20M</c>・<c>;3u</c>・<c>[I</c> など）。</summary>
    private static bool IsSequenceTail(ReadOnlySpan<byte> text)
    {
        if (text.SequenceEqual("[I"u8) || text.SequenceEqual("[O"u8)) return true;
        if (text.Length < 3 || "MmuR~"u8.IndexOf(text[^1]) < 0) return false;
        var separators = 0;
        for (var i = 0; i < text.Length - 1; i++)
        {
            if (text[i] == ';') separators++;
            else if (text[i] is not (>= (byte)'0' and <= (byte)'9') && !(text[i] == '[' && i == 0) && !(text[i] == '<' && i <= 1)) return false;
        }
        return separators > 0 || text[0] == '[';
    }
}
