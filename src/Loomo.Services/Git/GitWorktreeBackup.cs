using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace sk0ya.Loomo.Services;

/// <summary>消す前に退避したワークツリー（§24.134）。</summary>
/// <param name="RefName">退避のコミットを指す参照（<c>refs/loomo/worktree-backup/…</c>）。</param>
/// <param name="Path">消したワークツリーがあった場所。</param>
/// <param name="Branch">使っていたブランチ。デタッチなら null。</param>
/// <param name="RemovedAt">退避した（＝消した）時刻。</param>
public sealed record GitWorktreeBackup(string RefName, string Path, string? Branch, DateTimeOffset RemovedAt);

/// <summary>退避の参照の名前・控えの書式・期限（純ロジック・§24.134）。</summary>
public static class GitWorktreeBackups
{
    public const string RefPrefix = "refs/loomo/worktree-backup/";

    /// <summary>この日数を過ぎた退避は、次に退避するときに捨てる。</summary>
    public static readonly TimeSpan KeepFor = TimeSpan.FromDays(30);

    /// <summary>退避のコミットの作者。利用者の名前が未設定のリポジトリでも退避できるように固定する。</summary>
    internal static readonly IReadOnlyDictionary<string, string> Identity = new Dictionary<string, string>
    {
        ["GIT_AUTHOR_NAME"] = "Loomo", ["GIT_AUTHOR_EMAIL"] = "loomo@localhost",
        ["GIT_COMMITTER_NAME"] = "Loomo", ["GIT_COMMITTER_EMAIL"] = "loomo@localhost",
    };

    public static string NewRefName(DateTimeOffset now)
        => $"{RefPrefix}{now.UtcDateTime.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)}-{Guid.NewGuid().ToString("N")[..8]}";

    /// <summary>コミットの件名に「ブランチ 場所」を控える。ブランチ名に空白は入らないので、最初の空白で分けられる。</summary>
    public static string Subject(string path, string? branch) => $"{branch ?? "-"} {path}";

    public static string[] ListArgs() =>
        ["for-each-ref", "--sort=-committerdate", "--format=%(refname) %(committerdate:unix) %(contents:subject)", RefPrefix];

    public static IReadOnlyList<GitWorktreeBackup> Parse(string? output)
        => (output ?? "").Split('\n')
            .Select(line => line.TrimEnd('\r').Split(' ', 4))
            .Where(parts => parts.Length == 4 && parts[3].Length > 0
                && long.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out _))
            .Select(parts => new GitWorktreeBackup(parts[0], parts[3], parts[2] == "-" ? null : parts[2],
                DateTimeOffset.FromUnixTimeSeconds(long.Parse(parts[1], CultureInfo.InvariantCulture))))
            .ToList();
}
