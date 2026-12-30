using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.App.ViewModels;

namespace sk0ya.Loomo.App.Views;

/// <summary>選んだファイル・フォルダーを自分のテンプレートにする窓（§3）。
/// 振る舞いは <see cref="SaveTemplateDialogViewModel"/>。ここは窓の開け閉めだけ。</summary>
public partial class SaveTemplateDialog : Window
{
    private SaveTemplateDialog(SaveTemplateDialogViewModel vm)
    {
        InitializeComponent();
        SourceInitialized += (_, _) => MaximizedWorkArea.Attach(this);
        DataContext = vm;
        vm.Completed += (_, _) => DialogResult = true;
        Loaded += (_, _) =>
        {
            TitleBox.Focus();
            TitleBox.SelectAll();
        };
    }

    /// <summary>単体描画ハーネス用：窓を開かずに中身だけを取り出す（tools/ViewHarness の save-template-dialog）。</summary>
    public static FrameworkElement CreateContentForPreview(SaveTemplateDialogViewModel vm)
    {
        var dialog = new SaveTemplateDialog(vm);
        var content = (FrameworkElement)dialog.Content;
        dialog.Content = null;
        content.DataContext = vm;
        return content;
    }

    /// <summary>読んで窓を開く。読めない・多すぎるときは理由を知らせて開かない。</summary>
    public static async Task PromptAsync(Window? owner, IReadOnlyList<string> paths)
    {
        IReadOnlyList<TemplateSourceFile> sources;
        try
        {
            sources = await Task.Run(() => TemplateMaker.ReadSources(paths));
        }
        catch (InvalidOperationException ex)
        {
            ToastService.Error($"テンプレートにできません。{ex.Message}");
            return;
        }
        var vm = new SaveTemplateDialogViewModel(sources, SaveTemplateDialogViewModel.SuggestTitle(paths));
        if (new SaveTemplateDialog(vm) { Owner = owner }.ShowDialog() == true)
            ToastService.Info($"テンプレート「{vm.SavedTitle}」を保存しました。「新規ファイル…」の一覧から使えます。");
    }

    private void OnCloseClicked(object sender, RoutedEventArgs e) => DialogResult = false;
}
