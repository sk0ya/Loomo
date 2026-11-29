using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.CSharp.Refactoring;

namespace sk0ya.Loomo.App.Views;

/// <summary>
/// C# の「シグネチャの変更」を組み立てるモーダルダイアログ（設計書 §32.5）。
/// 並べ替え・改名・型変更・既定値・追加・削除だけを扱い、**実際の書き換えは行わない**——
/// 宣言と呼び出し元の編集は <see cref="CSharpSignatureRefactoring"/> が作る。
/// </summary>
public partial class ChangeSignatureDialog : Window
{
    private readonly ObservableCollection<SignatureParameterRowVm> _rows;
    private readonly MethodSignature _signature;

    public ChangeSignatureDialog(MethodSignature signature)
    {
        InitializeComponent();
        _signature = signature;
        _rows = [.. signature.Parameters.Select((p, i) => new SignatureParameterRowVm(i, p))];

        CurrentSignatureText.Text = signature.Display;
        ReturnTypeBox.Text = signature.ReturnType;
        // コンストラクターに戻り値型は無い。空欄を編集させて無効な入力を作らせない。
        ReturnTypeBox.IsEnabled = !signature.IsConstructor;
        ParameterList.DataContext = _rows;
    }

    /// <summary>OK で確定した変更内容。キャンセル時は null。</summary>
    public SignatureChange? Result { get; private set; }

    private void OnMoveUp(object sender, RoutedEventArgs e) => Move(-1);
    private void OnMoveDown(object sender, RoutedEventArgs e) => Move(+1);

    private void Move(int delta)
    {
        if (ParameterList.SelectedItem is not SignatureParameterRowVm row) return;
        if (OrderedItemMovePolicy.Move(_rows, _rows.IndexOf(row), delta) is not null)
            ParameterList.SelectedItem = row;
    }

    private void OnAdd(object sender, RoutedEventArgs e)
    {
        var row = new SignatureParameterRowVm(
            SignatureParameterChange.Added, new SignatureParameter("value", "int"));
        _rows.Add(row);
        ParameterList.SelectedItem = row;
    }

    private void OnRemove(object sender, RoutedEventArgs e)
    {
        if (ParameterList.SelectedItem is SignatureParameterRowVm row) _rows.Remove(row);
    }

    private void OnOk(object sender, RoutedEventArgs e)
    {
        var change = CSharpSignatureInputPolicy.BuildChange(
            _signature.IsConstructor, ReturnTypeBox.Text, _rows.Select(row => row.ToChange()));

        if (CSharpSignatureInputPolicy.Validate(change) is { } error)
        {
            ErrorText.Text = error;
            ErrorText.Visibility = Visibility.Visible;
            return;
        }
        Result = change;
        DialogResult = true;
    }

}
