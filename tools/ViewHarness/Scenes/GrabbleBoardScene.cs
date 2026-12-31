using System.IO;
using System.Windows;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.App.Views;
using sk0ya.Loomo.Services.Grabble;

namespace ViewHarness.Scenes;

/// <summary>箱の帯から開く Grabble の窓（§26.11）の見出しと、フォルダーをまだ開いていないときの案内。ページ（WebView2）は撮れない。</summary>
public sealed class GrabbleBoardScene : IScene
{
    public string Name => "grabble-board";
    public string Description => "Grabble の窓：見出しと、フォルダーを開いていないときの案内・最小幅";
    public Size Size => new(640, 420);

    public FrameworkElement Build()
    {
        var store = new GrabbleStateStore(Path.Combine(Path.GetTempPath(), "loomo-viewharness-grabble"));
        var view = new GrabbleBoardView(new GrabbleFeature(store, (_, _, _) => Task.FromResult(GrabbleClaudeResult.Fail("見本"))));
        view.SetWorkspace(null);
        return view;
    }

    public IEnumerable<SceneStep> Steps(FrameworkElement root) =>
    [
        new SceneStep("narrow", () => { root.Width = 412; root.HorizontalAlignment = HorizontalAlignment.Left; }),
    ];
}
