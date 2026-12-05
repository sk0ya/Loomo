using System.Windows;

namespace sk0ya.Loomo.Tests;

/// <summary>
/// テストで出す本物の窓。視覚ツリー・レイアウト・フォーカスを確かめるには表示が要るが、人の画面に見える必要は無い——
/// 画面の外に置き、タスクバーにも出さず、既定ではアクティブにしない（テストを流している間に人の入力を奪わない）。
/// </summary>
internal static class TestWindows
{
    /// <summary>どのモニタ構成でも画面の外になる位置（-32000 は Windows が最小化した窓に使う座標なので避ける）。</summary>
    public const double Offscreen = -10000;

    /// <summary>画面の外に置く（表示はしない）。製品コードが窓を出すときのため。</summary>
    public static T PlaceOffscreen<T>(this T window) where T : Window
    {
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Left = Offscreen;
        window.Top = Offscreen;
        window.ShowInTaskbar = false;
        return window;
    }

    /// <summary>画面の外で表示する。<paramref name="activate"/> はキーボードのフォーカスを確かめるテストだけ
    /// （アクティブな窓でないとキーボードのフォーカスが乗らない）。</summary>
    public static T ShowOffscreen<T>(this T window, bool activate = false) where T : Window
    {
        window.PlaceOffscreen();
        window.ShowActivated = activate;
        window.Show();
        return window;
    }
}
