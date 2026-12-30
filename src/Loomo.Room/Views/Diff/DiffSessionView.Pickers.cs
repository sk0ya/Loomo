using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;

namespace sk0ya.Loomo.App.Views;

/// <summary>
/// 差分の帯の選び口（表示形式：左右／統合／全文／通し、空白：比べる／無視）の開け閉め。いまの値を 1 語だけ出し、
/// マウスを乗せると選択肢が真下に出て、ボタンからも選択肢からも外へ出て少しすると閉じる。
/// キーボードでは押すと開いていまの値へ焦点を移し、矢印で動いて Space／Enter で選ぶ・Esc で閉じて焦点を戻す。
/// 選び口はどれも「Grid（根）＞ Button ＋ Popup ＞ Border ＞ StackPanel（RadioButton の並び）」の形で、
/// 押されたものから根を辿って部品を見つける（選び口ごとに処理を書かない）。
/// </summary>
public partial class DiffSessionView
{
    /// <summary>外へ出てから閉じるまでの待ち。ボタンと選択肢の間を通る間に閉じないため。</summary>
    private static readonly TimeSpan PickerCloseDelay = TimeSpan.FromMilliseconds(300);

    private readonly Dictionary<Grid, DispatcherTimer> _pickerCloseTimers = new();

    private sealed record PickerParts(Grid Root, Button Button, Popup Popup, Border List, StackPanel Items);

    /// <summary><paramref name="element"/>（根・ボタン・Popup・枠・選択肢のどれか）から選び口の部品を集める。</summary>
    private static PickerParts? FindPicker(object? element)
    {
        var node = element as DependencyObject;
        while (node is not null && !(node is Grid g && g.Children.OfType<Popup>().Any()))
            node = LogicalTreeHelper.GetParent(node);
        if (node is not Grid root) return null;
        var popup = root.Children.OfType<Popup>().First();
        var button = root.Children.OfType<Button>().FirstOrDefault();
        if (button is null || popup.Child is not Border { Child: StackPanel items } list) return null;
        return new PickerParts(root, button, popup, list, items);
    }

    private void Picker_MouseEnter(object sender, MouseEventArgs e)
    {
        if (FindPicker(sender) is not { } p) return;
        if (_pickerCloseTimers.TryGetValue(p.Root, out var timer)) timer.Stop();
        p.Popup.IsOpen = true;
    }

    private void Picker_MouseLeave(object sender, MouseEventArgs e)
    {
        if (FindPicker(sender) is not { } p) return;
        if (!_pickerCloseTimers.TryGetValue(p.Root, out var timer))
        {
            timer = new DispatcherTimer(DispatcherPriority.Input, Dispatcher) { Interval = PickerCloseDelay };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                // 戻ってきた・キーボードで開いて中を動いている間は閉じない（Popup の中は別の窓なので、
                // 根の IsMouseOver には数えられない。枠の方も見る）。
                if (!p.Root.IsMouseOver && !p.List.IsMouseOver && !p.List.IsKeyboardFocusWithin)
                    p.Popup.IsOpen = false;
            };
            _pickerCloseTimers[p.Root] = timer;
        }
        timer.Stop();
        timer.Start();
    }

    private void PickerButton_Click(object sender, RoutedEventArgs e)
    {
        if (FindPicker(sender) is not { } p) return;
        p.Popup.IsOpen = true;
        // マウスなら乗せた時点で開いているので、それ以上は何もしない（焦点を中へ移すと、離れても閉じなくなる）。
        if (InputManager.Current.MostRecentInputDevice is not KeyboardDevice) return;
        // 開いた直後は Popup の中身がまだ並んでいないので、焦点は並んでから移す。
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            var items = p.Items.Children.OfType<RadioButton>().ToList();
            (items.FirstOrDefault(r => r.IsChecked == true) ?? items.FirstOrDefault())?.Focus();
        });
    }

    /// <summary>キーボードで開いたあと、焦点がよそへ移ったら閉じる（マウスが乗っている間は開いたまま）。</summary>
    private void PickerList_IsKeyboardFocusWithinChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is false && FindPicker(sender) is { } p && !p.Root.IsMouseOver && !p.List.IsMouseOver)
            p.Popup.IsOpen = false;
    }

    private void PickerItem_Click(object sender, RoutedEventArgs e) => ClosePicker(FindPicker(sender));

    private void PickerPopup_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        var p = FindPicker(sender);
        switch (e.Key)
        {
            case Key.Escape:
                ClosePicker(p);
                e.Handled = true;
                break;
            case Key.Enter when Keyboard.FocusedElement is RadioButton item:
                item.IsChecked = true;
                ClosePicker(p);
                e.Handled = true;
                break;
        }
    }

    private void ClosePicker(PickerParts? p)
    {
        if (p is null) return;
        if (_pickerCloseTimers.TryGetValue(p.Root, out var timer)) timer.Stop();
        var hadFocus = p.List.IsKeyboardFocusWithin;
        p.Popup.IsOpen = false;
        if (hadFocus) p.Button.Focus();
    }
}
