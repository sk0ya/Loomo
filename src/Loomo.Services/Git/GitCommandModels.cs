using System;

namespace sk0ya.Loomo.Services;

/// <summary>変更系 git コマンド実行の通知。</summary>
public sealed record GitOperationEventArgs(string Command, bool Success);

/// <summary>git コマンド1回の実行結果。</summary>
public sealed record GitCommandResult(int ExitCode, string Output, string Error)
{
    public bool Success => ExitCode == 0;

    /// <summary>git はエラーや進捗を stderr へ出すため、UI 表示では stderr を優先する。</summary>
    public string Message
    {
        get
        {
            var error = Error.Trim();
            return error.Length > 0 ? error : Output.Trim();
        }
    }

    /// <summary>うまくいったときに見せる一言。無ければ、見せる側が操作の名前から作る。</summary>
    public string? Note { get; init; }

    /// <summary>1 行の欄に出す長さに詰めた <see cref="Message"/>。</summary>
    public string ShortMessage => Message is { Length: > 300 } message ? message[..300] + "…" : Message;

    public static GitCommandResult Done(string note) => new(0, "", "") { Note = note };
    public static GitCommandResult Fail(string reason) => new(-1, "", reason);

    /// <summary>画面に出す文を添える：うまくいけば <paramref name="done"/>、だめなら「<paramref name="failed"/>: 理由」。</summary>
    public GitCommandResult Describe(string done, string failed)
        => Success ? this with { Note = done } : Fail($"{failed}: {ShortMessage}");

    /// <summary>
    /// 別のプロセス（ターミナルの <c>git pull</c>・Claude Code・裏の取得）と同じ参照を同時に書こうとして負けた失敗か。
    /// 中身の問題ではないので、少し待てば通る。git の文言：<c>cannot lock ref '…'</c>・
    /// <c>Unable to create '…/xxx.lock': File exists.</c>・<c>error: some local refs could not be updated</c>。
    /// </summary>
    public bool IsLockContention
        => !Success && (Error.Contains("cannot lock ref", StringComparison.OrdinalIgnoreCase)
            || (Error.Contains("Unable to create", StringComparison.OrdinalIgnoreCase)
                && Error.Contains(".lock", StringComparison.OrdinalIgnoreCase))
            || Error.Contains("some local refs could not be updated", StringComparison.OrdinalIgnoreCase));
}

/// <summary>amend の対象に選べるコミット。<see cref="TouchedLines"/> は、いまの変更が直している行のうちこのコミットが書いた行の数。</summary>
public sealed record GitAmendCandidate(string Hash, string ShortHash, string? Subject, string Date, int TouchedLines);
