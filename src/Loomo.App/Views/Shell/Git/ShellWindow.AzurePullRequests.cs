namespace sk0ya.Loomo.App.Views;

/// <summary>ShellWindow: Azure DevOps の PR（§24.27.1）の配線。中身は <see cref="AzurePullRequestsFeature"/>。</summary>
public partial class ShellWindow
{
    private AzurePullRequestsFeature? _azurePullRequests;

    private AzurePullRequestsFeature AzurePullRequests => _azurePullRequests ??= new AzurePullRequestsFeature(
        _vm, _git, _editor, PullRequests, this, this, this, this);
}