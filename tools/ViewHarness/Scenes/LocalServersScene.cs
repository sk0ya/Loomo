using System.Windows;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.App.Views;

namespace ViewHarness.Scenes;

/// <summary>新しいタブに並べる、動いているローカルのサーバー（§41.15）。</summary>
public sealed class LocalServersScene : IScene
{
    private readonly LocalServerListViewModel _model = new();

    public string Name => "local-servers";
    public string Description => "新しいタブの、動いているローカルのサーバー：3 つ・選択中・長い名前・狭い幅・多い";
    public Size Size => new(560, 200);

    public FrameworkElement Build() => new LocalServerListView(_model);

    public IEnumerable<SceneStep> Steps(FrameworkElement root) =>
    [
        new SceneStep("three", () => _model.Apply([Row(5173, "shop-front  ·  npm run dev"), Row(5199, "docs  ·  python -m http.server"), Row(8765, "前に開いたページ")])),
        new SceneStep("selected", () => _model.Move(1)),
        new SceneStep("long", () => _model.Apply([Row(5173, "とても長い名前のターミナルのタブ  ·  dotnet run --project src/Sample.Web/Sample.Web.csproj --launch-profile https")])),
        new SceneStep("narrow", () => { root.Width = 260; root.HorizontalAlignment = HorizontalAlignment.Left; }),
        new SceneStep("many", () => _model.Apply(Enumerable.Range(0, 12).Select(i => Row(5170 + i, "node")).ToList())),
        new SceneStep("many-last", () => _model.Move(20)),
    ];

    private static LocalServer Row(int port, string detail) => new($"http://localhost:{port}/", $"localhost:{port}", detail);
}
