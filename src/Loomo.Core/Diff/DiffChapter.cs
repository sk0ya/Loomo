using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace sk0ya.Loomo.Core.Diff;

/// <summary>差分を読む順の 1 章（§15.4.4）：見出し・ひとこと・指す場所（読ませたい順）。Claude Code が <c>show_diff</c> で渡す。</summary>
public sealed record DiffChapter(string Title, string Note, IReadOnlyList<DiffChapterPlace> Places);

/// <summary>章が指す場所。行は変更後のファイルの行番号（1 始まり・両端を含む）。<see cref="Start"/> が 0 ならファイル全体。</summary>
public sealed partial record DiffChapterPlace(string Path, int Start, int End)
{
    public bool IsWholeFile => Start == 0;

    public override string ToString() => IsWholeFile ? Path : Start == End ? $"{Path}:{Start}" : $"{Path}:{Start}-{End}";

    /// <summary>「src/a.cs」「src/a.cs:12」「src/a.cs:12-40」を読む。行が逆さま・0 行目・空なら null。</summary>
    public static DiffChapterPlace? Parse(string text)
    {
        text = text.Trim();
        if (text.Length == 0) return null;
        var match = WithLines().Match(text);
        if (!match.Success) return new DiffChapterPlace(text, 0, 0);
        if (!int.TryParse(match.Groups[2].Value, out var start)) return null;
        var end = start;
        if (match.Groups[3].Success && !int.TryParse(match.Groups[3].Value, out end)) return null;
        return start < 1 || end < start ? null : new DiffChapterPlace(match.Groups[1].Value, start, end);
    }

    [GeneratedRegex(@"^(.+?):(\d+)(?:-(\d+))?$", RegexOptions.CultureInvariant)]
    private static partial Regex WithLines();
}

/// <summary>章を差分に当てた結果の食い違い：どの章にも入らなかった変更と、差分に見つからなかった場所。Claude に返して入れ直させる（§15.4.4）。</summary>
public sealed record DiffChapterGaps(IReadOnlyList<DiffChapterPlace> Uncovered, IReadOnlyList<DiffChapterPlace> Missing);
