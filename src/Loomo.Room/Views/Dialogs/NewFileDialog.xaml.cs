using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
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
            FocusFirstInput();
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

    /// <summary>エクスプローラーとファイル一覧のファイル操作が使う窓の組。</summary>
    internal static readonly FileDialogs FileDialogs = new(Prompt, SaveTemplateDialog.PromptAsync, FileConflictDialog.Show);

    /// <summary>窓を開き、作れたものを返す。やめたら null。</summary>
    public static NewFileCreation? Prompt(Window? owner, NewFileDialogRequest request)
    {
        var dialog = new NewFileDialog(new NewFileDialogViewModel(request)) { Owner = owner };
        return dialog.ShowDialog() == true ? dialog._vm.Result : null;
    }

    /// <summary>名前か、テンプレートが聞く最初の欄へ。</summary>
    private void FocusFirstInput() => InputPanel.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));

    private void OnInputPreviewKeyDown(object sender, KeyEventArgs e)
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
        // 欄が入れ替わると焦点の行き先が消え、WPF が Input の優先度で次の欄（絞り込み）へ移す。
        // そのあとで最初の欄へ戻す（続けて ↑↓ で選べる）。
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            if (!InputPanel.IsKeyboardFocusWithin)
                FocusFirstInput();
        });
        e.Handled = true;
    }

    private void OnTemplateDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (_vm.CreateCommand.CanExecute(null))
            _vm.CreateCommand.Execute(null);
        else
            FocusFirstInput();
    }

    /// <summary>自分のテンプレートの右クリック：編集（ファイルが複数なら選ぶ）・フォルダーを開く・削除。</summary>
    private void OnTemplateContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        if (_vm.SelectedTemplate is not { UserPath: { } path } template)
        {
            e.Handled = true;
            return;
        }
        var menu = TemplateList.ContextMenu!;
        menu.Items.Clear();
        var files = NewFileDialogViewModel.EditableFiles(template);
        if (_vm.OpenFile is not null && files.Count > 0)
        {
            var edit = new MenuItem { Header = "編集" };
            if (files.Count == 1)
                edit.Click += (_, _) => EditFile(files[0]);
            else
                foreach (var file in files.Take(30))
                {
                    // 名前の _ がアクセスキーに化けて消えないよう、文字は TextBlock で渡す。
                    var item = new MenuItem { Header = new TextBlock { Text = Path.GetRelativePath(path, file) } };
                    item.Click += (_, _) => EditFile(file);
                    edit.Items.Add(item);
                }
            menu.Items.Add(edit);
        }
        var reveal = new MenuItem { Header = "エクスプローラーで開く" };
        reveal.Click += (_, _) => FileExplorerLauncher.OpenInExplorer(Directory.Exists(path) ? path : Path.GetDirectoryName(path)!);
        menu.Items.Add(reveal);
        menu.Items.Add(new Separator());
        var delete = new MenuItem { Header = "削除" };
        delete.Click += (_, _) =>
        {
            if (LoomoMessageBox.Show(this, $"テンプレート「{template.Title}」をごみ箱へ移しますか？", "テンプレートの削除",
                    MessageBoxButton.OKCancel, MessageBoxImage.Warning) == MessageBoxResult.OK)
                _vm.DeleteUserTemplate(template);
        };
        menu.Items.Add(delete);
    }

    private void EditFile(string file)
    {
        DialogResult = false;
        _vm.OpenFile?.Invoke(file);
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
