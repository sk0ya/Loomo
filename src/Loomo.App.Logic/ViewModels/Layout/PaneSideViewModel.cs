using CommunityToolkit.Mvvm.ComponentModel;
using sk0ya.Loomo.App.Services;

namespace sk0ya.Loomo.App.ViewModels;

/// <summary>
/// ペインの右側に添える面の開閉と幅。Browser ペインのブラウザサポート（§41.1.1）はこれだけを使い、
/// Terminal ペインのターミナルサポート（§39.6.1）はタブを足して使う。ワークスペースごとに覚える。
/// </summary>
public partial class PaneSideViewModel : ObservableObject
{
    public const double DefaultRatio = 0.5;
    private const double MinRatio = 0.1;
    private const double MaxRatio = 0.9;

    private bool _restoring;

    [ObservableProperty] private bool _isOpen;

    /// <summary>ペインの幅のうち右側が占める割合。</summary>
    [ObservableProperty] private double _ratio = DefaultRatio;

    /// <summary>開閉・幅など覚えておくものが変わった（ワークスペースへ保存する合図）。</summary>
    public event EventHandler? StateChanged;

    /// <summary>右側の割合を足し引きする（キーボードでの幅の変更）。</summary>
    public void Resize(double delta) => Ratio += delta;

    public virtual PaneSideSnapshot Capture() => new() { IsOpen = IsOpen, Ratio = Ratio };

    /// <summary>覚えていた状態へ戻す。null（旧データ・新しい部屋）は閉じた状態。保存の合図は出さない。</summary>
    public void Restore(PaneSideSnapshot? snapshot)
    {
        _restoring = true;
        try
        {
            RestoreCore(snapshot);
        }
        finally
        {
            _restoring = false;
        }
    }

    protected virtual void RestoreCore(PaneSideSnapshot? snapshot)
    {
        Ratio = snapshot?.Ratio ?? DefaultRatio;
        IsOpen = snapshot?.IsOpen ?? false;
    }

    partial void OnIsOpenChanged(bool value) => NotifyState();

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

    protected void NotifyState()
    {
        if (!_restoring)
            StateChanged?.Invoke(this, EventArgs.Empty);
    }
}
