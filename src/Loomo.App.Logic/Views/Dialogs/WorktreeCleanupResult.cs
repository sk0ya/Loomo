using System.Threading;
using System.Threading.Tasks;
using sk0ya.Loomo.Services;

namespace sk0ya.Loomo.App.Views;

/// <summary>ワークツリーの片付け（§24.55）の選択結果。<see cref="Force"/> は未コミットの変更ごと消すか。</summary>
public sealed record WorktreeCleanupResult(IReadOnlyList<GitWorktreeInfo> Worktrees, bool Force);
