using System.IO;
using System.Windows;
using System.Windows.Controls;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.App.Views;

namespace ViewHarness.Scenes;

/// <summary>箱の開始画面（<see cref="WorkspaceSwitcherView"/> の IsPage）と、＋で開く同じ一覧。保存は一時フォルダーへ向ける。</summary>
public sealed class StartPageScene : IScene
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "loomo-viewharness-start");
    private WorkspaceListViewModel _list = null!;
    private WorkspaceSwitcherView _view = null!;

    public string Name => "start-page";
    public string Description => "開始画面（一覧・絞り込み・フォルダーの展開・初めて・ポップアップ）";
    public Size Size => new(1100, 520);

    public FrameworkElement Build()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
        _list = NewList("list");
        foreach (var name in new[] { "消えたフォルダー", "Editor", "とても長い名前のワークスペースで一覧の名前の列を使い切ってしまうものがここにある", "Pochi", "Loomo" })
            _list.ActivateFolder(Directory.CreateDirectory(Path.Combine(_root, "projects", name)).FullName);
        Directory.Delete(Path.Combine(_root, "projects", "消えたフォルダー"));
        _list.ForgetActive();
        _list.TogglePinCommand.Execute(_list.Workspaces.First(w => w.Label == "Loomo"));
        _view = new WorkspaceSwitcherView { IsPage = true, DataContext = _list };
        _view.PrepareForOpen();
        var root = new Border { Child = _view };
        root.SetResourceReference(Border.BackgroundProperty, "ActivityBarBg");
        return root;
    }

    private WorkspaceListViewModel NewList(string name)
    {
        var folder = Directory.CreateDirectory(Path.Combine(_root, name)).FullName;
        return new WorkspaceListViewModel(new WorkspaceCatalogStore(Path.Combine(folder, "workspaces.json")), new WorkspaceRoomStore(folder));
    }

    public IEnumerable<SceneStep> Steps(FrameworkElement root) =>
    [
        new SceneStep("folders", () => _list.ToggleRowFoldersCommand.Execute(_list.Workspaces.First(w => w.Label == "Pochi"))),
        new SceneStep("filter", () => _list.Filter = "o"),
        new SceneStep("popup", () => (_list.Filter, _view.IsPage) = ("", false)),
        new SceneStep("popup-active", () => { _list.ActivateFolder(Path.Combine(_root, "projects", "Editor")); _view.PrepareForOpen(); }),
        new SceneStep("first", () => (_view.DataContext, _view.IsPage) = (NewList("empty"), true)),
    ];
}
