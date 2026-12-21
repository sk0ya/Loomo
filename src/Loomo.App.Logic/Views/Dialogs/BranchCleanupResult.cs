using System.Threading;
using System.Threading.Tasks;
using sk0ya.Loomo.Services;

namespace sk0ya.Loomo.App.Views;

/// <summary>ブランチの片付け（§24.69）の選択結果。<see cref="Force"/> は取り込まれていないものも <c>-D</c> で消すか。
/// <see cref="Landed"/> は PR で作業が全部取り込まれたブランチ（git は <c>-d</c> を断るので、<see cref="Force"/> が無くても <c>-D</c> で消す）。</summary>
public sealed record BranchCleanupResult(IReadOnlyList<GitBranchInfo> Branches, bool Force, IReadOnlySet<string>? Landed = null);
