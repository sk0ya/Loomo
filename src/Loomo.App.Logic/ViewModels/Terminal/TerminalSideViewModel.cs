using CommunityToolkit.Mvvm.ComponentModel;
using sk0ya.Loomo.App.Services;

namespace sk0ya.Loomo.App.ViewModels;

/// <summary>
/// Terminal ペインの右側に出すターミナルサポート（§39.6）の開閉・幅・選んでいるタブ。タブは「会話・出力」（§39）と、
/// ハーネスの「分析」「構成」（§37）。どれもワークスペースごとに覚える。
/// </summary>
public sealed partial class TerminalSideViewModel : PaneSideViewModel
{
    public TerminalSideViewModel(HarnessPaneViewModel harness)
    {
        Harness = harness;
        harness.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(HarnessPaneViewModel.SelectedTab))
                NotifyTabs();
        };
    }

    /// <summary>「分析」「構成」の中身。どちらを見ているかは <see cref="HarnessPaneViewModel.SelectedTab"/> が持つ。</summary>
    public HarnessPaneViewModel Harness { get; }

    /// <summary>「分析」か「構成」を見ているか。false なら「会話・出力」。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLive), nameof(IsAnalysis), nameof(IsConfig))]
    private bool _showsHarness;

    // タブ（RadioButton）が双方向で結ぶ。外れる側の false は、選ばれた側の true が片付けるので読み捨てる。

    public bool IsLive
    {
        get => !ShowsHarness;
        set { if (value) ShowsHarness = false; }
    }

    public bool IsAnalysis
    {
        get => ShowsHarness && Harness.SelectedTab == HarnessPaneViewModel.TabAnalysis;
        set { if (value) SelectHarnessTab(HarnessPaneViewModel.TabAnalysis); }
    }

    public bool IsConfig
    {
        get => ShowsHarness && Harness.SelectedTab == HarnessPaneViewModel.TabConfig;
        set { if (value) SelectHarnessTab(HarnessPaneViewModel.TabConfig); }
    }

    private void SelectHarnessTab(int tab)
    {
        Harness.SelectedTab = tab;
        ShowsHarness = true;
    }

    private void NotifyTabs()
    {
        OnPropertyChanged(nameof(IsLive));
        OnPropertyChanged(nameof(IsAnalysis));
        OnPropertyChanged(nameof(IsConfig));
    }

    /// <summary>右側を出して、会話・出力かハーネス（最後に見ていた「分析」か「構成」）を見せる。</summary>
    public void Open(bool harness)
    {
        ShowsHarness = harness;
        IsOpen = true;
    }

    public override TerminalSideSnapshot Capture() => new() { IsOpen = IsOpen, Ratio = Ratio, ShowsHarness = ShowsHarness };

    /// <summary>ハーネスの側の復元（<see cref="HarnessPaneViewModel.Restore"/>）のあとに呼ばれること。</summary>
    protected override void RestoreCore(PaneSideSnapshot? snapshot)
    {
        ShowsHarness = snapshot is TerminalSideSnapshot { ShowsHarness: true };
        base.RestoreCore(snapshot);
    }

    partial void OnShowsHarnessChanged(bool value) => NotifyState();
}
