using System.Windows.Controls;
using sk0ya.Loomo.App.ViewModels;

namespace sk0ya.Loomo.App.Views;

/// <summary>設定画面の中身（左カテゴリナビ＋右内容）。DataContext は <see cref="ShellViewModel"/>（部屋が単独で動くとき）か、箱の BoxSettingsViewModel。
/// 独立ウィンドウ <see cref="SettingsWindow"/> に載せて使う（移動・リサイズは OS のウィンドウ操作に任せる）。
/// 閉じる／Esc の扱いはウィンドウ側の責務。キーボードショートカットは別ウィンドウ（<see cref="KeybindingsView"/>）。</summary>
public partial class SettingsView : UserControl
{
    public SettingsView() => InitializeComponent();

    /// <summary>「自分で作る…」：押した欄（Tag＝種類）の自分のテーマの編集画面を開く（モードレス・1 枚だけ）。</summary>
    /// <summary>カラーテーマのタイル：開いたとき、いまのテーマのタイルが見えるところまで送る（並びの下の方だと見えなかった）。</summary>
    private void OnThemeTilesLoaded(object sender, System.Windows.RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.ListBox { SelectedItem: { } item } list)
            list.ScrollIntoView(item);
    }

    private void OnOpenUserThemeEditor(object sender, System.Windows.RoutedEventArgs e)
    {
        if (DataContext is IUserThemeOwner vm)
            UserThemeEditorView.Open(System.Windows.Window.GetWindow(this), vm.Appearance,
                sender is System.Windows.FrameworkElement { Tag: string tag } && System.Enum.TryParse<sk0ya.Loomo.App.Services.CustomThemeKind>(tag, out var kind)
                    ? kind : sk0ya.Loomo.App.Services.CustomThemeKind.App);
    }
}
