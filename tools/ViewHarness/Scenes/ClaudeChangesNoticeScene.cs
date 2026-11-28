using System.Windows;
using System.Windows.Controls;
using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.App.Views;
using sk0ya.Loomo.Services.ClaudeCode;

namespace ViewHarness.Scenes;

/// <summary>
/// ターミナルの右上に出る「Claude が変更しました」の札（§15.4）。実物の <see cref="ClaudeChangesNoticeView"/> と
/// <see cref="ClaudeChangesNoticeViewModel"/> を、ターミナルの大きさの枠の右上に置いて撮る：コミットあり・まだコミットなし・
/// 見せられない場所が 1 つだけ・長いワークツリー名（折り返し）・コミット前のリポジトリ・閉じた（2026-11-28）。
/// </summary>
public sealed class ClaudeChangesNoticeScene : IScene
{
    private readonly ClaudeChangesNoticeViewModel _vm = new();
    private readonly Guid _tab = Guid.NewGuid();

    public string Name => "claude-changes-notice";
    public string Description => "ターミナルの札「Claude が変更しました」（コミットあり・なし・長い名前・閉じた）";
    public Size Size => new(760, 440);

    private static ClaudeWorkScope Scope(string root, string label, bool worktree, int commits, string? branch = "main", bool missing = false, bool unborn = false)
        => new(root, "0123456789abcdef0123456789abcdef01234567", label, worktree, commits)
        {
            Branch = branch, Missing = missing || unborn, Unborn = unborn,
            SessionCommits = Enumerable.Range(0, commits).Select(i => $"{i:x40}").ToList(),
        };

    private static Dictionary<string, int> Counts(params (string Root, int Files)[] counts)
        => counts.ToDictionary(c => c.Root, c => c.Files, StringComparer.OrdinalIgnoreCase);

    public FrameworkElement Build()
    {
        _vm.ShowFor(_tab);
        _vm.Post(_tab, new ClaudeWorkPlaces([Scope(@"C:\Projects\Loomo", "Loomo", false, 3)], []), Counts((@"C:\Projects\Loomo", 7)));
        var host = new Grid();
        host.SetResourceReference(Panel.BackgroundProperty, "Bg");
        host.Children.Add(new ClaudeChangesNoticeView
        {
            DataContext = _vm, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 10, 18, 0),
        });
        return host;
    }

    public IEnumerable<SceneStep> Steps(FrameworkElement root) =>
    [
        new SceneStep("no-commits", () => _vm.Post(_tab,
            new ClaudeWorkPlaces([Scope(@"C:\Projects\Loomo", "Loomo", false, 0, "feature/diff-commit-picker")], []), Counts((@"C:\Projects\Loomo", 2)))),
        // 見せられない場所が 1 つだけ（消したワークツリーでコミットしていた）：「差分を見る」は出さず、押せない行で。
        new SceneStep("single-missing", () => _vm.Post(_tab,
            new ClaudeWorkPlaces([Scope(@"C:\Work\gone-wt", "gone-wt", true, 0, missing: true)], []), Counts())),
        new SceneStep("places", () => _vm.Post(_tab, new ClaudeWorkPlaces(
            [
                Scope(@"C:\Work\harness", "harness", false, 0),
                Scope(@"C:\Work\product-b", "product-b", false, 2, "feature/very-long-branch-name-for-the-new-api"),
                Scope(@"C:\Work\product-b-wt\diff-commit-picker-and-terminal-notice", "diff-commit-picker-and-terminal-notice", true, 1),
                Scope(@"C:\Work\gone-wt", "gone-wt", true, 0, missing: true),
                Scope(@"C:\Work\newproj", "newproj", false, 0, unborn: true),
            ], [@"C:\Users\me\notes\memo.md", @"C:\Users\me\notes\todo.md"]),
            Counts((@"C:\Work\harness", 1), (@"C:\Work\product-b", 5), (@"C:\Work\product-b-wt\diff-commit-picker-and-terminal-notice", 12)))),
        new SceneStep("places-viewed", () => _vm.ShowPlaceCommand.Execute(_vm.Places[1])),
        new SceneStep("closed", () => _vm.CloseCommand.Execute(null)),
    ];
}
