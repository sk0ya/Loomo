using System.IO;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.Core.Settings;
using sk0ya.Loomo.Services;
using sk0ya.Loomo.Services.Settings;

namespace sk0ya.Loomo.Tests;

/// <summary>Diff ペインの一覧の「フォルダー別」：既定は分ける・切り替えは設定に残る。</summary>
public sealed class DiffGroupByFolderSettingTests
{
    private static DiffSessionViewModel CreateVm(LoomoSettings settings, SettingsStore? store)
    {
        var workspace = new FakeWorkspaceService();
        var git = new GitService(workspace);
        return new DiffSessionViewModel(git, new FakeEditorService(), workspace, new DiffFileGateway(),
            new DiffSessionQuery(git), new DiffSessionCommandHandler(git), settings,
            new GitCompareBaseViewModel(git), settingsStore: store);
    }

    [Fact]
    public void 既定はフォルダー別で保存された値で初期化される()
    {
        Assert.True(CreateVm(new LoomoSettings(), null).GroupFilesByFolder);
        Assert.False(CreateVm(new LoomoSettings { DiffGroupFilesByFolder = false }, null).GroupFilesByFolder);
    }

    [Fact]
    public void 切り替えると設定ファイルへ残り旧設定は既定のフォルダー別になる()
    {
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}-loomo-settings.json");
        var store = new SettingsStore(path);
        try
        {
            // 項目の無い旧設定は既定（分ける）。
            File.WriteAllText(path, "{}");
            var old = new LoomoSettings();
            store.Load(old);
            Assert.True(old.DiffGroupFilesByFolder);

            var settings = new LoomoSettings();
            var vm = CreateVm(settings, store);
            vm.GroupFilesByFolder = false;

            Assert.False(settings.DiffGroupFilesByFolder);
            var reloaded = new LoomoSettings();
            store.Load(reloaded);
            Assert.False(reloaded.DiffGroupFilesByFolder);
        }
        finally
        {
            try { File.Delete(path); } catch { }
        }
    }
}
