using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Editor.Core.Formatting;
using sk0ya.Loomo.Services.Formatting;

namespace sk0ya.Loomo.App.ViewModels;

/// <summary>
/// 設定オーバーレイ「整形 (Formatter)」セクションの ViewModel。エディタの拡張子→CLI 対応表
/// （<c>FormatterRegistry</c>）を、Loomo のカタログ（導入コマンド・手順URL）と PATH 検出に重ねて
/// 一覧化し、インストール・適用/解除・カスタム追加/削除を提供する。割り当てそのものの永続化は
/// エディタ側が担うため、ここは表示と操作の橋渡しに徹する（言語サーバー設定の双子）。
/// </summary>
public sealed partial class FormatterSettingsViewModel : ToolSettingsViewModel
{
    private readonly FormatterManagementService _service;

    public RowCollection<FormatterRowViewModel> Formatters { get; } = new();

    public FormatterSettingsViewModel(FormatterManagementService service) => _service = service;

    public override void Refresh() => Formatters.ReplaceAll(_service.GetRows().Select(row => new FormatterRowViewModel(this, row, _service)));

    protected override string Example => ".cs / csharpier";

    protected override string AddOrUpdate(string extension, string executable, string[] args)
    {
        _service.AddOrUpdate(extension, executable, args);
        return $"{FormatterRegistry.NormalizeExt(extension)} → {executable} を追加しました（:Format で使われます）。";
    }
}

/// <summary>整形フォーマッタ一覧の1行。インストール／適用／解除／手順を開く操作を持つ。</summary>
public sealed partial class FormatterRowViewModel(FormatterSettingsViewModel owner, FormatterRow row, FormatterManagementService service)
    : ToolRowViewModel(owner, row.DisplayName, row.Executable, row.Args, row.Installed, row.InstallCommand, row.DocsUrl, service.RunInstall)
{
    public string ExtensionsLabel => row.ExtensionsLabel;
    public bool Configured => row.Configured;
    public bool IsCustom => row.IsCustom;

    /// <summary>状況バッジ文言（導入状況＋適用状況）。</summary>
    public string StatusBadge =>
        (Installed ? "導入済み" : "未導入") + (Configured ? "・適用中" : "");

    /// <summary>由来ラベル（既知/カスタム）。</summary>
    public string OriginLabel => IsCustom ? "カスタム" : "既知";

    /// <summary>「適用」ボタンを出すか（カタログ行で未適用のとき）。</summary>
    public bool CanApply => !IsCustom && !Configured;

    /// <summary>「解除」ボタンを出すか（適用中のとき。カスタムは常に解除可）。</summary>
    public bool CanUnapply => Configured;

    /// <summary>解除ボタンの文言。</summary>
    public string UnapplyLabel => IsCustom ? "削除" : "解除";

    /// <summary>カタログのフォーマッタを対象拡張子へ割り当てる。</summary>
    [RelayCommand]
    private void Apply()
    {
        if (FormatterCatalog.ByExecutable(row.Executable) is not { } info) return;
        service.Apply(info);
        Done($"{DisplayName} を {info.Extensions.Length} 拡張子に適用しました（:Format で使われます）。");
    }

    /// <summary>適用中の割り当てを外す（カスタム行はその拡張子の登録を削除）。</summary>
    [RelayCommand]
    private void Unapply()
    {
        if (IsCustom)
        {
            if (service.Remove(row.Key))
                Done($"{row.Key} の整形設定を削除しました。");
        }
        else if (FormatterCatalog.ByExecutable(row.Executable) is { } info)
        {
            service.Unapply(info);
            Done($"{DisplayName} の割り当てを解除しました。");
        }
    }
}
