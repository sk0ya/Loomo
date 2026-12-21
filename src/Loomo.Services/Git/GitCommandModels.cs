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
