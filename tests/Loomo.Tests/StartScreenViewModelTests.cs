using System;
using System.IO;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.Core.Settings;

namespace sk0ya.Loomo.Tests;

/// <summary>初回起動の開始画面（エディタ欄に重ねる「フォルダーを開く…」）が出る条件と消える条件。</summary>
public class StartScreenViewModelTests
{
    private static (StartScreenViewModel Sut, WorkspaceListViewModel Workspaces, TabsViewModel Tabs) Create()
    {
        var store = new WorkspaceStores(Path.Combine(
            Path.GetTempPath(), $"loomo-workspaces-{Guid.NewGuid():N}.json"));
        var workspaces = store.List();
        var tabs = new TabsViewModel(new TabIconService(), new LoomoSettings());
        return (new StartScreenViewModel(workspaces, tabs), workspaces, tabs);
    }

    private static string NewFolder()
        => Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), $"loomo-start-{Guid.NewGuid():N}")).FullName;

    [Fact]
    public void Shows_while_no_workspace_and_only_an_empty_untitled_tab()
    {
        var (sut, _, tabs) = Create();
        tabs.AddEditorTab(Guid.NewGuid(), null, isModified: false, isActive: true);

        Assert.True(sut.IsVisible);
    }

    [Fact]
    public void Hides_when_a_folder_is_opened()
    {
        var (sut, workspaces, tabs) = Create();
        tabs.AddEditorTab(Guid.NewGuid(), null, isModified: false, isActive: true);

        workspaces.ActivateFolder(NewFolder());

        Assert.False(sut.IsVisible);
    }

    [Fact]
    public void Hides_when_another_editor_tab_opens_and_does_not_come_back()
    {
        var (sut, _, tabs) = Create();
        var first = Guid.NewGuid();
        tabs.AddEditorTab(first, null, isModified: false, isActive: true);
        var second = Guid.NewGuid();
        tabs.AddEditorTab(second, null, isModified: false, isActive: true);
        Assert.False(sut.IsVisible);

        // 閉じて空の無題 1 枚に戻っても、一度しまった開始画面は出し直さない。
        tabs.RemoveEditorTab(second);
        Assert.False(sut.IsVisible);
    }

    [Fact]
    public void Hides_when_the_untitled_tab_gets_a_file_or_text()
    {
        var (sut, _, tabs) = Create();
        var id = Guid.NewGuid();
        tabs.AddEditorTab(id, null, isModified: false, isActive: true);

        tabs.UpdateEditorTab(id, null, isModified: true);

        Assert.False(sut.IsVisible);
    }

    [Fact]
    public void Write_dismisses_and_asks_to_focus_the_editor()
    {
        var (sut, _, tabs) = Create();
        tabs.AddEditorTab(Guid.NewGuid(), null, isModified: false, isActive: true);
        var asked = false;
        sut.WriteRequested += (_, _) => asked = true;

        sut.WriteCommand.Execute(null);

        Assert.False(sut.IsVisible);
        Assert.True(asked);
    }

    /// <summary>最後のタブを閉じたあとの部屋：一覧にワークスペースが残っていても、開いていなければ案内を出す。</summary>
    [Fact]
    public void Shows_when_workspaces_exist_but_none_is_open()
    {
        var storePath = Path.Combine(Path.GetTempPath(), $"loomo-workspaces-{Guid.NewGuid():N}.json");
        var seed = new WorkspaceStores(storePath).List();
        seed.ActivateFolder(NewFolder());
        seed.ForgetActive();
        seed.Persist();

        var workspaces = new WorkspaceStores(storePath).List();
        var tabs = new TabsViewModel(new TabIconService(), new LoomoSettings());
        var sut = new StartScreenViewModel(workspaces, tabs);
        tabs.AddEditorTab(Guid.NewGuid(), null, isModified: false, isActive: true);

        Assert.Single(workspaces.Workspaces);
        Assert.True(sut.IsVisible);
    }

    [Fact]
    public void Never_shows_when_a_workspace_already_exists()
    {
        var storePath = Path.Combine(Path.GetTempPath(), $"loomo-workspaces-{Guid.NewGuid():N}.json");
        var seed = new WorkspaceStores(storePath).List();
        seed.ActivateFolder(NewFolder());
        seed.Persist();

        var workspaces = new WorkspaceStores(storePath).List();
        var tabs = new TabsViewModel(new TabIconService(), new LoomoSettings());
        var sut = new StartScreenViewModel(workspaces, tabs);
        tabs.AddEditorTab(Guid.NewGuid(), null, isModified: false, isActive: true);

        Assert.False(sut.IsVisible);
    }
}
