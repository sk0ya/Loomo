using System.IO;
using System.Windows;
using System.Windows.Controls;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.App.Views;
using sk0ya.Loomo.Core.Settings;
using sk0ya.Loomo.Services;
using sk0ya.Loomo.Services.Settings;

namespace ViewHarness.Scenes;

/// <summary>箱の窓の上の帯（Loomo のメニュー・動いているもの・部屋のタブ・＋・検索・左右に並べる・窓のボタン）。実物の <see cref="BoxWindow"/> の中身を外して描く。
/// 部屋は起こさない（見本のタブを入れるだけ）。保存は一時フォルダーへ向ける。</summary>
public sealed class BoxBarScene : IScene
{
    private BoxController? _box;
    private BoxWindow _window = null!;
    private TitleBarViewModel _titleBar = null!;

    public string Name => "box-bar";
    public string Description => "箱の窓の帯（1 つ・印・並び・落ちた部屋・長い名前・たくさん・報告がまだ）";
    public Size Size => new(980, 120);

    public FrameworkElement Build()
    {
        _box?.Dispose();
        var temp = Path.Combine(Path.GetTempPath(), "loomo-viewharness-box");
        Directory.CreateDirectory(temp);
        var workspaces = new WorkspaceListViewModel(new WorkspaceCatalogStore(Path.Combine(temp, "workspaces.json")), new WorkspaceRoomStore(temp));
        var settings = new LoomoSettings();
        _box = new BoxController(new BoxStateStore(Path.Combine(temp, "box.json")), remembers: false);
        _window = new BoxWindow(_box, workspaces, new Lazy<BoxSettingsViewModel>(() => throw new NotSupportedException()), new TaskbarWorkspaceRecentService(),
            _titleBar = new TitleBarViewModel(settings), new WorkItemsViewModel(settings, new SettingsStore(Path.Combine(temp, "settings.json")), new AzureDevOpsPatStore(),
                new AzureDevOpsSignIn(Path.Combine(temp, "msal")), new AzureDevOpsWorkItemClient()),
            new Lazy<FilesBoardViewModel>(() => throw new NotSupportedException()), new Lazy<GrabbleFeature>(() => throw new NotSupportedException()));
        Show(("Loomo", true, false, false));
        var content = (FrameworkElement)_window.Content;
        _window.Content = null;
        var root = new Border { Child = content, Resources = _window.Resources };
        root.SetResourceReference(Border.BackgroundProperty, "ActivityBarBg");
        return root;
    }

    private void Show(params (string Label, bool Active, bool Paired, bool Ended)[] rooms)
    {
        _box!.Rooms.Clear();
        foreach (var room in rooms)
            Add(room.Label, room.Active, room.Paired, room.Ended);
        Refresh();
    }

    /// <summary>見本の部屋は動いていないので、検索欄は手で使える姿にする。</summary>
    private void Refresh()
    {
        ((IBoxView)_window).Refresh();
        ((UIElement)_window.FindName("SearchBox")).IsEnabled = ((UIElement)_window.FindName("SearchButton")).IsEnabled = true;
    }

    private void Add(string label, bool active, bool paired = false, bool ended = false, int attention = 0, bool working = false)
    {
        var room = new BoxRoom { IsActive = active, IsPaired = paired, HasEnded = ended, Report = new RoomReport { Attention = attention, IsWorking = working } };
        room.Describe(label);
        _box!.Rooms.Add(room);
    }

    public IEnumerable<SceneStep> Steps(FrameworkElement root) =>
    [
        new SceneStep("marks", () =>
        {
            _box!.Rooms.Clear();
            Add("Loomo", active: true, working: true);
            Add("Editor", active: false, attention: 2);
            Add("Terminal", active: false);
            Add("Grabble", active: false, paired: true, attention: 12);
            Add("a", active: false, paired: true, working: true);
            Refresh();
        }),
        new SceneStep("running", () =>
        {
            Show(("Loomo", true, false, false));
            _box!.Rooms[0].Running = [new RunningEntry("terminal:" + Guid.NewGuid(), RunningEntryKind.Terminal, "make", "", null, RunningEntryTone.Normal, true, RunningEntries.RunningGroup)];
            _box.Running.Refresh();
        }),
        new SceneStep("attention", () =>
        {
            _box!.Rooms.Clear();
            Add("Loomo", active: true, attention: 12);
            _box.Running.Refresh();
            ((IBoxView)_window).Refresh();
        }),
        new SceneStep("pair", () =>
        {
            Show(("Loomo", true, true, false), ("Editor", false, true, false), ("Terminal", false, false, false));
        }),
        new SceneStep("ended", () => Show(("Loomo", false, false, false), ("Editor", true, false, true), ("Terminal", false, false, true))),
        new SceneStep("long", () =>
        {
            Show(("とても長い名前のワークスペースで帯の幅を使い切ってしまうもの", true, false, false), ("Editor", false, false, false));
        }),
        new SceneStep("many", () =>
        {
            Show([.. Enumerable.Range(1, 12).Select(i => ($"ワークスペース {i}", i == 3, false, false))]);
        }),
        new SceneStep("search", () =>
        {
            Show(("Loomo", true, false, false), ("Editor", false, false, false));
            ((TextBox)_window.FindName("SearchInput")).Text = "PaneVisibility";
        }),
        new SceneStep("search-all", () =>
        {
            _box!.SearchIn(BoxSearchPlaces.All);
            Refresh();
        }),
        new SceneStep("arranged", () =>
        {
            ((TextBox)_window.FindName("SearchInput")).Clear();
            Show(("Loomo", true, false, false), ("Editor", false, false, false));
            _titleBar.Move(TitleBarViewModel.Search, -1, _ => true);
            _titleBar.Move(TitleBarViewModel.Running, 1, _ => true);
            _titleBar.Items[1].IsShown = false;
            Refresh();
        }),
        new SceneStep("starting", () =>
        {
            _box!.SearchIn(null);
            ((TextBox)_window.FindName("SearchInput")).Clear();
            Show(("Loomo", true, false, false));
            ((IBoxView)_window).RefreshReport(new RoomReport());
        }),
    ];
}
