using System.Windows;
using System.Windows.Controls;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.App.Views;

namespace ViewHarness.Scenes;

/// <summary>箱のタイトルバーの「動いているもの」を開いたところ（§24.54）。部屋は起こさず、見本の一覧と画面を入れる。</summary>
public sealed class RunningBoardScene : IScene
{
    private readonly List<BoxRoom> _rooms = [];
    private RunningBoardViewModel _board = null!;

    public string Name => "running-board";
    public string Description => "動いているもの（選択中・空・長い名前・画面が取れない）";
    public Size Size => new(1010, 520);

    public FrameworkElement Build()
    {
        _rooms.Clear();
        _board = new RunningBoardViewModel(_rooms, _ => { });
        Fill();
        return new Border { Child = new RunningBoardView { DataContext = _board, VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Left }, Padding = new Thickness(8) };
    }

    private static RunningEntry Entry(RunningEntryKind kind, string title, string detail, string group, bool stop, double minutes)
        => new($"{(kind == RunningEntryKind.Claude ? "claude" : "terminal")}:{Guid.NewGuid()}", kind, title, detail, DateTime.UtcNow.AddMinutes(-minutes),
            group == RunningEntries.AttentionGroup ? RunningEntryTone.Attention : group == RunningEntries.SnoozedGroup ? RunningEntryTone.Quiet : RunningEntryTone.Normal, stop, group);

    private void Show(params BoxRoom[] rooms)
    {
        _board.Close();
        _rooms.Clear();
        _rooms.AddRange(rooms);
        _board.Refresh();
    }

    private void Fill()
    {
        Show(
            new BoxRoom
            {
                Label = "Loomo", Attention = 1,
                Running =
                [
                    Entry(RunningEntryKind.Claude, "Claude Code — 設計", "● 承認待ち", RunningEntries.AttentionGroup, false, 3),
                    Entry(RunningEntryKind.Terminal, "dotnet test", "pwsh", RunningEntries.RunningGroup, true, 1.4),
                    Entry(RunningEntryKind.Claude, "Claude Code — 調査", "? 返事待ちかも", RunningEntries.SnoozedGroup, false, 95),
                ],
            },
            new BoxRoom { Label = "Editor", Running = [Entry(RunningEntryKind.Claude, "Claude Code — 修正", "作業中", RunningEntries.RunningGroup, true, 12)] });
        Select(1, "Do you want to proceed?\n❯ 1. Yes\n  2. Yes, and don't ask again\n  3. No");
    }

    private void Select(int row, string? screen)
    {
        var item = (RunningItemViewModel)_board.Rows[row];
        _board.Selected = item;
        _board.Peek = new TerminalPeekViewModel(Guid.NewGuid(), item.Title, () => Task.FromResult(screen), _ => Task.FromResult(true));
        _ = _board.Peek.RefreshAsync();
    }

    public IEnumerable<SceneStep> Steps(FrameworkElement root) =>
    [
        new SceneStep("empty", () => Show()),
        new SceneStep("long", () =>
        {
            Show(new BoxRoom
            {
                Label = "とても長い名前のワークスペースで一覧の幅を使い切ってしまうもの",
                Running = [Entry(RunningEntryKind.Terminal, "dotnet test --filter FullyQualifiedName~Loomo.Tests.RunningBoard", "pwsh · C:\\Projects\\Loomo\\tests\\Loomo.Tests", RunningEntries.RunningGroup, true, 200)],
            });
            Select(1, null);
        }),
    ];
}
