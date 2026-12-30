using Microsoft.Extensions.DependencyInjection;
using sk0ya.Loomo.App.DependencyInjection;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.App.Views;
using sk0ya.Loomo.Core.Abstractions;
using sk0ya.Loomo.Core.Settings;
using sk0ya.Loomo.Services;

namespace sk0ya.Loomo.Tests;

public sealed class LoomoServiceCollectionExtensionsTests
{
    [Fact]
    public void 全機能の登録グラフを検証できる()
    {
        var services = CreateAllServices();

        using var provider = services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateOnBuild = true,
            ValidateScopes = true,
        });
    }

    [Fact]
    public void 全体はワークスペース個別に依存しない()
    {
        // 工場で登録したものは登録の検証をすり抜けるので、実際にルートから解いて確かめる。
        // 画面を作るもの（テスト用のアプリが要る）は型の検証（ValidateOnBuild）に任せる。
        var services = CreateAllServices();
        using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        foreach (var descriptor in services.Where(d => d.Lifetime == ServiceLifetime.Singleton))
        {
            var error = Record.Exception(() => provider.GetServices(descriptor.ServiceType).ToList());
            Assert.False(error is InvalidOperationException && error.Message.Contains("scoped"), $"{descriptor.ServiceType}: {error?.Message}");
        }
    }

    [Fact]
    public void 部屋を2つ開くと個別は別々で全体は同じになる()
    {
        using var provider = CreateAllServices().BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        using var one = provider.CreateScope();
        using var two = provider.CreateScope();

        Assert.NotSame(one.ServiceProvider.GetRequiredService<GitService>(), two.ServiceProvider.GetRequiredService<GitService>());
        Assert.Same(one.ServiceProvider.GetRequiredService<LoomoSettings>(), two.ServiceProvider.GetRequiredService<LoomoSettings>());
        Assert.Same(one.ServiceProvider.GetRequiredService<WorkspaceCatalogStore>(), two.ServiceProvider.GetRequiredService<WorkspaceCatalogStore>());
        Assert.Same(
            one.ServiceProvider.GetRequiredService<WorkspaceService>(),
            one.ServiceProvider.GetRequiredService<IWorkspaceService>());
    }

    [Fact]
    public void EditorSupportの追加登録先が一意に定まる()
    {
        var services = new ServiceCollection().AddLoomoEditorSupport();

        Assert.Equal(15, services.Count(x => x.ServiceType == typeof(IEditorSupportProvider)));
        Assert.Contains(services, x => x.ImplementationType == typeof(PatchEditorSupport));
        // .http は具象でも引ける（ShellWindow が応答の受け口を張る）。同じ実体を2つの名前で持つ
        Assert.Contains(services, x => x.ServiceType == typeof(HttpEditorSupport));
        Assert.DoesNotContain(
            new ServiceCollection().AddLoomoPresentation(),
            x => x.ServiceType == typeof(IEditorSupportProvider));
    }

    private static ServiceCollection CreateAllServices()
    {
        var services = new ServiceCollection();
        services.AddLoomoShared().AddLoomoRoom();
        return services;
    }
}
