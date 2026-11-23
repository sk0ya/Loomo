using System.IO;
using System.Text.Json.Nodes;
using sk0ya.Loomo.Services;

namespace sk0ya.Loomo.Tests;

public sealed class AzureDevOpsOrgTenantTests
{
    [Theory]
    [InlineData("https://dev.azure.com/contoso", "contoso")]
    [InlineData("https://dev.azure.com/contoso/Project/_git/repo", "contoso")]
    [InlineData("https://contoso.visualstudio.com", "contoso")]
    [InlineData("https://contoso.visualstudio.com/DefaultCollection", "contoso")]
    [InlineData("https://tfs.example.local/tfs/DefaultCollection", null)]
    [InlineData("https://dev.azure.com/", null)]
    [InlineData("", null)]
    public void 組織URLから組織名(string url, string? expected)
        => Assert.Equal(expected, AzureDevOpsOrgTenant.OrganizationName(url));

    [Fact]
    public void 入口はテナントがあればそこ_無いかゼロならcommon_MCPのOAuthAuthenticatorと同じ()
    {
        Assert.Equal("https://login.microsoftonline.com/72f988bf-86f1-41af-91ab-2d7cd011db47",
            AzureDevOpsOrgTenant.AuthorityFor("72f988bf-86f1-41af-91ab-2d7cd011db47"));
        Assert.Equal("https://login.microsoftonline.com/common", AzureDevOpsOrgTenant.AuthorityFor(null));
        Assert.Equal("https://login.microsoftonline.com/common", AzureDevOpsOrgTenant.AuthorityFor(AzureDevOpsOrgTenant.ZeroTenantId));
    }

    [Fact]
    public void MCPサーバーの覚え書きを読む_鍵の大小違いも拾う()
    {
        var cache = JsonNode.Parse("""
            {
              "Contoso": { "tenantId": "t-1", "refreshedOn": 1763856000000 },
              "broken": { "tenantId": 3 }
            }
            """)!.AsObject();

        var entry = AzureDevOpsOrgTenant.Find(cache, "contoso");
        Assert.NotNull(entry);
        Assert.Equal("t-1", entry!.Value.TenantId);
        Assert.Equal(DateTimeOffset.FromUnixTimeMilliseconds(1763856000000), entry.Value.RefreshedOn);
        Assert.Null(AzureDevOpsOrgTenant.Find(cache, "broken"));
        Assert.Null(AzureDevOpsOrgTenant.Find(cache, "fabrikam"));
    }

    [Fact]
    public async Task 新しい覚えがあれば引かずにそれを使う()
    {
        var file = Path.Combine(Path.GetTempPath(), $"ado-orgs-{Guid.NewGuid():N}.cache");
        try
        {
            File.WriteAllText(file, $$"""{ "contoso": { "tenantId": "t-cached", "refreshedOn": {{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}} } }""");
            Assert.Equal("t-cached", await AzureDevOpsOrgTenant.GetAsync("contoso", CancellationToken.None, file));
        }
        finally { File.Delete(file); }
    }
}
