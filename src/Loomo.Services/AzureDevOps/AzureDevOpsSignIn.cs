using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Identity.Client;
using Microsoft.Identity.Client.Extensions.Msal;

namespace sk0ya.Loomo.Services;

/// <summary>
/// Azure DevOps へ職場のアカウントでサインインする（Entra ID のトークン）。<b>公式の Azure DevOps MCP サーバー
/// （microsoft/azure-devops-mcp の <c>src/oauth.ts</c>・<c>src/org-tenants.ts</c>）と同じ形</b>：同じクライアント ID・
/// <b>組織のテナントの入口</b>（<see cref="AzureDevOpsOrgTenant"/>。分からなければ <c>common</c>）・Azure DevOps のスコープ・
/// 覚えたアカウントで黙って取り、だめなら<b>普段のブラウザでサインインのページを開く</b>（prompt は指定しない）。
/// <para>入口を <c>common</c> 固定にしていたため、ゲストで入っている組織などでは MCP サーバーと違うテナントのトークンになり、
/// 受け付けられなかった（2026-11-23）。入口は組織ごとに引く。</para>
/// <para>MCP サーバーは WAM（Windows のアカウント選択）を先に試すが、msal-node は WAM の対話に窓のハンドルを要し、
/// oauth.ts は渡していないので必ず失敗してブラウザへ倒れる。実際に出るのはブラウザなので、ブラウザだけにした（2026-11-22）。</para>
/// <para>PAT は人が作って置き直すもので、古い値が混ざったり期限が切れたりすると一覧が黙って止まった。トークンは MSAL が裏で
/// 取り直すので、一度サインインすれば起動し直しても・長く起動していても通る。</para>
/// <para>トークンの置き場は <c>%LOCALAPPDATA%/Loomo/azure-devops/msal.cache</c>（Extensions.Msal が DPAPI で暗号化する）。
/// ユーザーの設定・リポジトリには書かない。</para>
/// <para>Azure DevOps Server（オンプレ）には使えない（MCP サーバーも同じ）。その場合は PAT の予備で動く。</para>
/// </summary>
public sealed class AzureDevOpsSignIn
{
    /// <summary>Azure DevOps MCP サーバーのクライアント ID（oauth.ts の clientId）。</summary>
    private const string ClientId = "0d50963b-7bb9-4fe7-94c7-a99af00b5136";

    /// <summary>Azure DevOps のリソース（oauth.ts の azureDevOpsScopes）。</summary>
    private static readonly string[] Scopes = ["499b84ac-1321-427f-aa17-267ca6975798/.default"];

    private readonly string _cacheDirectory;
    private readonly SemaphoreSlim _gate = new(1, 1);
    /// <summary>入口（authority）ごとのアプリ。トークンの置き場は共有する。
    /// <para>初めて使うときに作る：この型は起動時に作られる（Work Items の画面）ので、ここで MSAL の型を new すると
    /// Microsoft.Identity.Client.dll が起動のたびに読み込まれていた（2026-12-18）。</para></summary>
    private Dictionary<string, IPublicClientApplication>? _apps;
    private MsalCacheHelper? _cacheHelper;
    private bool _cacheHelperTried;

    public AzureDevOpsSignIn(string? cacheDirectory = null)
    {
        _cacheDirectory = cacheDirectory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Loomo", "azure-devops");
    }

    /// <summary>サインインしているアカウント（例 <c>someone@contoso.com</c>）。していなければ空。</summary>
    public string Account { get; private set; } = "";

    public bool IsSignedIn => Account.Length > 0;

    /// <summary>サインインの状態が変わった（サインイン・サインアウト・黙って入れなくなった）。どのスレッドでも上がる。</summary>
    public event EventHandler? Changed;

