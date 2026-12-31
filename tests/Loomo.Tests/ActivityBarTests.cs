using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.Core.Settings;

namespace sk0ya.Loomo.Tests;

/// <summary>ActivityBar は上段・下段の2本。どの項目がどちらの段に住むかは人間が決め、
/// 段ごとに自分のサイドバー区画を持つ——ここではその「並びの決まり方」だけを見る
/// （区画への載せ替えは <c>ShellWindow.ActivityBar.cs</c>、開閉は <see cref="ShellViewModelTests"/>）。</summary>
public sealed class ActivityBarTests
{
    private static readonly string[] Known = ["tabs", "explorer", "git"];

    /// <summary>上段＝エクスプローラ・Git／下段＝タブ一覧に分けた部屋。</summary>
    internal static ActivityBarViewModel Split() => new(SplitSettings());

    internal static LoomoSettings SplitSettings()
    {
        var settings = new LoomoSettings();
        settings.ActivityBar.LayoutVersion = 1;
        settings.ActivityBar.Primary = ["explorer", "git"];
        settings.ActivityBar.Secondary = ["tabs"];
        return settings;
    }

    [Fact]
    public void 初回起動は全部を上段に置き下段は空()
    {
        var sut = new ActivityBarViewModel(new LoomoSettings());

        Assert.Equal(["tabs", "explorer", "git"], sut.PrimaryItems.Select(i => i.Id));
        Assert.Empty(sut.SecondaryItems);
    }

    [Fact]
    public void 以前の既定のままの設定は一度だけ新しい既定へ移す()
    {
        var settings = SplitSettings();
        settings.ActivityBar.LayoutVersion = 0;   // 版を書いていなかった頃の設定

        var sut = new ActivityBarViewModel(settings);
        Assert.Equal(["tabs", "explorer", "git"], sut.PrimaryItems.Select(i => i.Id));
        Assert.Empty(sut.SecondaryItems);

        // 人が以前と同じ並びに戻したら、次の起動でもそのまま。
        sut.Move(sut.ItemFor(SidebarPanel.Tabs)!, ActivityBarSlot.Secondary, 0);
        Assert.Equal(["tabs"], new ActivityBarViewModel(settings).SecondaryItems.Select(i => i.Id));
    }

    [Fact]
    public void 並べ替えてあった設定は移さない()
    {
        var settings = SplitSettings();
        settings.ActivityBar.LayoutVersion = 0;
        settings.ActivityBar.Primary = ["git", "explorer"];

        var sut = new ActivityBarViewModel(settings);

        Assert.Equal(["git", "explorer"], sut.PrimaryItems.Select(i => i.Id));
        Assert.Equal(["tabs"], sut.SecondaryItems.Select(i => i.Id));
    }

    [Fact]
    public void タブ一覧だけを出していた設定は移した先でもタブ一覧を出す()
    {
        var settings = SplitSettings();
        settings.ActivityBar.LayoutVersion = 0;
        settings.ActivityBar.PrimaryVisible = false;

        _ = new ActivityBarViewModel(settings);

        Assert.True(settings.ActivityBar.PrimaryVisible);
        Assert.Equal("tabs", settings.ActivityBar.PrimarySelection);
    }

    /// <summary>並びは全部の部屋で 1 つ。別の部屋の変更を取り込まないと、次の保存で古い並びへ戻してしまう。</summary>
    [Fact]
    public void 別の部屋が変えた並びを取り込む()
    {
        var settings = SplitSettings();
        var sut = new ActivityBarViewModel(settings);
        var moves = new List<ActivityBarItemMoved>();
        sut.ItemMoved += (_, e) => moves.Add(e);

        sut.TakeInSettings();   // 同じ並びなら何もしない
        Assert.Empty(moves);

        settings.ActivityBar.Primary = ["git", "tabs"];
        settings.ActivityBar.Secondary = ["explorer"];
        sut.TakeInSettings();

        Assert.Equal(["git", "tabs"], sut.PrimaryItems.Select(i => i.Id));
        Assert.Equal(["explorer"], sut.SecondaryItems.Select(i => i.Id));
        Assert.Equal(ActivityBarSlot.Secondary, sut.SlotOf(SidebarPanel.Explorer));
        Assert.Equal([SidebarPanel.Tabs, SidebarPanel.Explorer], moves.Select(m => m.Item.Panel));
        Assert.All(moves, m => Assert.True(m.SlotChanged));
    }

    [Fact]
    public void 保存された並びを復元し未知のIdは読み捨てる()
    {
        var (primary, secondary) = ActivityBarViewModel.Arrange(
            Known, ["tabs", "todo", "running", "workitems", "git", "からっぽ"], ["explorer"]);

        // 保存された順がそのまま並びになり、知らない Id（撤去した todo・箱へ移した running・workitems を含む）は落ちる。
        Assert.Equal("explorer", secondary[0]);
        Assert.Equal(["tabs", "git"], primary.Take(2));
        // 保存に無かった項目は消さずに上段の末尾へ落とす
        // ——アプリ更新で項目が増えても消えない。
        Assert.Equal(["tabs", "git"], primary);
        Assert.Equal(["explorer"], secondary);
    }

