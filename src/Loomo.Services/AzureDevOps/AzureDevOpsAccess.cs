using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;
using sk0ya.Loomo.Core.Settings;
using sk0ya.Loomo.Services.Settings;

namespace sk0ya.Loomo.Services;

/// <summary>PR を部屋の中で扱う（§24.27.1）ための接続：Work Items と同じ設定・同じ PAT。</summary>
public sealed record AzureDevOpsConnection(
    string OrganizationUrl, IReadOnlyList<AzureDevOpsPrTarget> Targets, AuthenticationHeaderValue Auth);

/// <summary>読めた一覧と、そのときのつなぎ方。</summary>
/// <param name="Warning">一覧は出せるが足りないもの（PR が取れなかった理由）。</param>
public sealed record MyWorkItems(string OrganizationUrl, AuthenticationHeaderValue Auth,
    IReadOnlyList<WorkItemListEntry> Entries, string Summary, string Warning);

/// <summary>設定と認証を選んで Azure DevOps を読む。
/// <para>認証は<b>職場のアカウントでのサインイン</b>（<see cref="AzureDevOpsSignIn"/>：Azure DevOps MCP サーバーと同じ MSAL）が先。
/// サインインしていなければ予備として PAT（環境変数 ADO_PAT → 資格情報マネージャー ADO_PAT、<see cref="AzureDevOpsPatStore"/>）を読む。</para></summary>
public sealed class AzureDevOpsAccess(LoomoSettings loomo, SettingsStore store,
    AzureDevOpsPatStore pats, AzureDevOpsSignIn signIn, AzureDevOpsWorkItemClient client)
{
    private readonly AzureDevOpsSettings _settings = loomo.AzureDevOps;
    private TaskAzureSettings? _taskAzure;

    /// <summary>前回受け付けられた PAT の取得元。</summary>
    private string? _workingPatSource;

    /// <summary>最後の照会で試して、まだ受け付けられていない認証（失敗の説明に出す）。</summary>
    private readonly List<PatCandidate> _tried = [];

    /// <summary>認証までは進んだか（進んでいなければ、TaskAzure との違いを言っても役に立たない）。</summary>
    private bool _reached;

    /// <summary>一度でも読みに行った（それまではサインインの帯を出さない）。</summary>
    public bool SignInChecked { get; private set; }

    /// <summary>サインインのトークンで 401 などが返った（別のテナント・権限なし）。</summary>
    public bool SignInRejected { get; private set; }

    /// <summary>最後に読めたのが PAT の予備だった。</summary>
    public bool UsingPat { get; private set; }

    public string OrganizationUrl => AzureDevOpsWorkItemClient.NormalizeOrganizationUrl(_settings.OrganizationUrl);

    public string Project => _settings.Project.Trim();

    public async Task SignInAsync(IntPtr owner)
    {
        await signIn.SignInAsync(OrganizationUrl, owner, CancellationToken.None).ConfigureAwait(false);
        SignInRejected = false;
    }

    public async Task SignOutAsync()
    {
        await signIn.SignOutAsync().ConfigureAwait(false);
        SignInRejected = false;
    }

    /// <summary>Loomo 側が未設定なら、TaskAzure の設定（組織 URL・プロジェクト・PR 対象）をそのまま取り込む。取り込んだら true。</summary>
    public bool ImportFromTaskAzure()
    {
        _taskAzure = TaskAzureSettings.TryLoad();
        if (_taskAzure is null || (_settings.OrganizationUrl.Trim().Length > 0 && Project.Length > 0)) return false;
        Save(_taskAzure.OrganizationUrl, _taskAzure.Project, _settings.PrTargets.Count > 0
            ? null : _taskAzure.PrTargets.Select(t => (t.Project, t.Repository)));
        return true;
    }

    /// <summary>設定を書き換えて保存する。<paramref name="targets"/> が null なら PR 対象はそのまま。</summary>
    public void Save(string organizationUrl, string project, IEnumerable<(string Project, string Repository)>? targets)
        => SettingsStore.Change(store, loomo, _ =>
        {
            _settings.OrganizationUrl = organizationUrl;
            _settings.Project = project;
            if (targets is null) return;
            _settings.PrTargets.Clear();
            _settings.PrTargets.AddRange(targets.Select(t => new AzureDevOpsPrTargetSettings { Project = t.Project, Repository = t.Repository }));
        });

    /// <summary>
    /// PR 用の接続を作る。Work Items の一覧と同じ設定（TaskAzure から取り込んだものを含む）・同じ認証を使う。
    /// 読むだけの照会にしか使わない（書き込み口は持たない）。
    /// 設定や PAT が足りなければ、何を足せばよいかを <see cref="AzureDevOpsException"/> の文言にして投げる。
    /// </summary>
    public async Task<AzureDevOpsConnection> ConnectAsync(CancellationToken token)
    {
        ImportFromTaskAzure();
        var organizationUrl = OrganizationUrl;
        if (organizationUrl.Length == 0)
            throw new AzureDevOpsException("組織 URL が設定されていません（タイトルバーの Work Items の設定、または TaskAzure の設定）。");
        var targets = _settings.PrTargets
            .Where(t => t.Project.Trim().Length > 0 && t.Repository.Trim().Length > 0)
            .Select(t => new AzureDevOpsPrTarget(t.Project.Trim(), t.Repository.Trim())).ToList();
        if (targets.Count == 0)
            throw new AzureDevOpsException("PR を引くリポジトリ（PR 対象）が設定されていません。タイトルバーの Work Items の設定で足してください。");
        var (_, auth) = await AuthenticateAsync(
            header => client.GetCurrentUserIdAsync(organizationUrl, header, token), organizationUrl, token).ConfigureAwait(false);
        return new AzureDevOpsConnection(organizationUrl, targets, auth);
    }

    /// <summary>自分の Work Item と進行中の PR を読む。PR や親が取れなくても一覧は返す。</summary>
    public async Task<MyWorkItems> ReadMineAsync(CancellationToken token)
    {
        var (organizationUrl, project) = (OrganizationUrl, Project);
        var (items, auth) = await AuthenticateAsync(
            header => client.GetMyWorkItemsAsync(organizationUrl, project, header, token), organizationUrl, token).ConfigureAwait(false);

        var targets = _settings.PrTargets.Select(t => new AzureDevOpsPrTarget(t.Project, t.Repository)).ToList();
        var pullsTask = ReadPullRequestsAsync(organizationUrl, targets, auth, token);
        // 自分の Task の親（Story など）が自分の担当でなくても、見出しとして取ってくる。
        var ids = items.Select(i => i.Id).ToHashSet();
        var missingParents = items.Select(i => i.ParentId).Where(id => id != 0 && !ids.Contains(id)).Distinct().ToList();
        IReadOnlyList<AzureDevOpsWorkItem> parents = [];
        if (missingParents.Count > 0)
        {
            try { parents = await client.GetWorkItemsByIdsAsync(organizationUrl, project, missingParents, auth, token).ConfigureAwait(false); }
            catch (Exception ex) when (ex is not OperationCanceledException) { /* 親が取れなくても一覧は出す */ }
        }
        var (pulls, warning) = await pullsTask.ConfigureAwait(false);
        var pullPart = targets.Count > 0 ? $" ・ PR {pulls.Count} 件" : "";
        return new MyWorkItems(organizationUrl, auth, WorkItemList.Build(WorkItemTree.Arrange(items, parents), pulls),
            $"{items.Count} 件{pullPart} ・ 更新 {DateTime.Now:HH:mm}", warning);
    }

    /// <summary>失敗を人に見せる文にする。TaskAzure（動いている方）と値が違えばそれも言う——写し間違いがいちばん見つけにくい。</summary>
    public string Explain(Exception ex)
    {
        var message = ex switch
        {
            TaskCanceledException => "Azure DevOps への接続がタイムアウトしました。",
            AzureDevOpsException { IsAuthentication: true } when _tried.Count > 0
                => $"{ex.Message}\n試したもの: {string.Join("、", _tried.Select(c => c.Source))}",
            _ => ex.Message,
        };
        if (_taskAzure is null || !_reached) return message;
        var differences = new List<string>();
        var theirs = AzureDevOpsWorkItemClient.NormalizeOrganizationUrl(_taskAzure.OrganizationUrl);
        if (!string.Equals(theirs, OrganizationUrl, StringComparison.OrdinalIgnoreCase))
            differences.Add($"組織 URL（TaskAzure: {theirs}）");
        if (!string.Equals(_taskAzure.Project, Project, StringComparison.Ordinal))
            differences.Add($"プロジェクト（TaskAzure: {_taskAzure.Project}）");
        return differences.Count == 0 ? message : $"{message}\nTaskAzure の設定と違います: {string.Join("、", differences)}";
    }

    /// <summary>
    /// 認証を順に試して読む：サインインできていればそのトークンだけ。していなければ PAT の候補（前回受け付けられたものを先）。
    /// 受け付けられなかった（203 のサインイン画面・401）ときだけ次へ進み、最後の失敗はそのまま投げる。
    /// 起動時に握った古い環境変数が、TaskAzure の使っている今の PAT を隠していることがあるので 1 つに決め打ちしない。
    /// </summary>
    private async Task<(T Value, AuthenticationHeaderValue Auth)> AuthenticateAsync<T>(
        Func<AuthenticationHeaderValue, Task<T>> read, string organizationUrl, CancellationToken token)
    {
        _tried.Clear();
        _reached = false;
        SignInChecked = true;
        var candidates = await signIn.TryGetHeaderSilentAsync(organizationUrl, token).ConfigureAwait(false) is { } bearer
            ? [new PatCandidate(bearer.Parameter ?? "", "サインイン " + signIn.Account, bearer)]
            : pats.FindCandidates(_taskAzure?.PatEnvVarName).OrderBy(c => c.Source == _workingPatSource ? 0 : 1).ToList();
        if (candidates.Count == 0)
        {
            var name = _taskAzure?.PatEnvVarName ?? AzureDevOpsPatStore.EnvironmentVariable;
            throw new AzureDevOpsException($"サインインしていません。上の「Microsoft アカウントでサインイン」を押してください（PAT で読むなら環境変数 {name} か Windows 資格情報マネージャーの {name}）。");
        }
        _reached = true;
        foreach (var candidate in candidates)
        {
            _tried.Add(candidate);
            var signedIn = candidate.Header is not null;
            var auth = candidate.Header ?? AzureDevOpsPatStore.CreateHeader(candidate.Pat);
            try
            {
                var value = await read(auth).ConfigureAwait(false);
                _tried.Clear();
                UsingPat = !signedIn;
                if (signedIn) SignInRejected = false;
                else _workingPatSource = candidate.Source;
                return (value, auth);
            }
            catch (AzureDevOpsException ex) when (ex.IsAuthentication)
            {
                SignInRejected |= signedIn;
                if (candidate == candidates[^1]) throw;
            }
        }
        throw new InvalidOperationException();   // ループの最後は必ず投げるか返す
    }

    /// <summary>PR を引く（TaskAzure と同じ：設定した PR 対象ごと）。失敗しても Work Item は出したいので、例外にせず一言にして返す。</summary>
    private async Task<(IReadOnlyList<AzureDevOpsPullRequest> Pulls, string Warning)> ReadPullRequestsAsync(
        string organizationUrl, IReadOnlyList<AzureDevOpsPrTarget> targets, AuthenticationHeaderValue auth, CancellationToken token)
    {
        try { return (await client.GetMyPullRequestsAsync(organizationUrl, targets, auth, token).ConfigureAwait(false), ""); }
        catch (Exception ex) when (ex is not OperationCanceledException) { return ([], $"PR を取得できませんでした: {ex.Message}"); }
    }
}
