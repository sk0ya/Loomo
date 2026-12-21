using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace sk0ya.Loomo.Services;

/// <summary>未コミットの変更が触れている、HEAD の行の範囲（1 始まり・<see cref="Count"/> 行）。</summary>
public sealed record GitTouchedRange(string Path, int Start, int Count);

/// <summary>
/// 未コミットの変更が直している行を、どのコミットが書いたか（純粋・テスト対象・§24.123）。
/// <para>GitButler 0.23.6 の「Uncommitted files that depend on an existing commit now have a lock icon」と同じ考え：過去のコミットへ取り込む（amend・
/// fixup）ときの先を、人が履歴から探さなくても示せるように。<c>git diff HEAD -U0</c> のハンクの「前」の側（消えた行・書き換えた行）を
/// <c>git blame --porcelain HEAD</c> で引き、コミットごとの行数に数える。足しただけの行（前の側が 0 行）は、すぐ上の行を書いたコミットに数える
/// ——そこへ書き足した、と読むのがいちばん近い。</para>
/// </summary>
public static partial class GitLineOrigins
{
    /// <summary>1 つのファイルで blame に掛ける範囲の上限（大きな書き換えでは数え切らなくても、どのコミットかは分かる）。</summary>
    public const int MaxLinesPerFile = 400;

    [GeneratedRegex(@"^@@ -(?<start>\d+)(?:,(?<count>\d+))? \+\d+(?:,\d+)? @@")]
    private static partial Regex HunkHeader();

    [GeneratedRegex(@"^(?<hash>[0-9a-f]{40}) \d+ \d+(?: \d+)?$")]
    private static partial Regex BlameHeader();

    /// <summary><c>git diff HEAD -U0</c> の出力から、ファイルごとに HEAD の側の触れた範囲を取る。新しいファイル・消したファイル・バイナリは外す。</summary>
    public static IReadOnlyList<GitTouchedRange> ParseZeroContextDiff(string diff)
    {
        var ranges = new List<GitTouchedRange>();
        string? path = null;
        foreach (var raw in diff.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line.StartsWith("diff --git ", StringComparison.Ordinal))
            {
                path = null;
                continue;
            }
            if (line.StartsWith("--- ", StringComparison.Ordinal))
            {
                // 「前」が無い（/dev/null）＝新しいファイル。書いたコミットは無い。
                path = line == "--- /dev/null" ? null : StripPrefix(line[4..]);
                continue;
            }
            if (line.StartsWith("+++ ", StringComparison.Ordinal))
            {
                if (line == "+++ /dev/null")
                    path = null;   // 消したファイル：どのコミットに畳むかの手がかりにしない
                continue;
            }
            if (path is null || HunkHeader().Match(line) is not { Success: true } hunk)
                continue;
            var start = int.Parse(hunk.Groups["start"].Value, CultureInfo.InvariantCulture);
            var count = hunk.Groups["count"].Success ? int.Parse(hunk.Groups["count"].Value, CultureInfo.InvariantCulture) : 1;
            if (count == 0)
            {
                // 足しただけ：-U0 では start が「この行の後ろに足した」行。先頭に足したとき（0）は 1 行目を見る。
                ranges.Add(new GitTouchedRange(path, Math.Max(1, start), 1));
            }
            else
            {
                ranges.Add(new GitTouchedRange(path, start, count));
            }
        }
        return ranges;
    }

    /// <summary>ファイルごとに、blame に掛ける範囲を上限まで絞る（前から順に）。</summary>
    public static IReadOnlyList<GitTouchedRange> Limit(IEnumerable<GitTouchedRange> ranges)
    {
        var used = new Dictionary<string, int>(StringComparer.Ordinal);
        var limited = new List<GitTouchedRange>();
        foreach (var range in ranges)
        {
            var spent = used.GetValueOrDefault(range.Path);
            if (spent >= MaxLinesPerFile)
                continue;
            var count = Math.Min(range.Count, MaxLinesPerFile - spent);
            used[range.Path] = spent + count;
            limited.Add(range with { Count = count });
        }
        return limited;
    }

    /// <summary><c>git blame --porcelain</c> の出力から、行ごとのコミットを数える（境界のコミット ^… も 40 桁で来る）。</summary>
    public static void CountBlame(string porcelain, IDictionary<string, int> counts)
    {
        foreach (var raw in porcelain.Split('\n'))
        {
            if (BlameHeader().Match(raw.TrimEnd('\r')) is { Success: true } header)
            {
                var hash = header.Groups["hash"].Value;
                counts[hash] = counts.TryGetValue(hash, out var n) ? n + 1 : 1;
            }
        }
    }

    private static string StripPrefix(string path)
    {
        var unquoted = path.Length >= 2 && path[0] == '"' && path[^1] == '"' ? path[1..^1] : path;
        return unquoted.StartsWith("a/", StringComparison.Ordinal) ? unquoted[2..] : unquoted;
    }
}