    [Fact]
    public void 重複したIdは先に出た段にだけ置く()
    {
        var (primary, secondary) = ActivityBarViewModel.Arrange(Known, ["tabs"], ["tabs", "git"]);

        Assert.Equal("tabs", primary[0]);          // 2度目の tabs（下段）は捨てる
        Assert.Equal("git", secondary[0]);
        Assert.DoesNotContain("tabs", secondary);
        // 保存に無かった残りは上段の末尾へ。
        Assert.Equal(["tabs", "explorer"], primary);
        Assert.Equal(["git"], secondary);
    }

    [Fact]
    public void 段をまたぐ移動と並べ替えができる()
    {
        var sut = Split();
        var tabs = sut.ItemFor(SidebarPanel.Tabs)!;
        var git = sut.ItemFor(SidebarPanel.Git)!;

        Assert.True(sut.Move(tabs, ActivityBarSlot.Primary, 0));
        Assert.Equal(["tabs", "explorer", "git"], sut.PrimaryItems.Select(i => i.Id));
        Assert.Empty(sut.SecondaryItems);
        Assert.Equal(ActivityBarSlot.Primary, tabs.Slot);

        // 同じ段の中での並べ替え（下へ動かすと抜けたぶん詰まる）。
        Assert.True(sut.Move(git, ActivityBarSlot.Primary, 1));
        Assert.True(sut.Move(git, ActivityBarSlot.Primary, 3));
        Assert.Equal(["tabs", "explorer", "git"], sut.PrimaryItems.Select(i => i.Id));
        // 自分の前（2）も自分の直後（3＝末尾）も「いまと同じ場所」なので動かさない。
        Assert.False(sut.Move(git, ActivityBarSlot.Primary, 2));
        Assert.False(sut.Move(git, ActivityBarSlot.Primary, 3));
    }

    /// <summary>一番下へ落としたら一番下に入ること。挿入位置（0〜件数）を件数-1へ丸めていた頃は
    /// 最後から2番目に入り、末尾へは二度と置けなかった。</summary>
    [Fact]
    public void 同じ段の末尾へ落とせる()
    {
        var sut = Split();
        var explorer = sut.ItemFor(SidebarPanel.Explorer)!;

        Assert.True(sut.Move(explorer, ActivityBarSlot.Primary, sut.PrimaryItems.Count));

        Assert.Equal(["git", "explorer"], sut.PrimaryItems.Select(i => i.Id));
    }

    /// <summary>段をまたいだのか並べ替えただけなのかを通知で区別すること
    /// （並べ替えただけの面を開き直すと、人間がしていないナビゲーションを軌跡へ書く）。</summary>
    [Fact]
    public void 移動の通知は段の変化と並べ替えを区別する()
    {
        var sut = Split();
        var moves = new List<ActivityBarItemMoved>();
        sut.ItemMoved += (_, e) => moves.Add(e);

        sut.Move(sut.ItemFor(SidebarPanel.Explorer)!, ActivityBarSlot.Primary, 2);   // 同じ段
        sut.Move(sut.ItemFor(SidebarPanel.Explorer)!, ActivityBarSlot.Secondary, 0); // 段をまたぐ

        Assert.Equal([false, true], moves.Select(m => m.SlotChanged));
        Assert.All(moves, m => Assert.Equal(SidebarPanel.Explorer, m.Item.Panel));
    }

    [Fact]
    public void 移動は設定へ書き戻る()
    {
        var settings = SplitSettings();
        var sut = new ActivityBarViewModel(settings);

        sut.Move(sut.ItemFor(SidebarPanel.Git)!, ActivityBarSlot.Secondary, 0);

        Assert.Equal(["explorer"], settings.ActivityBar.Primary);
        Assert.Equal(["git", "tabs"], settings.ActivityBar.Secondary);

        // 保存した並びで起動し直すとそのまま戻る。
        var restored = new ActivityBarViewModel(settings);
        Assert.Equal(["git", "tabs"], restored.SecondaryItems.Select(i => i.Id));
    }

    [Fact]
    public void 出せない面はその段の既定候補から外す()
    {
        var sut = Split();
        sut.Move(sut.ItemFor(SidebarPanel.Git)!, ActivityBarSlot.Secondary, 0);
        sut.ItemFor(SidebarPanel.Git)!.IsAvailable = false;

        Assert.False(sut.Holds(ActivityBarSlot.Secondary, SidebarPanel.Git));
        Assert.Equal(SidebarPanel.Tabs, sut.FirstAvailablePanel(ActivityBarSlot.Secondary));
        Assert.Null(sut.FirstAvailablePanel(ActivityBarSlot.Primary, excluding: SidebarPanel.Explorer));
    }
}
