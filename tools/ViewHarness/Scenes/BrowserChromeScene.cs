using System.IO;
using System.Reflection;
using System.Windows;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.App.Views;

namespace ViewHarness.Scenes;

/// <summary>Browser ペインの上の帯（§21.5.1）：広い幅と、ボタンを「⋯」へまとめる狭い幅。押しても何も起きない。</summary>
public sealed class BrowserChromeScene : IScene
{
    private const string Url = "https://github.com/sample-organization/sample-repository/pull/1234";

    public string Name => "browser-chrome";
    public string Description => "Browser ペインの上の帯：広い幅・狭い幅（「⋯」へまとめる）・最小幅";
    public Size Size => new(760, 140);

    /// <summary>何もしない受け手（帯の作り手が internal なので、型は名前で取る）。</summary>
    public class NoHost : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? method, object?[]? args) => null;
    }

    public FrameworkElement Build()
    {
        var ctor = typeof(BrowserPaneChromeView).GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic).Single();
        var host = DispatchProxy.Create(ctor.GetParameters()[0].ParameterType, typeof(NoHost));
        var view = (BrowserPaneChromeView)ctor.Invoke([host]);
        var store = new BrowserLibraryStore(Path.Combine(Path.GetTempPath(), "loomo-view-harness", Guid.NewGuid().ToString("N"), "browser.json"));
        view.DataContext = new { Browser = new BrowserViewModel(store), Tabs = new TabsViewModel() };
        return view;
    }

    public IEnumerable<SceneStep> Steps(FrameworkElement root)
    {
        var address = (System.Windows.Controls.TextBox)root.FindName("BrowserAddressBox");
        return
        [
            new SceneStep("url", () => address.Text = Url),
            new SceneStep("narrow", () => { root.Width = 385; root.HorizontalAlignment = HorizontalAlignment.Left; }),
            new SceneStep("narrow-empty", () => address.Text = ""),
            new SceneStep("minimum", () => { address.Text = Url; root.Width = 260; }),
        ];
    }
}
