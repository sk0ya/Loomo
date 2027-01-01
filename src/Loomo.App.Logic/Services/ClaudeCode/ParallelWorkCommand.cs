namespace sk0ya.Loomo.App.Services;

/// <summary>分けた作業（§38.13）を始める 1 行（純粋・テスト対象）。</summary>
internal static class ParallelWorkCommand
{
    /// <summary>頼みごとは先頭に置く——後ろだと、値を複数取るオプションの続きとして読まれることがある。</summary>
    public static string Line(string name, string brief, string settingsFile)
        => $"{WorkTicketStart.PowerShellClaudeCommand(brief)} --worktree {name} --name {name} --settings {WorkTicketStart.PowerShellQuote(settingsFile)}";
}
