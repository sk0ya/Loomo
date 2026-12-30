using System.Windows.Input;
using sk0ya.Loomo.App.Services;

namespace sk0ya.Loomo.App.Views;

/// <summary>Git ペインのキーボード操作のイベント入口。判定は GitSessionKeyboardMapper、操作は GitSessionKeyboardController が持つ。</summary>
public partial class GitSessionView
{
    private GitSessionKeyboardController _keyboardController = null!;

    private void OnBranchFilterKeyDown(object sender, KeyEventArgs e)
        => _keyboardController.OnBranchFilterKeyDown(sender, e);

    private async void OnBranchListKeyDown(object sender, KeyEventArgs e)
        => await _keyboardController.OnBranchListKeyDownAsync(sender, e);

    public void FocusCommitList() => _keyboardController.FocusCommitList();

    private void OnLogListLostFocus(object sender, KeyboardFocusChangedEventArgs e)
        => _keyboardController.OnLogListLostFocus(sender, e);

    private void OnLogListKeyDown(object sender, KeyEventArgs e)
        => _keyboardController.OnLogListKeyDown(sender, e);
}
