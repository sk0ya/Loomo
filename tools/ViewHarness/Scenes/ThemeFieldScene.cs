using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.App.Views;
using sk0ya.Loomo.Core.Settings;
using sk0ya.Loomo.Services.Settings;

namespace ViewHarness.Scenes;

/// <summary>設定「外観」のテーマ欄（本物の <see cref="SettingsView"/> と <see cref="ThemeFieldView"/>）：閉じた状態と、
/// 一覧を開いた・絞り込んだ・当てはまらない状態。設定は一時フォルダーへ書く（%APPDATA% は触らない）。
/// 開くのはエディタの欄（アプリ全体の欄で試すとハーネスが当てたテーマまで変わる）。</summary>
public sealed class ThemeFieldScene : IScene
{
    private AppearanceViewModel? _appearance;
    private ThemeFieldView? _field;
    private Canvas? _overlay;

    public string Name => "theme-field";
    public string Description => "設定のテーマ欄：1 行・一覧を開いた・絞り込み・明色・当てはまらない";
    public Size Size => new(860, 760);

    private sealed record Owner(AppearanceViewModel Appearance)
    {
        public SettingsCategory SettingsCategory { get; set; } = SettingsCategory.Appearance;
    }

    public FrameworkElement Build()
    {
        var store = new SettingsStore(Path.Combine(Path.GetTempPath(), "loomo-vh-theme-field.json"));
        _appearance = new AppearanceViewModel(new LoomoSettings(), store, new ThemeManager(), new UiFontManager());
        _overlay = new Canvas();
        var view = new SettingsView { DataContext = new Owner(_appearance) };
        return new Grid { Children = { view, _overlay } };
    }

    public IEnumerable<SceneStep> Steps(FrameworkElement root)
    {
        var vm = _appearance!.EditorThemeField;
        yield return new SceneStep("open", () =>
        {
            _field = Find(root, vm)!;
            // ポップアップの中身を、本体と同じ位置（行のすぐ下）の重ね板へ移して撮れるようにする。
            var popup = (Popup)_field.FindName("Tiles");
            var row = (FrameworkElement)_field.FindName("Row");
            BindingOperations.ClearBinding(popup, Popup.IsOpenProperty);
            var tiles = (FrameworkElement)popup.Child;
            popup.Child = null;
            tiles.DataContext = vm;
            tiles.Width = _field.ActualWidth;
            var at = row.TranslatePoint(new Point(0, row.ActualHeight), _overlay!);
            Canvas.SetLeft(tiles, at.X);
            Canvas.SetTop(tiles, Math.Min(at.Y, 230));
            _overlay!.Children.Add(tiles);
            vm.IsOpen = true;
        });
        yield return new SceneStep("filter", () => vm.Filter = "tokyo");
        yield return new SceneStep("none", () => vm.Filter = "あてはまらない名前");
        yield return new SceneStep("light", () => { vm.Filter = ""; vm.Tone = ThemeTone.Light; });
    }

    private static ThemeFieldView? Find(DependencyObject at, object vm)
    {
        if (at is ThemeFieldView view && view.DataContext == vm) return view;
        for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(at); i++)
            if (Find(System.Windows.Media.VisualTreeHelper.GetChild(at, i), vm) is { } found) return found;
        return null;
    }
}
