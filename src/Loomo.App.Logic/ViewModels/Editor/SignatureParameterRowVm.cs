using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.CSharp.Refactoring;

namespace sk0ya.Loomo.App.ViewModels;

/// <summary>シグネチャ変更ダイアログの1行。<see cref="OriginalIndex"/> は元の並びでの位置で、
/// 並べ替えても持ち回る——これが「どの実引数を運ぶか」の唯一の手がかり。</summary>
public sealed partial class SignatureParameterRowVm : ObservableObject
{
    public SignatureParameterRowVm(int originalIndex, SignatureParameter parameter)
    {
        OriginalIndex = originalIndex;
        _modifiers = parameter.Modifiers;
        _type = parameter.Type;
        _name = parameter.Name;
        _defaultValue = parameter.DefaultValue ?? "";
    }

    public int OriginalIndex { get; }
    public bool IsNew => OriginalIndex == SignatureParameterChange.Added;

    [ObservableProperty] private string _modifiers;
    [ObservableProperty] private string _type;
    [ObservableProperty] private string _name;
    [ObservableProperty] private string _defaultValue;

    /// <summary>追加したパラメーターに対して、既存の呼び出し元へ書き込む式。</summary>
    [ObservableProperty] private string _callSiteArgument = "";

    public SignatureParameterChange ToChange()
        => CSharpSignatureInputPolicy.ToChange(
            OriginalIndex, Modifiers, Type, Name, DefaultValue, CallSiteArgument);
}
