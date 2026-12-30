using System.Net.Http;
using System.Net.Http.Headers;
using CommunityToolkit.Mvvm.ComponentModel;
using sk0ya.Loomo.Services;

namespace sk0ya.Loomo.App.ViewModels;

/// <summary>一覧で選んだ課題・PR の中身（右側）。題は選んだ瞬間に出し、残りは読めてから出す。</summary>
public sealed partial class WorkItemDetailViewModel(WorkItemListRowViewModel row) : ObservableObject
{
    public string Title => row.Title;
    public string Label => row.Label;
    public string TypeColor => row.TypeColor;

    [ObservableProperty] private IReadOnlyList<WorkItemFact> _facts = [];
    [ObservableProperty] private IReadOnlyList<WorkItemFact> _sections = [];
    /// <summary>読み込み中・書かれていない、の一言。</summary>
    [ObservableProperty] private string _note = "読み込み中…";
    [ObservableProperty] private string _errorText = "";

    internal void Show(AzureDevOpsItemDetail detail)
    {
        Facts = detail.Facts;
        Sections = detail.Sections;
        Note = detail.Sections.Count == 0 ? "説明もコメントも書かれていません。" : "";
    }

    internal void Fail(string message) => (Note, ErrorText) = ("", message);
}

public sealed partial class WorkItemsViewModel
{
    /// <summary>一覧を最後に読めたときのつなぎ方。中身も同じ相手・同じ認証で読む。</summary>
    private (string OrganizationUrl, AuthenticationHeaderValue Auth)? _reading;
    /// <summary>読めた中身。一覧を取り直すまで使い回す（行を行き来するたびに取りに行かない）。</summary>
    private readonly Dictionary<string, AzureDevOpsItemDetail> _details = new(StringComparer.Ordinal);
    private CancellationTokenSource? _detailLoading;

    /// <summary>中身を出している行。</summary>
    [ObservableProperty] private WorkItemListRowViewModel? _selected;

    /// <summary>選んだ行の中身。何も選んでいなければ null。</summary>
    [ObservableProperty] private WorkItemDetailViewModel? _detail;

    partial void OnSelectedChanged(WorkItemListRowViewModel? oldValue, WorkItemListRowViewModel? newValue)
    {
        if (oldValue is not null) oldValue.IsSelected = false;
        if (newValue is not null) newValue.IsSelected = true;
        // 絞り込みや取り直しで行が作り直されただけなら、読んでいる途中のものを動かさない。
        if (newValue is not null && newValue.Key == oldValue?.Key && Detail is not null)
            return;
        _ = LoadDetailAsync(newValue);
    }

    /// <summary>行を作り直したあと、同じ課題を選び直す。消えていたら最初の行。見せていない間は選ばない。</summary>
    private void Reselect()
    {
        if (!IsShown)
            return;
        var key = Selected?.Key;
        Selected = Items.FirstOrDefault(row => row.CanOpen && row.Key == key) ?? Items.FirstOrDefault(row => row.CanOpen);
    }

    /// <summary>一覧を取り直した：覚えていた中身は古いので、選んでいる行のぶんを読み直す。</summary>
    private void ForgetDetails()
    {
        _details.Clear();
        if (Selected is { } row)
            _ = LoadDetailAsync(row);
    }

    internal async Task LoadDetailAsync(WorkItemListRowViewModel? row)
    {
        _detailLoading?.Cancel();
        if (row is null || _reading is not { } reading)
        {
            Detail = null;
            return;
        }
        // 同じ行の読み直しでは、読めるまで前の中身を出しておく（消してから出し直すとちらつく）。
        var detail = Detail is { ErrorText: "" } shown && shown.Label == row.Label && shown.Title == row.Title ? shown : new WorkItemDetailViewModel(row);
        Detail = detail;
        if (_details.TryGetValue(row.Key, out var known))
        {
            detail.Show(known);
            return;
        }
        var cancel = _detailLoading = new CancellationTokenSource();
        try
        {
            var auth = _signIn.IsSignedIn ? await _signIn.TryGetHeaderSilentAsync(reading.OrganizationUrl, cancel.Token) ?? reading.Auth : reading.Auth;
            var read = await ReadDetailAsync(row, reading.OrganizationUrl, auth, cancel.Token);
            if (cancel.IsCancellationRequested)
                return;
            _details[row.Key] = read;
            detail.Show(read);
        }
        catch (Exception) when (cancel.IsCancellationRequested) { }
        catch (Exception ex) when (ex is AzureDevOpsException or HttpRequestException or TaskCanceledException or InvalidOperationException)
        {
            detail.Fail(ex is TaskCanceledException ? "Azure DevOps への接続がタイムアウトしました。" : ex.Message);
        }
    }

    private async Task<AzureDevOpsItemDetail> ReadDetailAsync(WorkItemListRowViewModel row, string organizationUrl,
        AuthenticationHeaderValue auth, CancellationToken token)
    {
        if (row.Entry.PullRequest is { } pull)
            return AzureDevOpsItemDetailReader.PullRequest(await _client.GetPullRequestDetailAsync(organizationUrl,
                new AzureDevOpsPrTarget(pull.Project, pull.Repository), pull.Id, auth, token));
        var item = row.Entry.WorkItem!;
        var detail = await _client.GetWorkItemDetailAsync(organizationUrl, item.Project, item.Id, auth, token);
        var pulls = _entries.Select(e => e.PullRequest).OfType<AzureDevOpsPullRequest>()
            .Where(p => p.LinkedWorkItemIds.Contains(item.Id)).DistinctBy(p => (p.Project, p.Repository, p.Id)).ToList();
        return pulls.Count == 0 ? detail : detail with
        {
            Facts = [.. detail.Facts, new(AzureDevOpsItemDetailReader.PullRequests, string.Join("\n", pulls.Select(p => $"{p.Id} {p.Title}")))],
        };
    }
}
