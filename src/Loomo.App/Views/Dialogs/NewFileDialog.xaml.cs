using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.App.ViewModels;

namespace sk0ya.Loomo.App.Views;

/// <summary>新規ファイルの窓。テンプレート（同梱・自分の・dotnet new・Rider・Visual Studio）を選び、名前を打って作る。
/// 振る舞いは <see cref="NewFileDialogViewModel"/>。ここは窓の開け閉めとキー操作だけ。</summary>
public partial class NewFileDialog : Window
{
    private readonly NewFileDialogViewModel _vm;

    private NewFileDialog(NewFileDialogViewModel vm)
    {
        InitializeComponent();
        SourceInitialized += (_, _) => MaximizedWorkArea.Attach(this);   // 最大化（Win+↑ など）でタスクバーの上まで覆わない
        _vm = vm;
        DataContext = vm;
        if (vm.IsCompact)
        {
            // 名前だけ聞く形：一覧を出さず、プレビューを幅いっぱいに。
            Width = 560;
            Height = 420;
            Grid.SetColumn(PreviewPanel, 0);
            Grid.SetColumnSpan(PreviewPanel, 3);
        }
        vm.Completed += (_, _) => DialogResult = true;
        Loaded += async (_, _) =>
        {
            NameBox.Focus();
            NameBox.SelectAll();
            if (TemplateList.SelectedItem is { } selected)
                TemplateList.ScrollIntoView(selected);
            await vm.LoadMoreAsync();
        };
    }

    /// <summary>単体描画ハーネス用：窓を開かずに中身だけを取り出す（tools/ViewHarness の new-file-dialog）。</summary>
    public static FrameworkElement CreateContentForPreview(NewFileDialogViewModel vm)
    {
        var dialog = new NewFileDialog(vm);
        var content = (FrameworkElement)dialog.Content;
        dialog.Content = null;
        content.DataContext = vm;
        return content;
    }

    /// <summary>窓を開き、作れたものを返す。やめたら null。</summary>
    public static NewFileCreation? Prompt(Window? owner, NewFileDialogRequest request)
    {
        var dialog = new NewFileDialog(new NewFileDialogViewModel(request)) { Owner = owner };
        return dialog.ShowDialog() == true ? dialog._vm.Result : null;
    }

    private void OnNameBoxPreviewKeyDown(object sender, KeyEventArgs e)
    {
        // 名前の欄から手を離さずに一覧を選べるように。
        if (_vm.IsCompact || Keyboard.Modifiers != ModifierKeys.None)
            return;
        var delta = e.Key switch { Key.Down => 1, Key.Up => -1, Key.PageDown => 10, Key.PageUp => -10, _ => 0 };
        if (delta == 0)
            return;
        _vm.MoveSelection(delta);
        if (TemplateList.SelectedItem is { } selected)
            TemplateList.ScrollIntoView(selected);
        e.Handled = true;
    }

    private void OnTemplateDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (_vm.CreateCommand.CanExecute(null))
            _vm.CreateCommand.Execute(null);
        else
            NameBox.Focus();
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape)
            return;
        e.Handled = true;
        CloseOrStop();
    }

    private void OnCancelClicked(object sender, RoutedEventArgs e) => CloseOrStop();

    private void OnCloseClicked(object sender, RoutedEventArgs e) => CloseOrStop();

    /// <summary>dotnet new の作成中なら止めるだけ（窓は残して結果を見せる）。そうでなければ閉じる。</summary>
    private void CloseOrStop()
    {
        if (!_vm.CancelRunning())
            DialogResult = false;
    }
}
