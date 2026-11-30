namespace sk0ya.Loomo.App.Views;

/// <summary>
/// ShellWindow: GitHub の PR／Issue（§24.27）と、ホスティングに依らない PR の扱い（§24.27.1）の配線。
/// 中身は <see cref="GitHubFeature"/>・<see cref="PullRequestRoom"/>。ここは組み立てと、Git ペインのメニューの受け口だけ。
/// </summary>
public partial class ShellWindow
{
    private GitHubFeature? _gitHubFeature;
    private PullRequestRoom? _pullRequestRoom;

    private PullRequestRoom PullRequests => _pullRequestRoom ??= new PullRequestRoom(_git, _vm.GitSession, this);

    private GitHubFeature GitHub => _gitHubFeature ??= new GitHubFeature(
        _vm, _git, _terminal, PullRequests, this, this, this, this, this, this, WorkStart.StartWorkOnTicketAsync);

    private void OnGitHubPullRequestsMenu(object sender, RoutedEventArgs e) => GitHub.OpenPullRequests();

    private void OnGitHubIssuesMenu(object sender, RoutedEventArgs e) => GitHub.OpenIssues();
}