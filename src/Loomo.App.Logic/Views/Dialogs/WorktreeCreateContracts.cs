using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.Services;

namespace sk0ya.Loomo.App.Views;

/// <summary>ワークツリー作成ダイアログの結果。</summary>
public sealed record WorktreeCreateResult(
    GitWorktreeAddRequest Request, GitWorktreeOpenMode? OpenAfter, IReadOnlyList<string> CarryOver,
    string? StartClaudePrompt = null);

/// <summary>課題から始めるとき（§24.56）の初期値：新しいブランチ名・窓の題に添える課題・Claude Code への頼みごと。</summary>
public sealed record WorktreeCreateSeed(string NewBranch, string Caption, string? ClaudePrompt);
