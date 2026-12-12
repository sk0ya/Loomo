using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.Core.Abstractions;
using sk0ya.Loomo.Core.Models;
using sk0ya.Loomo.CSharp.Build;

namespace sk0ya.Loomo.App.Services;

/// <summary>ソリューション エクスプローラーとフォルダーツリーから使う C# のビルド／テスト／実行。どれも表示ターミナルで回す。</summary>
internal static class CSharpTargetExecutionCoordinator
{
    internal static Task<CommandResult> ExecuteAsync(
        ITerminalService terminal,
        string target,
        CSharpSolutionAction action,
        string configuration,
        string? targetFramework)
        => action switch
        {
            CSharpSolutionAction.Build => CSharpBuildService.RunAsync(
                terminal, target, configuration, CancellationToken.None, targetFramework),
            CSharpSolutionAction.Test => CSharpBuildService.RunTestsAsync(
                terminal, target, configuration, CancellationToken.None, targetFramework),
            _ => CSharpRunService.RunAsync(
                terminal, target, configuration, targetFramework, null, CancellationToken.None),
        };
}
