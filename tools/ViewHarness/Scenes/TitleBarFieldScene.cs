using System.Windows;
using System.Windows.Controls;
using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.App.Views;
using sk0ya.Loomo.Core.Settings;

namespace ViewHarness.Scenes;

/// <summary>設定「タイトルバー」（本物の <see cref="SettingsView"/> と <see cref="TitleBarFieldView"/>）：既定・動かして外した・
/// 引きずっている途中・全部外した・全部片側。引きずりは実物のマウスが要るので、出る部品だけを同じ場所に置いて撮る。保存はしない。</summary>
public sealed class TitleBarFieldScene : IScene
{
    private readonly TitleBarViewModel _vm = new(new LoomoSettings());

    public string Name => "title-bar-field";
    public string Description => "設定のタイトルバー：既定・動かして外した・引きずり中・全部外した・片側に全部";
    public Size Size => new(820, 620);

    private sealed record Owner(TitleBarViewModel TitleBar)
    {
        public SettingsCategory SettingsCategory { get; set; } = SettingsCategory.TitleBar;
    }

    public FrameworkElement Build() => new SettingsView { DataContext = new Owner(_vm) };

    public IEnumerable<SceneStep> Steps(FrameworkElement root)
    {
        yield return new SceneStep("moved", () =>
        {
            _vm.Place("workitems", right: true, before: "search");
            Show("tile", false);
        });
        yield return new SceneStep("dragging", () => Drag(root, Visibility.Visible));
        yield return new SceneStep("none", () =>
        {
            Drag(root, Visibility.Collapsed);
            foreach (var item in _vm.Items) item.IsShown = false;
        });
        yield return new SceneStep("all-left", () =>
        {
            foreach (var item in _vm.Items) _vm.Place(item.Id, right: false, before: null);
        });
    }

    private void Show(string id, bool shown) => _vm.Items.First(i => i.Id == id).IsShown = shown;

    private void Drag(DependencyObject root, Visibility visibility)
    {
        var field = Find(root)!;
        var ghost = (FrameworkElement)field.FindName("Ghost");
        var mark = (FrameworkElement)field.FindName("InsertMark");
        ghost.DataContext = _vm.Items.First(i => i.Id == "tile");
        ghost.Visibility = mark.Visibility = visibility;
        mark.Height = 30;
        (double x, double y) = (190, 40);
        Canvas.SetLeft(mark, 74); Canvas.SetTop(mark, y);
        Canvas.SetLeft(ghost, x); Canvas.SetTop(ghost, y + 30);
    }

    private static TitleBarFieldView? Find(DependencyObject at)
    {
        if (at is TitleBarFieldView view) return view;
        for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(at); i++)
            if (Find(System.Windows.Media.VisualTreeHelper.GetChild(at, i)) is { } found) return found;
        return null;
    }
}
