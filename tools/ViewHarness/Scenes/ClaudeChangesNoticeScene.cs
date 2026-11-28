using System.Windows;
using System.Windows.Controls;
using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.App.Views;
using sk0ya.Loomo.Services.ClaudeCode;

namespace ViewHarness.Scenes;

/// <summary>
/// ターミナルの右上に出る「Claude が変更しました」の札（§15.4）。実物の <see cref="ClaudeChangesNoticeView"/> と
/// <see cref="ClaudeChangesNoticeViewModel"/> を、ターミナルの大きさの枠の右上に置いて撮る：コミットあり・まだコミットなし・
/// 長いワークツリー名（折り返し）・閉じた（2026-11-28）。
/// </summary>
public sealed class ClaudeChangesNoticeScene : IScene
{
    private readonly ClaudeChangesNoticeViewModel _vm = new();
    private readonly Guid _tab = Guid.NewGuid();

    public string Name => "claude-changes-notice";
    public string Description => "ターミナルの札「Claude が変更しました」（コミットあり・なし・長い名前・閉じた）";
    public Size Size => new(760, 260);

    public FrameworkElement Build()
    {
        _vm.ShowFor(_tab);
        _vm.Post(_tab, new ClaudeWorkScope(@"C:\Projects\Loomo", "0123456789abcdef0123456789abcdef01234567", "main", false, 3), 7);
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
            new ClaudeWorkScope(@"C:\Projects\Loomo", "0123456789abcdef0123456789abcdef01234567", "feature/diff-commit-picker", false, 0), 2)),
        new SceneStep("long-worktree", () => _vm.Post(_tab,
            new ClaudeWorkScope(@"C:\Projects\Loomo\.claude\worktrees\x", "0123456789abcdef0123456789abcdef01234567",
                "diff-commit-picker-and-terminal-notice-for-claude-changes", true, 12), 48)),
        new SceneStep("closed", () => _vm.CloseCommand.Execute(null)),
    ];
}
