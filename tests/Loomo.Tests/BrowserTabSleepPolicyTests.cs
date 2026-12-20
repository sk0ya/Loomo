using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.Core.Settings;

namespace sk0ya.Loomo.Tests;

/// <summary>見ていないブラウザのタブを休ませる決まり（ページを閉じてメモリを空ける）。</summary>
public sealed class BrowserTabSleepPolicyTests
{
    private static readonly DateTime Now = new(2026, 12, 20, 12, 0, 0, DateTimeKind.Utc);

    private static BrowserTabSleepFacts Idle(TimeSpan hidden) => new(
        IsRealized: true, IsSleeping: false, IsActive: false, IsPinned: false,
        IsLoading: false, IsPlayingAudio: false, DownloadsActive: false, LastShownUtc: Now - hidden);

    [Fact]
    public void Tab_hidden_longer_than_the_setting_sleeps()
        => Assert.True(BrowserTabSleepPolicy.ShouldSleep(Idle(TimeSpan.FromMinutes(30)), Now, 30));

    [Fact]
    public void Tab_hidden_shorter_than_the_setting_stays()
        => Assert.False(BrowserTabSleepPolicy.ShouldSleep(Idle(TimeSpan.FromMinutes(29)), Now, 30));

    [Fact]
    public void Zero_minutes_means_never()
        => Assert.False(BrowserTabSleepPolicy.ShouldSleep(Idle(TimeSpan.FromDays(1)), Now, 0));

    [Fact]
    public void Tab_without_a_page_or_already_sleeping_is_left_alone()
    {
        var hidden = Idle(TimeSpan.FromHours(3));
        Assert.False(BrowserTabSleepPolicy.ShouldSleep(hidden with { IsRealized = false }, Now, 30));
        Assert.False(BrowserTabSleepPolicy.ShouldSleep(hidden with { IsSleeping = true }, Now, 30));
    }

    [Fact]
    public void Same_guards_as_the_tab_shelf_keep_a_tab_awake()
    {
        var hidden = Idle(TimeSpan.FromHours(3));
        Assert.False(BrowserTabSleepPolicy.ShouldSleep(hidden with { IsActive = true }, Now, 30));
        Assert.False(BrowserTabSleepPolicy.ShouldSleep(hidden with { IsPinned = true }, Now, 30));
        Assert.False(BrowserTabSleepPolicy.ShouldSleep(hidden with { IsLoading = true }, Now, 30));
        Assert.False(BrowserTabSleepPolicy.ShouldSleep(hidden with { IsPlayingAudio = true }, Now, 30));
    }

    [Fact]
    public void Running_download_keeps_every_tab_awake()
        => Assert.False(BrowserTabSleepPolicy.ShouldSleep(Idle(TimeSpan.FromHours(3)) with { DownloadsActive = true }, Now, 30));

    [Fact]
    public void Default_setting_is_thirty_minutes_and_is_a_choice()
    {
        var settings = new LoomoSettings();
        Assert.Equal(30, settings.BrowserTabSleepMinutes);
        Assert.Contains(BrowserTabSleepPolicy.Choices, c => c.Minutes == 30);
        Assert.Contains(BrowserTabSleepPolicy.Choices, c => c.Minutes == 0);
    }

    [Fact]
    public void Settings_screen_shows_the_saved_length_and_writes_back_a_new_one()
    {
        var settings = new LoomoSettings { BrowserTabSleepMinutes = 60 };
        var vm = new MouseGestureSettingsViewModel(settings, null);
        Assert.Equal(60, vm.TabSleep?.Minutes);

        vm.TabSleep = BrowserTabSleepPolicy.Choices.Single(c => c.Minutes == 0);
        Assert.Equal(0, settings.BrowserTabSleepMinutes);
        Assert.Contains("休ませません", vm.TabSleepStatus);
    }

    [Fact]
    public void Hand_edited_length_shows_the_nearest_choice()
    {
        var vm = new MouseGestureSettingsViewModel(new LoomoSettings { BrowserTabSleepMinutes = 45 }, null);
        Assert.Contains(vm.TabSleep!.Minutes, new[] { 30, 60 });
    }

    [Fact]
    public void Sleeping_row_explains_itself_and_waking_clears_it()
    {
        var row = new TabEntryViewModel(Guid.NewGuid(), TabEntryKind.Browser, "例", false, null);
        Assert.Null(row.RowToolTip);
        row.IsSleeping = true;
        Assert.Equal(BrowserTabSleepPolicy.SleepingToolTip, row.RowToolTip);
        row.IsSleeping = false;
        Assert.Null(row.RowToolTip);
    }
}
