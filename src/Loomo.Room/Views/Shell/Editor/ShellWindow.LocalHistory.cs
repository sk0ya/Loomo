namespace sk0ya.Loomo.App.Views;

/// <summary>
/// ShellWindow: ローカル履歴（§36）の配線。中身は <see cref="LocalHistoryFeature"/>（部屋の窓口を通してタブ・パレット・Diff に触れる）。
/// </summary>
public partial class ShellWindow
{
    private LocalHistoryFeature? _localHistoryFeature;

    /// <summary>エディタを開いた時点から記録するので、最初に触れたときに作る。</summary>
    private LocalHistoryFeature LocalHistory => _localHistoryFeature ??= new LocalHistoryFeature(_workspace, this, this, this, this, this);
}