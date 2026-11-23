using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace sk0ya.Loomo.Services;

/// <summary>
/// Azure DevOps の組織が属するテナント（Entra ID）を引く。<b>Azure DevOps MCP サーバーの <c>src/org-tenants.ts</c> と同じ</b>：
/// <c>HEAD https://vssps.dev.azure.com/{組織}</c> が 404 と一緒に返す <c>x-vss-resourcetenant</c> を読み、
/// <c>~/.ado_orgs.cache</c>（MCP サーバーと同じファイル・同じ形）に 1 週間覚える。引けなければ期限切れの値、それも無ければ null。
/// <para>サインインの入口を <c>common</c> にすると、ゲストで入っている組織では自分の本来のテナントのトークンが出て、
/// MCP サーバー（組織のテナントの入口）と違うトークンになっていた（2026-11-23）。</para>
/// </summary>
public static class AzureDevOpsOrgTenant
{
    /// <summary>テナントが無い（個人の Microsoft アカウントの組織など）ときに返る値。MCP サーバーはこれなら common を使う。</summary>
    public const string ZeroTenantId = "00000000-0000-0000-0000-000000000000";

    private static readonly TimeSpan CacheTtl = TimeSpan.FromDays(7);

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10) };

    /// <summary>MCP サーバーと共有する置き場（<c>os.homedir()/.ado_orgs.cache</c>）。</summary>
    public static string DefaultCacheFile =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".ado_orgs.cache");

    /// <summary>組織 URL（<c>https://dev.azure.com/org</c> / <c>https://org.visualstudio.com</c>）から組織名。それ以外（オンプレ）は null。</summary>
    public static string? OrganizationName(string? organizationUrl)
    {
        if (!Uri.TryCreate((organizationUrl ?? "").Trim(), UriKind.Absolute, out var uri)) return null;
        if (uri.Host.Equals("dev.azure.com", StringComparison.OrdinalIgnoreCase))
            return uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() is { Length: > 0 } name
                ? Uri.UnescapeDataString(name)
                : null;
        const string suffix = ".visualstudio.com";
        if (uri.Host.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) && uri.Host.Length > suffix.Length)
            return uri.Host[..^suffix.Length];
        return null;
    }

    /// <summary>サインインの入口（oauth.ts の OAuthAuthenticator と同じ：テナントが分かればそこ、無い・ゼロなら common）。</summary>
    public static string AuthorityFor(string? tenantId)
        => tenantId is { Length: > 0 } && tenantId != ZeroTenantId
            ? $"https://login.microsoftonline.com/{tenantId}"
            : "https://login.microsoftonline.com/common";

    /// <summary>組織のテナント ID（getOrgTenant と同じ順：新しい覚え → 引く → 期限切れの覚え → null）。</summary>
    public static async Task<string?> GetAsync(string organization, CancellationToken cancellationToken, string? cacheFile = null)
    {
        cacheFile ??= DefaultCacheFile;
        var cache = LoadCache(cacheFile);
        var cached = Find(cache, organization);
        if (cached is { } fresh && DateTimeOffset.UtcNow - fresh.RefreshedOn <= CacheTtl)
            return fresh.TenantId;
        try
        {
            var tenantId = await FetchAsync(organization, cancellationToken).ConfigureAwait(false);
            cache[organization] = new JsonObject
            {
                ["tenantId"] = tenantId,
                ["refreshedOn"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            };
            TrySaveCache(cacheFile, cache);
            return tenantId;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidDataException)
        {
            if (cancellationToken.IsCancellationRequested) throw;
            return cached?.TenantId;
        }
    }

    private static async Task<string> FetchAsync(string organization, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Head, $"https://vssps.dev.azure.com/{Uri.EscapeDataString(organization)}");
        using var response = await Http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode != HttpStatusCode.NotFound)
            throw new InvalidDataException($"Expected status 404, got {(int)response.StatusCode}");
        if (!response.Headers.TryGetValues("x-vss-resourcetenant", out var values) || values.FirstOrDefault() is not { Length: > 0 } tenantId)
            throw new InvalidDataException("x-vss-resourcetenant header not found in response");
        return tenantId.Trim();
    }

    internal readonly record struct CacheEntry(string TenantId, DateTimeOffset RefreshedOn);

    /// <summary>MCP サーバーは組織名をそのまま鍵にする。大小違いで書かれていても拾う（完全一致を先に）。</summary>
    internal static CacheEntry? Find(JsonObject cache, string organization)
    {
        var node = cache[organization]
            ?? cache.FirstOrDefault(p => p.Key.Equals(organization, StringComparison.OrdinalIgnoreCase)).Value;
        if (node is not JsonObject entry) return null;
        try
        {
            var tenantId = entry["tenantId"]?.GetValue<string>();
            var refreshedOn = entry["refreshedOn"]?.GetValue<double>();
            if (tenantId is not { Length: > 0 } || refreshedOn is null) return null;
            return new CacheEntry(tenantId, DateTimeOffset.FromUnixTimeMilliseconds((long)refreshedOn.Value));
        }
        catch (Exception ex) when (ex is InvalidOperationException or FormatException or ArgumentOutOfRangeException)
        {
            return null;
        }
    }

    internal static JsonObject LoadCache(string cacheFile)
    {
        try
        {
            return JsonNode.Parse(File.ReadAllText(cacheFile)) as JsonObject ?? new JsonObject();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return new JsonObject();
        }
    }

    private static void TrySaveCache(string cacheFile, JsonObject cache)
    {
        try
        {
            File.WriteAllText(cacheFile, cache.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 覚えられなくても次は引き直すだけ（MCP サーバーも同じ）
        }
    }
}
