using System.Net.Http;
using System.Net.Http.Headers;
using sk0ya.Loomo.App.ViewModels;

namespace sk0ya.Loomo.App.Services;

/// <summary>PR のスレッドを読むための Azure DevOps への接続（§42）。Work Items と同じ接続（設定・PAT の候補）を使う。</summary>
internal static class AzureCommentConnection
{
    /// <summary>設定が無い・繋がらないなら null（印を出さない・手元で開けないだけ）。</summary>
    public static async Task<(AzureDevOpsWorkItemClient Client, AuthenticationHeaderValue Auth)?> ConnectAsync(
        WorkItemsViewModel? workItems, CancellationToken cancellationToken)
    {
        if (workItems is null)
            return null;
        try
        {
            var connection = await workItems.ConnectAsync(cancellationToken);
            return (workItems.Client, connection.Auth);
        }
        catch (Exception ex) when (ex is AzureDevOpsException or InvalidOperationException or HttpRequestException)
        {
            return null;
        }
    }
}
