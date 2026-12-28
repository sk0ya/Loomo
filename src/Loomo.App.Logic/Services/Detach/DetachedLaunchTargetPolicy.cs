namespace sk0ya.Loomo.App.Services;

/// <summary>切り離したブラウザーの初期URLを選ぶ。</summary>
internal static class DetachedLaunchTargetPolicy
{
    public static string InitialBrowserAddress(string? sourceUrl, string defaultBrowserUrl)
        => sourceUrl ?? defaultBrowserUrl;

    public static string NormalizeBrowserAddress(string address, string defaultBrowserUrl)
        => WorkspaceSessionCoordinator.NormalizeBrowserAddress(address, defaultBrowserUrl);
}
