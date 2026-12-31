using System.IO;
using System.Linq;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.Core.Safety;

namespace sk0ya.Loomo.Tests;

/// <summary>
/// ActivityBar からのサイドバー切替/開閉ロジック（ShellViewModel）の検証。
/// UI（列幅・WindowChrome）は ViewModel の IsSidebarVisible / ActivePanel に追従する。
/// </summary>
public class ShellViewModelTests
{
    [Fact]
    public void 再起動で選択項目と閉じた区画を復元する()
    {
        var settings = new LoomoSettings();
        var first = CreateSut(activityBar: new ActivityBarViewModel(settings));
        first.ActivePanel = SidebarPanel.Git;
        first.IsSecondarySidebarVisible = false;

        var restored = CreateSut(activityBar: new ActivityBarViewModel(settings));

        Assert.Equal(SidebarPanel.Git, restored.ActivePanel);
        Assert.True(restored.IsSidebarVisible);
        Assert.False(restored.IsSecondarySidebarVisible);
        Assert.True(restored.ActivityBar.ItemFor(SidebarPanel.Git)!.IsSelected);
    }

    [Fact]
    public void 保存した選択が配置と合わなければ同じ段の項目へ戻す()
    {
        var settings = ActivityBarTests.SplitSettings();
        settings.ActivityBar.PrimarySelection = "tabs";
        settings.ActivityBar.SecondarySelection = "unknown";
        settings.ActivityBar.PrimaryVisible = false;

        var restored = CreateSut(activityBar: new ActivityBarViewModel(settings));

        Assert.Equal(SidebarPanel.Explorer, restored.ActivePanel);
        Assert.Equal(SidebarPanel.Tabs, restored.SecondaryPanel);
        Assert.False(restored.IsSidebarVisible);
    }

