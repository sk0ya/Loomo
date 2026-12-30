using CommunityToolkit.Mvvm.ComponentModel;
using sk0ya.Loomo.App.Services;

namespace sk0ya.Loomo.App.ViewModels;

/// <summary>
/// Terminal ペインの右側に出すターミナルサポート（§39.6）の開閉・幅・選んでいるタブ。タブは「会話・出力」（§39）と、
/// ハーネスの「分析」「構成」（§37）。どれもワークスペースごとに覚える。
/// </summary>
public sealed partial class TerminalSideViewModel : ObservableObject
{
    public const double DefaultRatio = 0.5;
    private const double MinRatio = 0.1;
    private const double MaxRatio = 0.9;

    private bool _restoring;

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

    [ObservableProperty] private bool _isOpen;

    /// <summary>ペインの幅のうち右側が占める割合。</summary>
    [ObservableProperty] private double _ratio = DefaultRatio;

    /// <summary>「分析」か「構成」を見ているか。false なら「会話・出力」。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLive), nameof(IsAnalysis), nameof(IsConfig))]
    private bool _showsHarness;

    /// <summary>開閉・幅・タブが変わった（ワークスペースへ保存する合図）。</summary>
    public event EventHandler? StateChanged;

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

    /// <summary>右側の割合を足し引きする（キーボードでの幅の変更）。</summary>
    public void Resize(double delta) => Ratio += delta;

    public TerminalSideSnapshot Capture() => new() { IsOpen = IsOpen, Ratio = Ratio, ShowsHarness = ShowsHarness };

    /// <summary>ハーネスの側の復元（<see cref="HarnessPaneViewModel.Restore"/>）のあとに呼ぶ。</summary>
    public void Restore(TerminalSideSnapshot? snapshot)
    {
        _restoring = true;
        try
        {
            Ratio = snapshot?.Ratio ?? DefaultRatio;
            ShowsHarness = snapshot?.ShowsHarness ?? false;
            IsOpen = snapshot?.IsOpen ?? false;
        }
        finally
        {
            _restoring = false;
        }
    }

    partial void OnIsOpenChanged(bool value) => NotifyState();
    partial void OnShowsHarnessChanged(bool value) => NotifyState();

    partial void OnRatioChanged(double value)
    {
        var fixedRatio = double.IsFinite(value) ? Math.Clamp(value, MinRatio, MaxRatio) : DefaultRatio;
        if (fixedRatio != value)
        {
            Ratio = fixedRatio;
            return;
        }
        NotifyState();
    }

    private void NotifyState()
    {
        if (!_restoring)
            StateChanged?.Invoke(this, EventArgs.Empty);
    }
}
