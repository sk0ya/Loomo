using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.App.ViewModels;

namespace sk0ya.Loomo.App.Views;

/// <summary>
/// GitSessionView: 左列のツリー（§24.17.3）の、ふだん畳んでおく絞り込み欄。
/// </summary>
public partial class GitSessionView
{
    /// <summary>絞り込み欄を開いているか（文字を打った／"/"）。フォーカスが外れたら畳む。</summary>
    private bool _branchFilterOpen;

    // ===== 絞り込み欄（ふだん畳む）=====

    /// <summary>
    /// 絞り込み欄を開いて入力欄へ。<paramref name="typed"/> はツリーで打った文字で、そのまま欄の続きに入れる
    /// （VS Code のツリー検索と同じ。打った1文字目を捨てない）。"/" からは null＝既存の語を選択状態に。
    /// </summary>
    private void OpenBranchFilter(string? typed)
    {
        _branchFilterOpen = true;
        UpdateBranchFilterRow();
        BranchFilterRow.UpdateLayout();
        BranchFilterBox.Focus();
        if (typed is null)
        {
            BranchFilterBox.SelectAll();
            return;
        }
        BranchFilterBox.Text += typed;
        BranchFilterBox.CaretIndex = BranchFilterBox.Text.Length;
    }

    private void OnBranchListTextInput(object sender, TextCompositionEventArgs e)
    {
        if (e.Text is not { Length: > 0 } text || char.IsControl(text[0]) || char.IsWhiteSpace(text[0]) || text == "/")
            return;
        if ((Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Alt)) != 0)
            return;
        e.Handled = true;
        OpenBranchFilter(text);
    }

    private void OnBranchFilterLostFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        _branchFilterOpen = false;
        UpdateBranchFilterRow();
    }

    /// <summary>欄を出すのは、開いている間・フォーカスがある間・<b>絞り込みが効いている間</b>
    /// （畳んだ拍子に効いている語ごと見えなくなると、ブランチが消えたように見える）。</summary>
    private void UpdateBranchFilterRow()
        => BranchFilterRow.Visibility = _branchFilterOpen || BranchFilterBox.IsKeyboardFocusWithin
            || Vm?.HasPaneBranchFilter == true
            ? Visibility.Visible : Visibility.Collapsed;

    private void OnVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(GitSessionViewModel.HasPaneBranchFilter))
            UpdateBranchFilterRow();
    }
}
