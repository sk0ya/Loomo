using System.Windows.Controls.Primitives;

namespace sk0ya.Loomo.App.Views;

/// <summary>
/// 窓の縁をドラッグして大きさを変えている間だけ、キー入力の焦点をテキスト欄から窓そのものへ預け、離したら戻す。
/// <para>
/// 焦点のあるテキスト欄（ターミナルの入力の受け口＝隠した RichTextBox も含む）では、WPF がキャレットの点滅を
/// アニメーションとして回し続ける。アニメーションが動いている間の描画は毎回画面の書き換え（垂直同期）を待つので、
/// 縁を引きずる 1 歩ごとの処理が書き換え 2 回分（約 33ms）に延びる。間に合わないコマでは DWM が古い中身を新しい
/// 窓の位置に出すため、上辺・左辺を引きずると中身が前の位置と新しい位置を行き来してチカチカしていた
/// （実測：上辺のドラッグで中身の位置が逆戻りしたコマ 約 100 → 焦点を外すと 1〜14、遅れも 4〜5px → 1px 未満）。
/// </para>
/// <para>
/// 大きさを変えている間（WM_SIZING が来てから WM_EXITSIZEMOVE まで）だけなので、窓を動かすだけのときは何もしない。
/// 戻す先が消えた・隠れたときは戻さない。預けている間はターミナルのカーソルが焦点の無い形（中抜き）になる。
/// </para>
/// </summary>
internal static class LiveResizeFocusPark
{
    private const int WM_SIZING = 0x0214;
    private const int WM_EXITSIZEMOVE = 0x0232;

    /// <summary>HWND ができたら（OnSourceInitialized で）一度呼ぶ。</summary>
    internal static void Attach(Window window)
    {
        if (PresentationSource.FromVisual(window) is not HwndSource source)
            return;
        IInputElement? parked = null;
        source.AddHook((IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled) =>
        {
            if (msg == WM_SIZING && parked is null && ShouldPark(Keyboard.FocusedElement, window))
            {
                parked = Keyboard.FocusedElement;
                // 論理フォーカスも窓へ移す。窓が焦点を受け取ると WPF は論理フォーカス（さっきのテキスト欄）へ
                // 戻してしまうので、Keyboard.Focus(window) だけでは預けられない。
                FocusManager.SetFocusedElement(window, window);
                Keyboard.Focus(window);
            }
            else if (msg == WM_EXITSIZEMOVE && parked is not null)
            {
                var target = parked;
                parked = null;
                if (target is UIElement { IsVisible: true, IsEnabled: true } element && Window.GetWindow(element) == window)
                    Keyboard.Focus(element);
            }
            return IntPtr.Zero;
        });
    }

    /// <summary>預けるのは、この窓の中でキャレットを出しているテキスト欄に焦点があるときだけ。</summary>
    internal static bool ShouldPark(IInputElement? focused, Window window)
        => focused is TextBoxBase { IsReadOnly: false } textBox && Window.GetWindow(textBox) == window;
}
