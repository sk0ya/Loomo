using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace sk0ya.Loomo.App.Services;

/// <summary>
/// Claude Code の入力欄に人が打ちかけている文字（§24.114）。画面の末尾の文字から読む：入力欄は全幅の横線 <c>────</c> 2 本に挟まれ、
/// 1 行目が <c>&gt; </c>、続きの行は空白 2 つで始まる。頼みごとを送るとき、書きかけの後ろに続いて一緒に送られてしまうので、
/// Loomo の入力欄へ持ってきて、送る前に Claude の入力欄を空にする。
/// </summary>
/// <param name="Text">書きかけ（無ければ空）。折り返して見えている行はつなぎ、改行して書いた行は改行のまま。</param>
/// <param name="HasAttachments">貼り付け（<c>[Pasted text #1 +20 lines]</c>）や画像（<c>[Image #1]</c>）を含む。画面には見出ししか
/// 出ていないので中身は取り戻せない——空にすると消えてしまうので、持ってこない。</param>
public sealed partial record ClaudePromptDraft(string Text, bool HasAttachments)
{
    /// <summary>持ってきて入れ替えてよい書きかけか（中身があり、貼り付け・画像を含まない）。</summary>
    public bool CanTake => Text.Length > 0 && !HasAttachments;

    /// <summary>画面の末尾から入力欄を探して読む。入力欄が見つからない（承認の選択肢・Bash モードの <c>!</c> など）なら null。</summary>
    public static ClaudePromptDraft? Parse(string? screenTail)
    {
        if (string.IsNullOrEmpty(screenTail))
            return null;
        var lines = screenTail.Replace("\r\n", "\n").Split('\n');
        // 下から：入力欄の下の横線、その上の横線。
        var bottom = -1;
        for (var i = lines.Length - 1; i >= 0; i--)
        {
            if (IsRule(lines[i]))
            {
                bottom = i;
                break;
            }
        }
        if (bottom < 0)
            return null;
        var top = -1;
        for (var i = bottom - 1; i >= 0; i--)
        {
            if (IsRule(lines[i]))
            {
                top = i;
                break;
            }
        }
        if (top < 0 || bottom - top < 2)
            return null;
        var first = lines[top + 1];
        if (!first.StartsWith('>'))
            return null;
        var width = DisplayWidth(lines[bottom].TrimEnd());
        var text = new StringBuilder();
        string? previous = null;
        for (var i = top + 1; i < bottom; i++)
        {
            var line = lines[i].TrimEnd();
            // 1 行目は「> 」、続きの行は空白 2 つの字下げを外す。
            var content = i == top + 1
                ? (line.Length > 1 && line[1] == ' ' ? line[2..] : line[1..])
                : (line.StartsWith("  ") ? line[2..] : line.TrimStart(' '));
            if (previous is not null)
            {
                // 前の行が右端近くまで埋まっていれば、折り返して見えているだけ（改行して書いたのではない）。
                if (DisplayWidth(previous) < width - 3)
                    text.Append('\n');
            }
            text.Append(content);
            previous = line;
        }
        var draft = text.ToString().Trim();
        if (PlaceholderSuggestion().IsMatch(draft))
            draft = "";   // 空の入力欄に薄く出る例（Try "…"）。画面の文字だけでは薄さが分からない。
        return new ClaudePromptDraft(draft, Attachment().IsMatch(draft));
    }

    private static bool IsRule(string line)
    {
        var trimmed = line.Trim();
        return trimmed.Length >= 20 && trimmed.All(c => c == '─');
    }

    /// <summary>端末の桁数（全角は 2 桁）。</summary>
    internal static int DisplayWidth(string text)
    {
        var width = 0;
        foreach (var rune in text.EnumerateRunes())
            width += IsWide(rune.Value) ? 2 : 1;
        return width;
    }

    private static bool IsWide(int c) =>
        c is >= 0x1100 and <= 0x115F
        or >= 0x2E80 and <= 0x303E
        or >= 0x3041 and <= 0x33FF
        or >= 0x3400 and <= 0x4DBF
        or >= 0x4E00 and <= 0x9FFF
        or >= 0xA000 and <= 0xA4CF
        or >= 0xAC00 and <= 0xD7A3
        or >= 0xF900 and <= 0xFAFF
        or >= 0xFE30 and <= 0xFE4F
        or >= 0xFF00 and <= 0xFF60
        or >= 0xFFE0 and <= 0xFFE6
        or >= 0x1F300 and <= 0x1F64F
        or >= 0x1F900 and <= 0x1F9FF
        or >= 0x20000 and <= 0x3FFFD;

    [GeneratedRegex(@"\[(Pasted text|Image) #\d+")]
    private static partial Regex Attachment();

    [GeneratedRegex("^Try \".*\"$")]
    private static partial Regex PlaceholderSuggestion();
}
