using System.Windows;
using System.Windows.Controls;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.Services;
using sk0ya.Loomo.Services.GitHub;

namespace ViewHarness.Scenes;

/// <summary>§24.115：Git ペインの「進行中の操作」の帯（am・リバート・スカッシュマージ）と、ブランチの行の PR の「競合あり」。
/// ブランチの行は本物の <c>BranchNodeTemplate</c>＋本物の <see cref="BranchTreeNode"/>。帯は <c>GitSessionView</c> の中にあって
/// 単体では組めないので、同じスタイル（ToolbarButton）・同じ色・同じ文言（<see cref="GitStoppedOperationText"/>）で写している。</summary>
public sealed class GitStoppedOperationScene : IScene
{
    private TextBlock? _label;
    private Button? _skip;

    public string Name => "git-stopped-operation";
    public string Description => "Git ペインの止まっている操作の帯（am・リバート・スカッシュマージ）とブランチの PR の「競合あり」";
    public Size Size => new(420, 420);

    public FrameworkElement Build()
    {
        var root = new DockPanel { Background = (System.Windows.Media.Brush)Application.Current.FindResource("Bg") };
        var banner = BuildBanner();
        DockPanel.SetDock(banner, Dock.Top);
        root.Children.Add(banner);

        var pr = new GitHubPullRequest(128, "ログイン画面の文言をそろえる", "alice", "feature/login-copy", "main", false, null,
            "https://github.com/o/r/pull/128", "REVIEW_REQUIRED", GitHubChecksState.Success, false, "CONFLICTING");
        var ok = pr with { Number = 131, HeadRef = "fix/very-long-branch-name-for-the-settings-window-layout", Mergeable = "MERGEABLE" };
        var tree = BranchTreeBuilder.Build([
            new GitBranchInfo("feature/login-copy", false, false, "origin/feature/login-copy"),
            new GitBranchInfo("fix/very-long-branch-name-for-the-settings-window-layout", false, false, null),
            new GitBranchInfo("main", true, false, "origin/main"),
        ]);
        BranchPullRequests.Apply(tree, BranchPullRequests.ByHead([pr, ok]));
        var view = new TreeView
        {
            ItemsSource = tree,
            ItemTemplate = (DataTemplate)Application.Current.FindResource("BranchNodeTemplate"),
            ItemContainerStyle = (Style)Application.Current.FindResource("BranchTreeItem"),
            Background = (System.Windows.Media.Brush)Application.Current.FindResource("Bg"),
            BorderThickness = new Thickness(0),
            Width = 260,   // サイドバーの Git パネルのブランチ一覧の幅に合わせる
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(8),
        };
        foreach (var node in tree) node.IsExpanded = true;
        root.Children.Add(view);
        Show(GitStoppedOperation.ApplyMailbox);
        return root;
    }

    public IEnumerable<SceneStep> Steps(FrameworkElement root) =>
    [
        new SceneStep("revert", () => Show(GitStoppedOperation.Revert)),
        new SceneStep("squash", () => Show(GitStoppedOperation.SquashMerge)),
    ];

    private void Show(GitStoppedOperation operation)
    {
        _label!.Text = GitStoppedOperationText.Label(operation);
        _skip!.Visibility = GitStoppedOperations.CanSkip(operation) ? Visibility.Visible : Visibility.Collapsed;
        _skip.ToolTip = GitStoppedOperationText.SkipToolTip(operation);
    }

    private Border BuildBanner()
    {
        // GitSessionView の ToolbarButton（ビューの中の資源）と同じ中身：FlatButton に余白と Fs12
        var style = new Style(typeof(Button), (Style)Application.Current.FindResource("FlatButton"));
        style.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(8, 3, 8, 3)));
        style.Setters.Add(new Setter(Control.FontSizeProperty, new DynamicResourceExtension("Fs12")));
        Button Make(string text)
        {
            var button = new Button { Content = text, Style = style, Margin = new Thickness(6, 0, 0, 0) };
            DockPanel.SetDock(button, Dock.Right);
            return button;
        }
        var panel = new DockPanel { LastChildFill = true };
        panel.Children.Add(Make("中止"));
        panel.Children.Add(_skip = Make("スキップ"));
        panel.Children.Add(Make("続行"));
        panel.Children.Add(_label = new TextBlock { VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap });
        return new Border
        {
            Margin = new Thickness(8, 4, 8, 4), Padding = new Thickness(8, 6, 8, 6), CornerRadius = new CornerRadius(4),
            Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromArgb(0x33, 0xE5, 0xA2, 0x3B)),
            BorderBrush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromArgb(0xFF, 0xE5, 0xA2, 0x3B)),
            BorderThickness = new Thickness(1),
            Child = panel,
        };
    }
}
