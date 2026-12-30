using System.IO;
using System.Windows;
using System.Windows.Controls;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.App.Views;

namespace ViewHarness.Scenes;

/// <summary>箱の窓の上の帯（部屋のタブ・＋・分割・⌨・⚙・窓のボタン）。実物の <see cref="BoxWindow"/> の中身を外して描く。
/// 部屋は起こさない（見本のタブを入れるだけ）。保存は一時フォルダーへ向ける。</summary>
public sealed class BoxBarScene : IScene
{
    private BoxController? _box;
    private BoxWindow _window = null!;

    public string Name => "box-bar";
    public string Description => "箱の窓の帯（1 つ・並び・落ちた部屋・長い名前・たくさん・報告がまだ）";
    public Size Size => new(980, 120);

    public FrameworkElement Build()
    {
        _box?.Dispose();
        var temp = Path.Combine(Path.GetTempPath(), "loomo-viewharness-box");
        Directory.CreateDirectory(temp);
        var workspaces = new WorkspaceListViewModel(new WorkspaceCatalogStore(Path.Combine(temp, "workspaces.json")), new WorkspaceRoomStore(temp));
        _box = new BoxController(new BoxStateStore(Path.Combine(temp, "box.json")), remembers: false);
        _window = new BoxWindow(_box, workspaces, new Lazy<BoxSettingsViewModel>(() => throw new NotSupportedException()), new TaskbarWorkspaceRecentService());
        Show(("Loomo", true, false, false));
        Report("分割", "");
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
            _box.Rooms.Add(new BoxRoom { Label = room.Label, IsActive = room.Active, IsPaired = room.Paired, HasEnded = room.Ended, CanClose = rooms.Length > 1 });
    }

    private void Report(string mode, string detail)
        => ((IBoxView)_window).RefreshReport(new RoomReport { Mode = mode, ModeDetail = detail });

    public IEnumerable<SceneStep> Steps(FrameworkElement root) =>
    [
        new SceneStep("pair", () =>
        {
            Show(("Loomo", true, true, false), ("Editor", false, true, false), ("Terminal", false, false, false));
            Report("ドック", "エディタ");
        }),
        new SceneStep("ended", () => Show(("Loomo", false, false, false), ("Editor", true, false, true), ("Terminal", false, false, true))),
        new SceneStep("long", () =>
        {
            Show(("とても長い名前のワークスペースで帯の幅を使い切ってしまうもの", true, false, false), ("Editor", false, false, false));
            Report("ドック", "エディタサポート");
        }),
        new SceneStep("many", () =>
        {
            Show([.. Enumerable.Range(1, 12).Select(i => ($"ワークスペース {i}", i == 3, false, false))]);
            Report("分割", "");
        }),
        new SceneStep("starting", () =>
        {
            Show(("Loomo", true, false, false));
            ((IBoxView)_window).RefreshReport(new RoomReport());
        }),
    ];
}
