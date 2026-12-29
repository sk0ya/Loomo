using System.Windows;
using System.Windows.Controls;
using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.App.Views;
using sk0ya.Loomo.Services.ClaudeCode;

namespace ViewHarness.Scenes;

/// <summary>
/// ターミナルの右上に出る「Claude が変更しました」の札（§15.4）。実物の <see cref="ClaudeChangesNoticeView"/> と
/// <see cref="ClaudeChangesNoticeViewModel"/> を、ターミナルの大きさの枠の右上に置いて撮る：コミットあり・まだコミットなし・
/// ワークツリー 1 つ（ブランチ付き）・長いワークツリー名（折り返し）・コミット前のリポジトリ・閉じた（2026-11-28）。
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

    /// <summary>場所ごとの数（この会話のファイル・全体）。ほかの変更の無い場所は全体を省いてよい。</summary>
    private static Dictionary<string, ClaudeFileCounts> Counts(params (string Root, int Session, int Total)[] counts)
        => counts.ToDictionary(c => c.Root, c => new ClaudeFileCounts(c.Session, Math.Max(c.Session, c.Total)), StringComparer.OrdinalIgnoreCase);

    public FrameworkElement Build()
    {
        _vm.ShowFor(_tab);
        _vm.Post(_tab, new ClaudeWorkPlaces([Scope(@"C:\Projects\Loomo", "Loomo", false, 3)], []), Counts((@"C:\Projects\Loomo", 7, 7)));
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
            new ClaudeWorkPlaces([Scope(@"C:\Projects\Loomo", "Loomo", false, 0, "feature/diff-commit-picker")], []), Counts((@"C:\Projects\Loomo", 2, 2)))),
        // 同じリポジトリでほかのタブの Claude・人の手も変えている：この会話の数と分けて「ほかの変更」を添える。
        new SceneStep("other-changes", () => _vm.Post(_tab,
            new ClaudeWorkPlaces([Scope(@"C:\Projects\Loomo", "Loomo", false, 1)], []), Counts((@"C:\Projects\Loomo", 3, 11)))),
        // この会話のファイルはもう残っていない（書いて戻した・Bash だけ）が、ほかの変更はある。
        new SceneStep("only-other", () => _vm.Post(_tab,
            new ClaudeWorkPlaces([Scope(@"C:\Projects\Loomo", "Loomo", false, 0, "feature/diff-commit-picker")], []), Counts((@"C:\Projects\Loomo", 0, 6)))),
        // ワークツリー 1 つ：名前にブランチを添える（どのブランチの変更か分かるように）。見つからない場所（gone-wt）は出さない。
        new SceneStep("single-worktree", () => _vm.Post(_tab,
            new ClaudeWorkPlaces([Scope(@"C:\Work\loomo-wt\fix-diff", "fix-diff", true, 1, "feature/fix-diff-notice"),
                                  Scope(@"C:\Work\gone-wt", "gone-wt", true, 0, missing: true)], []),
            Counts((@"C:\Work\loomo-wt\fix-diff", 4, 4)))),
        new SceneStep("places", () => _vm.Post(_tab, new ClaudeWorkPlaces(
            [
                Scope(@"C:\Work\harness", "harness", false, 0),
                Scope(@"C:\Work\product-b", "product-b", false, 2, "feature/very-long-branch-name-for-the-new-api"),
                Scope(@"C:\Work\product-b-wt\diff-commit-picker-and-terminal-notice", "diff-commit-picker-and-terminal-notice", true, 1),
                Scope(@"C:\Work\gone-wt", "gone-wt", true, 0, missing: true),
                Scope(@"C:\Work\newproj", "newproj", false, 0, unborn: true),
            ], [@"C:\Users\me\notes\memo.md", @"C:\Users\me\notes\todo.md"]),
            Counts((@"C:\Work\harness", 1, 1), (@"C:\Work\product-b", 5, 14), (@"C:\Work\product-b-wt\diff-commit-picker-and-terminal-notice", 12, 12)))),
        new SceneStep("places-viewed", () => _vm.ShowPlaceCommand.Execute(_vm.Places[1])),
        new SceneStep("closed", () => _vm.CloseCommand.Execute(null)),
        // 人が閉じた札は、続けて変えても出ない。ヘッダーの ± で出し直す（次のテーマ・文字サイズの撮影も出た状態から始まる）。
        new SceneStep("closed-then-changed", () => _vm.Post(_tab,
            new ClaudeWorkPlaces([Scope(@"C:\Projects\Loomo", "Loomo", false, 3)], []), Counts((@"C:\Projects\Loomo", 8, 8)))),
        new SceneStep("reopened", () => _vm.ToggleCommand.Execute(null)),
    ];
}