    private static ShellViewModel CreateSut(ActivityBarViewModel? activityBar = null)
    {
        var workspace = new FakeWorkspaceService();
        var folderTree = new FolderTreeViewModel(workspace,
            new FolderTreeCommandHandler(workspace, new FileOperationHistory()), new FolderTreeQuery());

        var settings = new LoomoSettings();
        // 保存先はテスト用の一時パス（コンストラクタでは I/O しない）
        var store = new SettingsStore(Path.Combine(Path.GetTempPath(), "loomo-test-settings.json"));
        var settingsVm = new SettingsViewModel(new SettingsPersistenceHandler(settings, store));
        var appearanceVm = new AppearanceViewModel(settings, store, new ThemeManager(), new UiFontManager());
        var lspService = new sk0ya.Loomo.Services.Lsp.LspManagementService(new FakeTerminalService(), new sk0ya.Loomo.Services.Lsp.LspServerTable(null));
        var lspVm = new LspSettingsViewModel(lspService);
        var lspPromptVm = new LspPromptViewModel(lspService, settings, store);
        var formatterVm = new FormatterSettingsViewModel(
            new sk0ya.Loomo.Services.Formatting.FormatterManagementService(
                new FakeTerminalService(), new Editor.Core.Formatting.FormatterRegistry()));
        var keyboardVm = new KeybindingsViewModel(new sk0ya.Loomo.App.Input.KeybindingService(settings, store));

        var workspaceStore = new WorkspaceStores(
            Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}-loomo-workspaces.json"));
        var workspacesVm = workspaceStore.List();

        var git = new sk0ya.Loomo.Services.GitService(workspace);
        var rootSwitch = new GitRepositoryStripViewModel(git, workspace);
        var diffFiles = new DiffFileGateway();
        // 実アプリと同じく Git パネルと Diff ペインで1つを共有する（Singleton 相当）。
        var compareBase = new GitCompareBaseViewModel(git);
        var diffSessionVm = new DiffSessionViewModel(git, new FakeEditorService(), workspace,
            diffFiles, new DiffSessionQuery(git), new DiffSessionCommandHandler(git), new LoomoSettings(),
            compareBase);
        var gitPanelVm = new GitPanelViewModel(
            git, new FakeEditorService(), workspace, rootSwitch, compareBase);
        var gitQuery = new GitSessionQuery(git);
        var gitSessionVm = new GitSessionViewModel(git, new FakeEditorService(),
            gitQuery, new GitSessionCommandHandler(git), new GitHistoryViewModel(gitQuery), rootSwitch);

        var searchService = new sk0ya.Loomo.Services.Search.WorkspaceSearchService(workspace);
        var searchMapper = new SearchResultTreeMapper();
        var searchVm = new SearchPanelViewModel(workspace,
            new SearchPanelQuery(searchService, searchMapper), searchMapper);

        var harnessVm = new HarnessPaneViewModel(
            new sk0ya.Loomo.Services.HarnessAnalyzer(workspace, Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}-loomo-claude-projects")),
            workspace, new sk0ya.Loomo.Core.Harness.HarnessReviewStore(Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}-loomo-data")));

        return new ShellViewModel(folderTree, harnessVm, workspacesVm, new TabsViewModel(), settingsVm,
            appearanceVm, lspVm, lspPromptVm, formatterVm, new Lazy<KeybindingsViewModel>(() => keyboardVm), gitPanelVm, gitSessionVm, diffSessionVm,
            new BrowserViewModel(new BrowserLibraryStore(
                Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}-loomo-browser.json"))),
            searchVm, new ProblemsViewModel(workspace),
            new TrailViewModel(new TrailStore(
                Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}-loomo-trail.db"))),
            activityBar: activityBar);
    }

    [Fact]
    public void Sidebar_shows_explorer_by_default()
    {
        var sut = CreateSut();
        Assert.True(sut.IsSidebarVisible);
        Assert.Equal(SidebarPanel.Explorer, sut.ActivePanel);
    }

    [Fact]
    public void ShowExplorer_on_active_panel_collapses_then_reopens()
    {
        var sut = CreateSut();

        sut.ShowExplorerCommand.Execute(null);   // 同一パネル再クリック → 閉じる
        Assert.False(sut.IsSidebarVisible);

        sut.ShowExplorerCommand.Execute(null);   // 再度クリック → 開く
        Assert.True(sut.IsSidebarVisible);
    }

    [Fact]
    public void ShowSettings_opens_overlay_on_appearance_category()
    {
        var sut = CreateSut();

        sut.ShowSettingsCommand.Execute(null);
        Assert.True(sut.IsSettingsOverlayOpen);
        Assert.Equal(SettingsCategory.Appearance, sut.SettingsCategory);
    }

    [Fact]
    public void ShowAppearance_opens_overlay_on_appearance_category()
    {
        var sut = CreateSut();

        sut.ShowAppearanceCommand.Execute(null);
        Assert.True(sut.IsSettingsOverlayOpen);
        Assert.Equal(SettingsCategory.Appearance, sut.SettingsCategory);
    }

    /// <summary>設定とキーボードショートカットのウィンドウは排他：片方を開くともう片方は閉じる。</summary>
    [Fact]
    public void Settings_and_keyboard_windows_are_mutually_exclusive()
    {
        var sut = CreateSut();

        sut.ShowSettingsCommand.Execute(null);
        sut.ShowKeyboardSettingsCommand.Execute(null);
        Assert.True(sut.IsKeybindingsWindowOpen);
        Assert.False(sut.IsSettingsOverlayOpen);
        Assert.True(sut.IsKeyboardSettingsSelected);
        Assert.False(sut.IsSettingsSelected);

        sut.ShowSettingsCommand.Execute(null);
        Assert.True(sut.IsSettingsOverlayOpen);
        Assert.False(sut.IsKeybindingsWindowOpen);
    }

    /// <summary>タブ一覧は独立した面で、下段バーへ移せる。押しても上段の面（エクスプローラ）は
    /// 閉じない——2本のバーが別々の区画を持つのが要点。</summary>
    [Fact]
    public void ShowTabs_toggles_the_secondary_section_without_touching_the_primary()
    {
        var sut = CreateSut(activityBar: ActivityBarTests.Split());
        Assert.Equal(ActivityBarSlot.Secondary, sut.ActivityBar.SlotOf(SidebarPanel.Tabs));

        sut.ShowTabsCommand.Execute(null);   // 既定で開いているので畳む
        Assert.False(sut.IsSecondarySidebarVisible);
        Assert.True(sut.IsSidebarVisible);
        Assert.Equal(SidebarPanel.Explorer, sut.ActivePanel);

        sut.ShowTabsCommand.Execute(null);   // もう一度で開く
        Assert.True(sut.IsSecondarySidebarVisible);
        Assert.Equal(SidebarPanel.Tabs, sut.SecondaryPanel);
        Assert.True(sut.IsSidebarVisible);
        Assert.Equal(SidebarPanel.Explorer, sut.ActivePanel);
    }

    /// <summary>2本のバーはそれぞれ自分の区画を持つ：上段の面と下段の面が同時に見えていること。</summary>
    [Fact]
    public void 上段と下段のパネルは同時に見える()
    {
        var sut = CreateSut(activityBar: ActivityBarTests.Split());

        Assert.True(sut.IsSidebarVisible);
        Assert.Equal(SidebarPanel.Explorer, sut.ActivePanel);
        Assert.True(sut.IsSecondarySidebarVisible);
        Assert.Equal(SidebarPanel.Tabs, sut.SecondaryPanel);
        Assert.True(sut.IsSidebarColumnVisible);

        // 上段を畳んでも下段は残り、列そのものは立ったまま。
        sut.ShowExplorerCommand.Execute(null);
        Assert.False(sut.IsSidebarVisible);
        Assert.True(sut.IsSecondarySidebarVisible);
        Assert.True(sut.IsSidebarColumnVisible);

        // 両方畳めば列ごと消える。
        sut.ShowTabsCommand.Execute(null);
        Assert.False(sut.IsSidebarColumnVisible);
    }

    /// <summary>保存された配置で立ち上げたときも、区画が「その段に居ない面」を映さないこと。
    /// 既定の <c>ActivePanel</c>／<c>SecondaryPanel</c> と保存された段割りは食い違いうる。</summary>
    [Fact]
    public void 保存された配置で起動しても区画は自分の段の面を映す()
    {
        var settings = new LoomoSettings();
        // 前回：エクスプローラを下段へ、タブ一覧を上段へ動かしていた部屋。
        settings.ActivityBar.Primary = ["tabs", "git", "solution"];
        settings.ActivityBar.Secondary = ["explorer"];
        var sut = CreateSut(activityBar: new ActivityBarViewModel(settings));

        Assert.Equal(SidebarPanel.Tabs, sut.ActivePanel);
        Assert.Equal(SidebarPanel.Explorer, sut.SecondaryPanel);
        Assert.True(sut.IsSidebarVisible);
        Assert.True(sut.IsSecondarySidebarVisible);
    }

    /// <summary>全部を上段へ集めてあった部屋では、中身の無い下段は畳んだ状態で立ち上げること。
    /// 開いたままだと「上段を閉じても空の列が残り、閉じる導線が無い」状態になる。</summary>
    [Fact]
    public void 空の段は畳んだ状態で起動する()
    {
        var settings = new LoomoSettings();
        settings.ActivityBar.Primary = ["explorer", "git", "solution", "tabs", "todo", "running"];
        settings.ActivityBar.Secondary = [];
        var sut = CreateSut(activityBar: new ActivityBarViewModel(settings));

        Assert.False(sut.IsSecondarySidebarVisible);
        Assert.True(sut.IsSidebarColumnVisible);

        sut.ShowExplorerCommand.Execute(null);   // 上段も閉じる
        Assert.False(sut.IsSidebarColumnVisible);
    }

    /// <summary>見えていなかったパネルを空の段へ移して終わったら、次の起動でも見えないまま。</summary>
    [Fact]
    public void 空の段へ移した見えていないパネルは再起動でも開かない()
    {
        var settings = new LoomoSettings();
        var first = CreateSut(activityBar: new ActivityBarViewModel(settings));
        Assert.Equal(SidebarPanel.Explorer, first.ActivePanel);
        first.ActivityBar.Move(first.ActivityBar.ItemFor(SidebarPanel.Tabs)!, ActivityBarSlot.Secondary, 0);

        var restored = CreateSut(activityBar: new ActivityBarViewModel(settings));

        Assert.False(restored.IsPanelShowing(SidebarPanel.Tabs));
        Assert.True(restored.IsPanelShowing(SidebarPanel.Explorer));
    }

    /// <summary>同じ段での並べ替えでは面を開き直さない（人間がしていないナビゲーション＝§27）。</summary>
    [Fact]
    public void 同じ段での並べ替えでは面を開き直さない()
    {
        var sut = CreateSut(activityBar: ActivityBarTests.Split());
        sut.ShowExplorerCommand.Execute(null);   // 上段を畳む
        Assert.False(sut.IsSidebarVisible);

        sut.ActivityBar.Move(sut.ActivityBar.ItemFor(SidebarPanel.Git)!, ActivityBarSlot.Primary, 0);

        Assert.False(sut.IsSidebarVisible);      // 畳んだまま
    }

    /// <summary>見えていたパネルを段を移すと、移した先でも見えたまま。抜けた区画は代わりの面を出さずに畳み、
    /// 選択だけその段の先頭の面へ寄せ直す（見ていない面が勝手に出てこないように）。</summary>
    [Fact]
    public void 見えていた項目は移した先で見えたまま元の区画は畳む()
    {
        var sut = CreateSut(activityBar: ActivityBarTests.Split());

        sut.ActivityBar.Move(sut.ActivityBar.ItemFor(SidebarPanel.Explorer)!, ActivityBarSlot.Secondary, 0);

        Assert.Equal(SidebarPanel.Explorer, sut.SecondaryPanel);
        Assert.True(sut.IsSecondarySidebarVisible);
        // 上段はエクスプローラを失ったので畳む。選択は先頭（Git）へ寄せておく。
        Assert.Equal(SidebarPanel.Git, sut.ActivePanel);
        Assert.False(sut.IsSidebarVisible);

        // 以後、エクスプローラのアイコンは下段の区画を開閉する。
        sut.ShowExplorerCommand.Execute(null);
        Assert.False(sut.IsSecondarySidebarVisible);
        Assert.Equal(SidebarPanel.Git, sut.ActivePanel);
    }

    /// <summary>見えていないパネルは段を移しても見えないまま。移した先・元の区画の表示も変わらない。</summary>
    [Fact]
    public void 見えていない項目は移しても表示されない()
    {
        var sut = CreateSut(activityBar: ActivityBarTests.Split());
        var primary = sut.ActivePanel;
        var secondary = sut.SecondaryPanel;

        sut.ActivityBar.Move(sut.ActivityBar.ItemFor(SidebarPanel.Git)!, ActivityBarSlot.Secondary, 0);

        Assert.False(sut.IsPanelShowing(SidebarPanel.Git));
        Assert.Equal(primary, sut.ActivePanel);
        Assert.Equal(secondary, sut.SecondaryPanel);
        Assert.True(sut.IsSidebarVisible);
        Assert.True(sut.IsSecondarySidebarVisible);
    }

    /// <summary>撤去した TODO の一覧を選んだまま終わっていた部屋は、残っている面で開き、軌跡からも開かない。</summary>
    [Fact]
    public void 撤去したTODOの一覧は保存と軌跡から開かない()
    {
        var settings = new LoomoSettings();
        settings.ActivityBar.Primary = ["explorer", "git"];
        settings.ActivityBar.Secondary = ["todo", "tabs", "running"];
        settings.ActivityBar.SecondarySelection = "todo";
        var sut = CreateSut(activityBar: new ActivityBarViewModel(settings));

        Assert.Equal(["tabs"], sut.ActivityBar.SecondaryItems.Select(i => i.Id));
        Assert.Equal(SidebarPanel.Tabs, sut.SecondaryPanel);
        Assert.False(sut.RestorePanel(SidebarPanel.Todo));
        Assert.Equal(SidebarPanel.Tabs, sut.SecondaryPanel);
    }

    [Fact]
    public void 段が空になったらその区画は畳む()
    {
        var sut = CreateSut(activityBar: ActivityBarTests.Split());

        sut.ActivityBar.Move(sut.ActivityBar.ItemFor(SidebarPanel.Tabs)!, ActivityBarSlot.Primary, 0);

        Assert.Equal(SidebarPanel.Tabs, sut.ActivePanel);
        Assert.True(sut.IsSidebarVisible);
        Assert.False(sut.IsSecondarySidebarVisible);   // 下段は空になった
    }

    [Fact]
    public void 箱へ移した動いているものは_軌跡から戻っても空の面を開かない()
    {
        var sut = CreateSut();

        Assert.False(sut.RestorePanel(SidebarPanel.Running));
        Assert.NotEqual(SidebarPanel.Running, sut.SecondaryPanel);
    }

    [Fact]
    public void ShowSettings_twice_closes_overlay()
    {
        var sut = CreateSut();

        sut.ShowSettingsCommand.Execute(null);   // 設定オーバーレイを開く
        sut.ShowSettingsCommand.Execute(null);   // 同一カテゴリ再クリック → 閉じる

        Assert.False(sut.IsSettingsOverlayOpen);
    }
}
