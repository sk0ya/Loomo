using System.Windows;
using System.Windows.Controls;
using sk0ya.Loomo.App.Layout;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.App.Views;

namespace ViewHarness.Scenes;

/// <summary>タイル表示の見本（§24.131）。実物の <see cref="TabTilePreviewView"/> を、文字のある地の上に重ねる。</summary>
public sealed class TabTileScene : IScene
{
    private TabTilePreviewView _view = null!;   // 中の部品がリソースを要るので Build で作る

    public string Name => "tab-tile";
    public string Description => "タイル表示の見本（2・3・4 個、種類の混在、長い名前、狭い場所）";
    public Size Size => new(900, 520);

    public FrameworkElement Build()
    {
        _view = new TabTilePreviewView();
        var room = new TextBlock { Text = string.Join("\n", Enumerable.Repeat("PS C:\\Projects\\Loomo> dotnet build", 16)), Margin = new Thickness(12) };
        room.SetResourceReference(TextBlock.ForegroundProperty, "Fg");
        room.SetResourceReference(TextBlock.FontSizeProperty, "Fs14");
        var root = new Grid();
        root.SetResourceReference(Panel.BackgroundProperty, "Bg");
        root.Children.Add(room);
        root.Children.Add(_view);
        Show(new Rect(0, 34, 900, 486), PaneKind.Terminal, PaneKind.Terminal, PaneKind.Terminal);
        return root;
    }

    private static readonly string[] Titles = ["Loomo の使いやすさ", "とても長い名前のターミナルのタブで見出しが区画の幅に収まらないもの、まだまだ続く名前", "Denpa の地図を作る", "PowerShell"];

    private void Show(Rect area, params PaneKind[] panes)
    {
        var tabs = panes.Select((pane, at) => new TabTileTab(Guid.NewGuid(), pane, Titles[at])).ToList();
        _view.Open(new TabTilePreview(tabs, TabTilePlan.Choices(tabs), choice =>
            choice.Whole.Arrange(area, 6).OrderBy(entry => entry.Index).Select(entry => entry.Rect).ToList()));
    }

    public IEnumerable<SceneStep> Steps(FrameworkElement root) =>
    [
        new SceneStep("two", () => Show(new Rect(0, 34, 900, 486), PaneKind.Editor, PaneKind.Editor)),
        new SceneStep("four", () => Show(new Rect(0, 34, 900, 486), PaneKind.Browser, PaneKind.Browser, PaneKind.Browser, PaneKind.Browser)),
        new SceneStep("mixed", () => Show(new Rect(0, 0, 900, 520), PaneKind.Terminal, PaneKind.Editor, PaneKind.Browser)),
        new SceneStep("narrow", () => Show(new Rect(560, 200, 340, 320), PaneKind.Terminal, PaneKind.Terminal)),
    ];
}
