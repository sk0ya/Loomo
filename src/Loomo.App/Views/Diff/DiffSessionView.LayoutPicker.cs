using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace sk0ya.Loomo.App.Views;

/// <summary>
/// 差分の帯の表示形式（左右／統合／全文／通し）の選び口の開け閉め。いまの形式を 1 つだけ出し、マウスを乗せると
/// 4 つが真下に出て、ボタンからも選択肢からも外へ出て少しすると閉じる（Popup の中は別の窓なので、ボタン側の
/// <see cref="UIElement.IsMouseOver"/> には数えられない。選択肢の枠にも同じ出入りを付ける）。
/// キーボードでは押すと開いていまの形式へ焦点を移し、選ぶか Esc で閉じて焦点を戻す。
/// </summary>
public partial class DiffSessionView
{
    /// <summary>外へ出てから閉じるまでの待ち。ボタンと選択肢の間の数 px のすき間を通る間に閉じないため。</summary>
    private DispatcherTimer? _layoutPickerCloseTimer;

    private void LayoutPicker_MouseEnter(object sender, MouseEventArgs e)
    {
        _layoutPickerCloseTimer?.Stop();
        LayoutPickerPopup.IsOpen = true;
    }

    private void LayoutPicker_MouseLeave(object sender, MouseEventArgs e)
    {
        _layoutPickerCloseTimer ??= CreateLayoutPickerCloseTimer();
        _layoutPickerCloseTimer.Stop();
        _layoutPickerCloseTimer.Start();
    }

    private DispatcherTimer CreateLayoutPickerCloseTimer()
    {
        var timer = new DispatcherTimer(DispatcherPriority.Input, Dispatcher) { Interval = TimeSpan.FromMilliseconds(300) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            // 戻ってきた・キーボードで開いて中を動いている間は閉じない。
            if (!LayoutPicker.IsMouseOver && !LayoutPickerList.IsMouseOver && !LayoutPickerList.IsKeyboardFocusWithin)
                LayoutPickerPopup.IsOpen = false;
        };
        return timer;
    }

    private void LayoutPickerButton_Click(object sender, RoutedEventArgs e)
    {
        LayoutPickerPopup.IsOpen = true;
        // マウスなら乗せた時点で開いているので、それ以上は何もしない（焦点を中へ移すと、離れても閉じなくなる）。
        if (InputManager.Current.MostRecentInputDevice is not KeyboardDevice) return;
        // 開いた直後は Popup の中身がまだ並んでいないので、焦点は並んでから移す。
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            var items = LayoutPickerItems.Children.OfType<RadioButton>().ToList();
            (items.FirstOrDefault(r => r.IsChecked == true) ?? items.FirstOrDefault())?.Focus();
        });
    }

    /// <summary>キーボードで開いたあと、焦点がよそへ移ったら閉じる（マウスが乗っている間は開いたまま）。</summary>
    private void LayoutPickerList_IsKeyboardFocusWithinChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is false && !LayoutPicker.IsMouseOver && !LayoutPickerList.IsMouseOver)
            LayoutPickerPopup.IsOpen = false;
    }

    private void LayoutPickerItem_Click(object sender, RoutedEventArgs e) => CloseLayoutPicker();

    private void LayoutPickerPopup_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape:
                CloseLayoutPicker();
                e.Handled = true;
                break;
            case Key.Enter when Keyboard.FocusedElement is RadioButton item:
                item.IsChecked = true;
                CloseLayoutPicker();
                e.Handled = true;
                break;
        }
    }

    private void CloseLayoutPicker()
    {
        _layoutPickerCloseTimer?.Stop();
        var hadFocus = LayoutPickerList.IsKeyboardFocusWithin;
        LayoutPickerPopup.IsOpen = false;
        if (hadFocus) LayoutPickerButton.Focus();
    }
}
