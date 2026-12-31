using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.App.Views;

namespace sk0ya.Loomo.Tests;

/// <summary>ファイル一覧が、多くのファイルのあるフォルダーで画面に出る行だけを作ること（全行を作ると開いた瞬間に固まる）。</summary>
[Collection(WpfViewTests.Name)]
public sealed class FilesColumnVirtualizationTests(WpfViewHost host)
{
    [Theory]
    [InlineData(FilesDisplayMode.Details, FilesGroupBy.None)]
    [InlineData(FilesDisplayMode.List, FilesGroupBy.None)]
    [InlineData(FilesDisplayMode.Details, FilesGroupBy.Type)]
    public void 縦に並べる表示は見えている行だけを作る(FilesDisplayMode mode, FilesGroupBy group) => host.Run(() =>
    {
        var root = Path.Combine(Path.GetTempPath(), $"loomo-files-many-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            for (var i = 0; i < 300; i++)
                File.WriteAllText(Path.Combine(root, $"file-{i:000}.{(i % 2 == 0 ? "txt" : "md")}"), "x");
            var workspace = new FakeWorkspaceService();
            workspace.OpenFolder(root);
            var tree = new FolderTreeViewModel(workspace,
                new FolderTreeCommandHandler(workspace, new FileOperationHistory()), new FolderTreeQuery());
            var column = new FilesColumnViewModel(workspace,
                FolderTreeCommandHandler.Unconfined(workspace, new FileOperationHistory()), tree);
            column.Restore(snapshot: null, fallbackFolder: root);
            (column.DisplayMode, column.GroupBy) = (mode, group);

            var view = new FilesColumnView { DataContext = column };
            var window = new Window { Width = 640, Height = 420, Content = view, ShowInTaskbar = false, WindowStyle = WindowStyle.None };
            try
            {
                window.ShowOffscreen();
                window.UpdateLayout();
                Assert.Equal(300, column.Entries.Count);
                Assert.InRange(All(view).OfType<ListBoxItem>().Count(), 1, 60);
            }
            finally { window.Close(); }
        }
        finally { Directory.Delete(root, recursive: true); }
    });

    private static IEnumerable<DependencyObject> All(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            yield return child;
            foreach (var inner in All(child))
                yield return inner;
        }
    }
}
