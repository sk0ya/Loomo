using sk0ya.Loomo.Services.Languages;

namespace sk0ya.Loomo.Tests;

/// <summary>C# の言語サーバー（Roslyn Language Server）の <c>workspace/configuration</c> へ返す値（§36）。</summary>
public class RoslynClientConfigurationTests
{
    [Theory]
    [InlineData("csharp|inlay_hints.dotnet_enable_inlay_hints_for_parameters", "true")]
    [InlineData("csharp|inlay_hints.csharp_enable_inlay_hints_for_implicit_variable_types", "true")]
    [InlineData("csharp|completion.dotnet_show_completion_items_from_unimported_namespaces", "true")]
    [InlineData("navigation.dotnet_navigate_to_decompiled_sources", "true")]
    [InlineData("csharp|inlay_hints.csharp_enable_inlay_hints_for_implicit_object_creation", "false")]
    public void 知っている設定には答える(string section, string expected)
        => Assert.Equal(expected, RoslynClientConfiguration.Resolve(section));

    [Theory]
    [InlineData("csharp|completion.dotnet_completion_items_from_unimported_namespaces_commit_behavior")]
    [InlineData("python.analysis.typeCheckingMode")]
    [InlineData(null)]
    [InlineData("")]
    public void 知らない設定はサーバーの既定に任せる(string? section)
        => Assert.Null(RoslynClientConfiguration.Resolve(section));
}
