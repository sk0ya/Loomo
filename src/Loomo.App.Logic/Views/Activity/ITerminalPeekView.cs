using System.Windows;

namespace sk0ya.Loomo.App.Views;

/// <summary>覗き窓（§24.108）の中身（実体は TerminalPeekView）。<see cref="TerminalPeekPopup"/> はこれを載せて出し入れする。</summary>
internal interface ITerminalPeekView
{
    /// <summary>ポップアップに載せる要素（中身そのもの）。DataContext に覗くターミナルの ViewModel を置く。</summary>
    FrameworkElement Element { get; }

    /// <summary>中身から閉じたいと言われた（Esc・閉じるボタン）。</summary>
    event EventHandler? CloseRequested;

    /// <summary>開いた直後に入力欄へフォーカスを置く。</summary>
    void FocusInput();
}
