using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using sk0ya.Loomo.Services.Search;

namespace sk0ya.Loomo.App.Services;

/// <summary>パレットの絞り込み（純ロジック・テスト対象）。</summary>
public static class PaletteFilter
{
    /// <summary>
    /// 空白区切りの各語がすべて一致するコマンドを、一致の強さで並べて返す。尺度はファイル名検索と同じ
    /// <see cref="FuzzyMatcher"/>（名前の前方一致 ＞ 先頭からの CamelHumps ＞ 部分一致 ＞ 途中からの CamelHumps
    /// ＞ 飛び石一致）。名前で当たらなければカテゴリ込みの文字列で部分一致・飛び石一致を、英語の語（<see cref="PaletteCommand.Keywords"/>）で部分一致を見る。
    /// 空クエリは元の順のまま全件。
    /// </summary>
    public static IReadOnlyList<PaletteCommand> Filter(IReadOnlyList<PaletteCommand> commands, string? query)
    {
        if (string.IsNullOrWhiteSpace(query))
            return commands;

        var tokens = query.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var scored = new List<(PaletteCommand Command, int Score, int Index)>();

        for (var i = 0; i < commands.Count; i++)
        {
            var command = commands[i];
            var total = 0;
            var matched = true;
            foreach (var token in tokens)
            {
                var score = FuzzyMatcher.TokenScore(command.Title.TrimStart(), token);
                if (score is null && !command.MatchTitleOnly)
                {
                    if (command.SearchText.Contains(token, StringComparison.OrdinalIgnoreCase)
                        || command.Keywords.Contains(token, StringComparison.OrdinalIgnoreCase))
                        score = FuzzyMatcher.ContainsScore;
                    else if (IsSubsequence(token, command.SearchText))
                        score = FuzzyMatcher.SubsequenceScore;
                }
                if (score is not { } value)
                {
                    matched = false;
                    break;
                }
                total += value;
            }

            if (matched)
                scored.Add((command, total, i));
        }

        return scored
            .OrderBy(s => s.Score)
            .ThenBy(s => s.Index)
            .Select(s => s.Command)
            .ToList();
    }

    /// <summary>needle の文字が haystack に順番どおり現れるか（大文字小文字無視の飛び石一致）。</summary>
    internal static bool IsSubsequence(string needle, string haystack)
    {
        var n = 0;
        foreach (var c in haystack)
        {
            if (n < needle.Length && char.ToUpperInvariant(c) == char.ToUpperInvariant(needle[n]))
                n++;
        }
        return n == needle.Length;
    }
}
