using System.IO;
using System.Windows;
using System.Windows.Controls;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.App.Views;
using sk0ya.Loomo.Core.Abstractions;
using sk0ya.Loomo.Services.Search;
using sk0ya.Loomo.Services;

namespace ViewHarness.Scenes;

/// <summary>部屋の上に重ねる検索の画面（§21.6.4）。一時フォルダーの見本を実際に探す。</summary>
public sealed class SearchScreenScene : IScene
{
    private SearchPanelViewModel _panel = null!;
    private string _root = "";

    public string Name => "search-screen";
    public string Description => "検索の画面（空・結果・置換・詳細・残したタブ・ほかのワークスペース・一致なし）";
    public Size Size => new(560, 520);

    public FrameworkElement Build()
    {
        // 検索の続きが画面のスレッドへ戻るようにする（本体では WPF が用意している）。
        SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext());
        _root = Path.Combine(Path.GetTempPath(), "loomo-viewharness-search");
        Directory.CreateDirectory(Path.Combine(_root, "src"));
        File.WriteAllText(Path.Combine(_root, "src", "PaneVisibility.cs"), "class PaneVisibility\n{\n    // PaneVisibility は面の出し入れを持つ\n}\n");
        File.WriteAllText(Path.Combine(_root, "README.md"), "PaneVisibility を使う、とても長い説明の行がここに入って、画面の右端で切れるはずの一致\n");
        var workspace = new WorkspaceService();
        workspace.OpenFolder(_root);
        var mapper = new SearchResultTreeMapper();
        _panel = new SearchPanelViewModel(workspace, new SearchPanelQuery(new WorkspaceSearchService(workspace), mapper), mapper);
        var view = new SearchPanelView { DataContext = _panel };
        var border = new Border { Child = view, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Padding = new Thickness(2, 4, 2, 4) };
        border.SetResourceReference(Border.BackgroundProperty, "Panel");
        border.SetResourceReference(Border.BorderBrushProperty, "Accent");
        return border;
    }

    private static void Wait(Func<bool> done)
    {
        var until = DateTime.UtcNow.AddSeconds(10);
        while (!done() && DateTime.UtcNow < until)
        {
            var frame = new System.Windows.Threading.DispatcherFrame();
            _ = Task.Delay(20).ContinueWith(_ => frame.Continue = false);
            System.Windows.Threading.Dispatcher.PushFrame(frame);
        }
    }

    private void WaitForResults()
    {
        Wait(() => _panel.IsBusy);
        Wait(() => !_panel.IsBusy);
    }

    private void Search(string text)
    {
        SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext());
        _panel.Query = text;
        WaitForResults();
    }

    public IEnumerable<SceneStep> Steps(FrameworkElement root) =>
    [
        new SceneStep("results", () => Search("PaneVisibility")),
        new SceneStep("replace-details", () => { _panel.IsReplaceVisible = true; _panel.IsAdvancedVisible = true; }),
        new SceneStep("tabs", () =>
        {
            (_panel.IsReplaceVisible, _panel.IsAdvancedVisible) = (false, false);
            foreach (var text in new[] { "PaneVisibility", "class", "長い説明の行がここに入って、画面の右端で切れる", "README", "面の出し入れ" })
            {
                Search(text);
                _panel.PinResults();
            }
        }),
        new SceneStep("tab", () => _panel.ActiveTab = _panel.PinnedTabs[0]),
        new SceneStep("all", () =>
        {
            foreach (var tab in _panel.PinnedTabs.ToList())
                _panel.CloseTab(tab.Id);
            SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext());
            _panel.SearchText("PaneVisibility", new SearchPlace("すべてのワークスペース", [new SearchTarget("とても長い名前のワークスペース", _root, [_root])]));
            WaitForResults();
        }),
        new SceneStep("none", () => { _panel.Place = null; Search("見つからない語"); }),
    ];
}

/// <summary>箱の検索欄の下に出る候補。</summary>
public sealed class SearchSuggestionsScene : IScene
{
    private SearchSuggestionsView _view = null!;

    public string Name => "search-suggestions";
    public string Description => "検索欄の候補（ファイルと中身・選択中・ほかのワークスペースと長い名前・一致なし）";
    public Size Size => new(560, 470);

    public FrameworkElement Build()
    {
        _view = new SearchSuggestionsView { VerticalAlignment = VerticalAlignment.Top };
        _view.Show("PaneVis",
        [
            new("a", 0, 0, "PaneVisibility.cs", "src/Loomo.App.Logic/Layout", null),
            new("b", 0, 0, "PaneVisibilityPresentation.cs", "src/Loomo.App.Logic/Services/Layout/とても/深い/フォルダー", null),
            new("c", 88, 1, "private readonly PaneVisibility _visibility;", "ShellWindow.xaml.cs:88", null),
            new("d", 142, 1, "return new PaneVisibility(kind);", "DockLayout.cs:142", null),
        ]);
        return _view;
    }

    public IEnumerable<SceneStep> Steps(FrameworkElement root) =>
    [
        new SceneStep("selected", () => { _view.Move(1); _view.Move(1); _view.Move(1); }),
        new SceneStep("other-workspaces", () => _view.Show("PaneVis",
        [
            new("a", 0, 0, "PaneVisibility.cs", "とても長い名前のワークスペース › src/Loomo.App.Logic/Layout", "w"),
            new("c", 88, 1, "…if (PaneVisibility.とても長い行がここに入って、右端まで届いて切れるはずの一致の行です。まだまだ続きます。", "Editor › ShellWindow.xaml.cs:88", "w"),
            .. Enumerable.Range(1, 7).Select(i => new SearchSuggestion("d" + i, i, 1, "return new PaneVisibility(kind);", $"Editor › DockLayout.cs:{i}", "w")),
        ])),
        new SceneStep("none", () => _view.Show("zzz", [])),
    ];
}
