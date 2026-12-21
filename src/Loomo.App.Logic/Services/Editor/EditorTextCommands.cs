namespace sk0ya.Loomo.App.Services;

/// <summary>エディタの操作（<see cref="Input.EditorCommandCatalog"/>）の、本文から決まる部分（純ロジック・テスト対象）。</summary>
public static class EditorTextCommands
{
    /// <summary>
    /// <c>:sort</c> などへ渡す行の範囲（1 始まり、<c>"3,8"</c>）。選択があれば選択の触れている行、無ければファイル全体。
    /// エディタは末尾の改行を「空の最終行」として持つので、その行は入れない——入れると <c>:sort</c> で空行が先頭へ来る。
    /// 選択が次の行の 0 桁で終わる（行単位で選んだ）なら、その行は入れない。本文が空なら null。
    /// </summary>
    /// <param name="selection">選択（0 始まりの行・桁）。無ければ null。</param>
    public static string? LineRange(string text, (int StartLine, int EndLine, int EndCharacter)? selection)
    {
        if (text.Length == 0)
            return null;
        var lineCount = 1;
        foreach (var c in text)
            if (c == '\n') lineCount++;
        var lastLine = text.EndsWith('\n') ? lineCount - 1 : lineCount;
        if (lastLine < 1)
            return null;

        if (selection is not { } s)
            return $"1,{lastLine}";
        var start = s.StartLine + 1;
        var end = s.EndLine + 1;
        if (s.EndCharacter == 0 && s.EndLine > s.StartLine)
            end--;
        start = Math.Clamp(start, 1, lastLine);
        end = Math.Clamp(end, start, lastLine);
        return $"{start},{end}";
    }

    /// <summary>
    /// 行頭のインデントだけを空白／タブにそろえたときに変わる行（0 始まりの行・いまのインデントの長さ・新しいインデント）。
    /// Vim の <c>:retab!</c> は行の途中の空白（揃えのための空白・文字列の中）までタブにするので使わない。
    /// タブは <paramref name="tabWidth"/> 桁ごとの位置まで進む幅として数え、タブにそろえるときの端数は空白で埋める。
    /// </summary>
    public static IReadOnlyList<(int Line, int OldLength, string NewIndent)> IndentEdits(string text, bool toSpaces, int tabWidth)
    {
        tabWidth = Math.Max(1, tabWidth);
        var edits = new List<(int, int, string)>();
        var lines = text.Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            var length = 0;
            var width = 0;
            while (length < line.Length && line[length] is ' ' or '\t')
            {
                width = line[length] == '\t' ? (width / tabWidth + 1) * tabWidth : width + 1;
                length++;
            }
            if (length == 0)
                continue;
            // 空白だけの行は触らない（行末の空白の始末は別の操作）。
            if (length == line.TrimEnd('\r').Length)
                continue;
            var indent = toSpaces
                ? new string(' ', width)
                : new string('\t', width / tabWidth) + new string(' ', width % tabWidth);
            if (!string.Equals(indent, line[..length], StringComparison.Ordinal))
                edits.Add((i, length, indent));
        }
        return edits;
    }
}
