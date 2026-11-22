using System;
using System.IO;
using System.Linq;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Identity.Client;
using Microsoft.Identity.Client.Broker;
using Microsoft.Identity.Client.Extensions.Msal;

namespace sk0ya.Loomo.Services;

/// <summary>
/// Azure DevOps へ職場のアカウントでサインインする（Entra ID のトークン）。<b>公式の Azure DevOps MCP サーバー
/// （microsoft/azure-devops-mcp の <c>src/oauth.ts</c>）と同じ形</b>：同じクライアント ID・<c>common</c> の入口・
/// Azure DevOps のスコープ。Windows のアカウント（WAM）が使えればそれで入り、だめならブラウザでサインインする。
/// <para>PAT は人が作って置き直すもので、古い値が混ざったり期限が切れたりすると一覧が黙って止まった。トークンは MSAL が裏で
/// 取り直すので、一度サインインすれば起動し直しても・長く起動していても通る。</para>
/// <para>トークンの置き場は <c>%LOCALAPPDATA%/Loomo/azure-devops/msal.cache</c>（Extensions.Msal が DPAPI で暗号化する）。
/// WAM で入ったものは Windows 側が持つ。どちらもユーザーの設定・リポジトリには書かない。</para>
/// <para>Azure DevOps Server（オンプレ）には使えない（MCP サーバーも同じ）。その場合は PAT の予備で動く。</para>
/// </summary>
public sealed class AzureDevOpsSignIn
{
    /// <summary>Azure DevOps MCP サーバーのクライアント ID（oauth.ts の clientId）。</summary>
    private const string ClientId = "0d50963b-7bb9-4fe7-94c7-a99af00b5136";

    private const string Authority = "https://login.microsoftonline.com/common";

    /// <summary>Azure DevOps のリソース（oauth.ts の azureDevOpsScopes）。</summary>
    private static readonly string[] Scopes = ["499b84ac-1321-427f-aa17-267ca6975798/.default"];

    private readonly string _cacheDirectory;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private IPublicClientApplication? _broker;
    private IPublicClientApplication? _browser;
    private bool _brokerUnavailable;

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
    /// </summary>
    public async Task<AuthenticationHeaderValue?> TryGetHeaderSilentAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            foreach (var app in await ApplicationsAsync().ConfigureAwait(false))
            {
                var account = (await app.GetAccountsAsync().ConfigureAwait(false)).FirstOrDefault();
                if (account is null) continue;
                try
                {
                    var result = await app.AcquireTokenSilent(Scopes, account).ExecuteAsync(cancellationToken).ConfigureAwait(false);
                    return Accept(result);
                }
                catch (MsalUiRequiredException)
                {
                    // 画面を出さないと取れない：サインインし直してもらう
                }
                catch (MsalException)
                {
                    // WAM が動かない・ネットワーク：次の入口（ブラウザで入った分）を見る
                }
            }
            SetAccount("");
            return null;
        }
        finally { _gate.Release(); }
    }

    /// <summary>
    /// サインインの画面を出す（WAM のアカウント選択、だめならブラウザ）。<paramref name="parentWindow"/> は
    /// 画面を手前に出す親の窓（UI スレッドで取ったハンドル）。取り消した・失敗したら <see cref="AzureDevOpsException"/>（文言は人に見せる一言）。
    /// </summary>
    public async Task<AuthenticationHeaderValue> SignInAsync(IntPtr parentWindow, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            await ApplicationsAsync();
            if (_broker is not null && !_brokerUnavailable)
            {
                try
                {
                    var result = await _broker.AcquireTokenInteractive(Scopes)
                        .WithParentActivityOrWindow(parentWindow)
                        .WithPrompt(Prompt.SelectAccount)
                        .ExecuteAsync(cancellationToken);
                    return Accept(result);
                }
                catch (MsalException ex) when (IsCanceled(ex))
                {
                    throw new AzureDevOpsException("サインインを取り消しました。");
                }
                catch (MsalException)
                {
                    // WAM で入れない環境（ポリシー・古い Windows など）：ブラウザへ
                    _brokerUnavailable = true;
                }
            }
            try
            {
                var result = await _browser!.AcquireTokenInteractive(Scopes)
                    .WithParentActivityOrWindow(parentWindow)
                    .WithPrompt(Prompt.SelectAccount)
                    .WithUseEmbeddedWebView(false)
                    .ExecuteAsync(cancellationToken);
                return Accept(result);
            }
            catch (MsalException ex) when (IsCanceled(ex))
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

    /// <summary>サインアウト（覚えているアカウントを Loomo から外す。Windows のアカウントそのものは消さない）。</summary>
    public async Task SignOutAsync()
    {
        await _gate.WaitAsync();
        try
        {
            foreach (var app in await ApplicationsAsync())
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

    private static bool IsCanceled(MsalException ex)
        => ex.ErrorCode is MsalError.AuthenticationCanceledError or "access_denied";

    /// <summary>WAM の入口とブラウザの入口（同じトークンの置き場を使う）。WAM が作れない環境ならブラウザだけ。</summary>
    private async Task<IPublicClientApplication[]> ApplicationsAsync()
    {
        if (_browser is null)
        {
            var helper = await CreateCacheHelperAsync().ConfigureAwait(false);
            try
            {
                _broker = PublicClientApplicationBuilder.Create(ClientId)
                    .WithAuthority(Authority)
                    .WithBroker(new BrokerOptions(BrokerOptions.OperatingSystems.Windows) { Title = "Loomo — Azure DevOps" })
                    .Build();
                helper?.RegisterCache(_broker.UserTokenCache);
            }
            catch (Exception ex) when (ex is MsalException or PlatformNotSupportedException or DllNotFoundException)
            {
                _broker = null;
            }
            _browser = PublicClientApplicationBuilder.Create(ClientId)
                .WithAuthority(Authority)
                .WithRedirectUri("http://localhost")
                .Build();
            helper?.RegisterCache(_browser.UserTokenCache);
        }
        return _broker is null || _brokerUnavailable ? [_browser] : [_broker, _browser];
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