    /// <summary>
    /// 画面を出さずにトークンを取る（前にサインインしていれば、期限が来ても MSAL が取り直す）。
    /// サインインしていない・取り直せない（パスワードの変更・条件付きアクセスなど）なら null。
    /// <paramref name="organizationUrl"/> は読む組織（入口のテナントを決める）。
    /// </summary>
    public async Task<AuthenticationHeaderValue?> TryGetHeaderSilentAsync(string organizationUrl, CancellationToken cancellationToken)
    {
        var authority = await AuthorityAsync(organizationUrl, cancellationToken).ConfigureAwait(false);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var app = await ApplicationAsync(authority).ConfigureAwait(false);
            var account = (await app.GetAccountsAsync().ConfigureAwait(false)).FirstOrDefault();
            if (account is not null)
            {
                try
                {
                    var result = await app.AcquireTokenSilent(Scopes, account).ExecuteAsync(cancellationToken).ConfigureAwait(false);
                    return Accept(result);
                }
                catch (MsalException)
                {
                    // 画面を出さないと取れない・ネットワーク：サインインし直してもらう
                }
            }
            SetAccount("");
            return null;
        }
        finally { _gate.Release(); }
    }

    /// <summary>
    /// 普段のブラウザでサインインのページを開き、戻ってくるのを待つ（oauth.ts の acquireTokenInteractive と同じ）。
    /// <paramref name="parentWindow"/> は今は使わない（ブラウザは別の窓）。取り消した・失敗したら
    /// <see cref="AzureDevOpsException"/>（文言は人に見せる一言）。
    /// </summary>
    public async Task<AuthenticationHeaderValue> SignInAsync(string organizationUrl, IntPtr parentWindow, CancellationToken cancellationToken)
    {
        var authority = await AuthorityAsync(organizationUrl, cancellationToken);
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var app = await ApplicationAsync(authority);
            try
            {
                var result = await app.AcquireTokenInteractive(Scopes)
                    .WithUseEmbeddedWebView(false)
                    .ExecuteAsync(cancellationToken);
                return Accept(result);
            }
            catch (MsalException ex) when (ex.ErrorCode is MsalError.AuthenticationCanceledError or "access_denied")
            {
                throw new AzureDevOpsException("サインインを取り消しました。");
            }
            catch (MsalException ex)
            {
                throw new AzureDevOpsException($"サインインできませんでした: {ex.Message}");
            }
        }
        finally { _gate.Release(); }
    }

    /// <summary>サインアウト（覚えているアカウントを Loomo から外す。ブラウザのサインインそのものは消さない）。</summary>
    public async Task SignOutAsync()
    {
        await _gate.WaitAsync();
        try
        {
            // 置き場は共有なので、どの入口のアプリから外しても全部消える。まだ一つも作っていなければ common で開く。
            var app = _apps?.Values.FirstOrDefault() ?? await ApplicationAsync(AzureDevOpsOrgTenant.AuthorityFor(null));
            foreach (var account in await app.GetAccountsAsync())
            {
                try { await app.RemoveAsync(account); }
                catch (MsalException) { /* 外せなくても次回の確かめで入れなければ同じこと */ }
            }
            SetAccount("");
        }
        finally { _gate.Release(); }
    }

    private AuthenticationHeaderValue Accept(AuthenticationResult result)
    {
        SetAccount(result.Account?.Username ?? "");
        if (Account.Length == 0) SetAccount("（アカウント名なし）");
        return new AuthenticationHeaderValue("Bearer", result.AccessToken);
    }

    private void SetAccount(string account)
    {
        if (account == Account) return;
        Account = account;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>組織の入口（MCP サーバーの index.ts：<c>getOrgTenant(orgName)</c> → <c>new OAuthAuthenticator(tenantId)</c>）。</summary>
    private static async Task<string> AuthorityAsync(string organizationUrl, CancellationToken cancellationToken)
    {
        var organization = AzureDevOpsOrgTenant.OrganizationName(organizationUrl);
        var tenantId = organization is null
            ? null
            : await AzureDevOpsOrgTenant.GetAsync(organization, cancellationToken).ConfigureAwait(false);
        return AzureDevOpsOrgTenant.AuthorityFor(tenantId);
    }

    private async Task<IPublicClientApplication> ApplicationAsync(string authority)
    {
        _apps ??= new(StringComparer.OrdinalIgnoreCase);
        if (_apps.TryGetValue(authority, out var existing)) return existing;
        var app = PublicClientApplicationBuilder.Create(ClientId)
            .WithAuthority(authority)
            .WithRedirectUri("http://localhost")
            .Build();
        if (!_cacheHelperTried)
        {
            _cacheHelperTried = true;
            _cacheHelper = await CreateCacheHelperAsync().ConfigureAwait(false);
        }
        _cacheHelper?.RegisterCache(app.UserTokenCache);
        _apps[authority] = app;
        return app;
    }

    private async Task<MsalCacheHelper?> CreateCacheHelperAsync()
    {
        try
        {
            Directory.CreateDirectory(_cacheDirectory);
            var properties = new StorageCreationPropertiesBuilder("msal.cache", _cacheDirectory).Build();
            return await MsalCacheHelper.CreateAsync(properties).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or MsalCachePersistenceException)
        {
            return null;   // 置き場が作れない：この起動中だけ覚える（次の起動ではサインインし直し）
        }
    }
}
