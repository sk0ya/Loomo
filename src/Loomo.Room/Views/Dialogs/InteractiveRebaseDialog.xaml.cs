using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using CommunityToolkit.Mvvm.ComponentModel;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.Services;

namespace sk0ya.Loomo.App.Views;

/// <summary>
/// インタラクティブリベースの計画（順序・アクション・reword メッセージ）を組み立てるモーダルダイアログ。
/// 実際の git 実行は呼び出し側（<see cref="GitSessionView"/>）が <see cref="GitSessionViewModel"/> 経由で行う。
/// </summary>
public partial class InteractiveRebaseDialog : Window
{
    private readonly ObservableCollection<RebaseRowVm> _rows;

    private InteractiveRebaseDialog(IReadOnlyList<RebasePlanEntry> candidates)
    {
        InitializeComponent();
        _rows = new ObservableCollection<RebaseRowVm>(candidates.Select(c => new RebaseRowVm(c)));
        DataContext = _rows;
    }

    /// <summary>ダイアログを開き、確定した計画と reword メッセージを返す。キャンセル時は null。</summary>
    public static (IReadOnlyList<RebasePlanEntry> Plan, IReadOnlyDictionary<string, string> Messages)? Show(
        Window? owner, IReadOnlyList<RebasePlanEntry> candidates)
    {
        var dialog = new InteractiveRebaseDialog(candidates) { Owner = owner };
        if (dialog.ShowDialog() != true)
            return null;

        var (plan, rewordMessages) = InteractiveRebasePlanPolicy.Build(dialog._rows.Select(row => row.ToEdit()));
        var messages = InteractiveRebasePlanPolicy.NonEmptyMessages(rewordMessages);
        return (plan, messages);
    }

    private RebaseRowVm? SelectedRow => RowsList.SelectedItem as RebaseRowVm;

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e) =>
        EditMessageButton.IsEnabled = SelectedRow is { Action: RebaseAction.Reword };

    private void OnMoveUp(object sender, RoutedEventArgs e) => MoveSelected(-1);

    private void OnMoveDown(object sender, RoutedEventArgs e) => MoveSelected(+1);

    private void MoveSelected(int offset)
    {
        var (from, to) = (RowsList.SelectedIndex, RowsList.SelectedIndex + offset);
        if (from < 0 || to < 0 || to >= _rows.Count) return;
        _rows.Move(from, to);
        RowsList.SelectedIndex = to;
    }

    private void OnEditMessage(object sender, RoutedEventArgs e)
    {
        if (SelectedRow is not { Action: RebaseAction.Reword } row)
            return;
        var message = InputDialog.Prompt(this, "コミットメッセージ",
            $"{row.ShortHash} の新しいメッセージを入力してください。", row.Message ?? row.Subject, multiline: true);
        if (message is not null)
            row.Message = message;
    }

    private void OnOk(object sender, RoutedEventArgs e)
    {
        var (plan, rewordMessages) = InteractiveRebasePlanPolicy.Build(_rows.Select(row => row.ToEdit()));
        if (InteractiveRebasePlanPolicy.Validate(plan, rewordMessages) is { } error)
        {
            ShowError(error);
            return;
        }

        DialogResult = true;
    }

    private void ShowError(string text)
    {
        ErrorText.Text = text;
        ErrorText.Visibility = Visibility.Visible;
    }
}
