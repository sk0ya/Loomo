using System.IO;
using System.Windows;
using System.Windows.Controls;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.App.Views;

namespace ViewHarness.Scenes;

/// <summary>箱のファイル一覧（§26.10）。実物の <see cref="FilesBoardView"/> に、一時フォルダーに作った見本のワークスペースを並べる。</summary>
public sealed class FilesBoardScene : IScene, IFilesRooms
{
    // パンくずに出るので、人の名前が入らない所に置く（承知済みの一覧に残るため）。
    private readonly string _root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonDocuments), "loomo-vh-files");
    private FilesBoardViewModel? _board;

    public string Name => "files-board";
    public string Description => "箱のファイル一覧（1・2・3・4 カラム・長い名前・消えたフォルダー・絞り込み・空・ワークスペース無し）";
    public Size Size => new(1100, 640);

    public FrameworkElement Build()
    {
        _board?.Dispose();
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
        foreach (var name in new[] { "Loomo", "Editor", "Terminal", "とても長い名前のワークスペースでカラムの幅を使い切ってしまうもの" })
        {
            foreach (var folder in new[] { "docs", "src", "tests", "空のフォルダー" })
                Directory.CreateDirectory(Path.Combine(_root, name, folder));
            foreach (var file in new[] { "README.md", "AGENTS.md", "app.csproj", "とても長い名前のファイルで一覧の名前の列に収まりきらないもの.txt" })
                File.WriteAllText(Path.Combine(_root, name, file), new string('x', file.Length * 300));
        }
        _board = new FilesBoardViewModel(new FilesBoardStore(Path.Combine(_root, "files.json")), this,
            new FilesBoardServices(new Places(), new FileOperationHistory()));
        Tabs("Loomo");
        _board.Open();
        return new FilesBoardView { DataContext = _board };
    }

    private static readonly string[] Unopened = ["Editor", "Terminal", "もう無いフォルダー", "とても長い名前のワークスペースでカラムの幅を使い切ってしまうもの"];

    private void Tabs(params string[] names)
        => _board!.SetTabs([.. names.Select((n, i) => new FilesTab(Path.Combine(_root, n), n,
            i == 0 ? [Path.Combine(_root, n), Path.Combine(_root, "Editor")] : [Path.Combine(_root, n)], i == 0))],
            [.. Unopened.Except(names).Select(n => new FilesTab(Path.Combine(_root, n), n, [Path.Combine(_root, n)], IsActive: false, IsOpen: false))]);

    public IEnumerable<SceneStep> Steps(FrameworkElement root) =>
    [
        new SceneStep("selected", () =>
        {
            var list = Lists(root).First();
            list.SelectedItems.Add(list.Items[1]);
            list.SelectedItems.Add(list.Items[5]);
            (list.ItemContainerGenerator.ContainerFromIndex(5) as ListBoxItem)?.Focus();
        }),
        new SceneStep("large", () => _board!.Columns[0].Content.DisplayMode = FilesDisplayMode.LargeIcons),
        new SceneStep("two", () => { _board!.Columns[0].Content.DisplayMode = FilesDisplayMode.Details; Tabs("Loomo", "Editor"); _board!.ColumnCount = 2; }),
        new SceneStep("three", () => { _board!.ColumnCount = 4; Tabs("Loomo", "Editor", "Terminal"); }),
        new SceneStep("four", () => Tabs("Loomo", "Editor", "Terminal", "とても長い名前のワークスペースでカラムの幅を使い切ってしまうもの")),
        new SceneStep("unopened", () =>
        {
            _board!.Places.Groups.Single(g => g.Name == FilesPlaces.ClosedWorkspaces).IsExpanded = true;
            Tabs("Loomo");
            _board.OpenPlace(new FilesPlace("Editor", Path.Combine(_root, "Editor"), FilesPlaceKind.Workspace));
        }),
        new SceneStep("states", () =>
        {
            _board!.Columns[0].Content.Navigate(Path.Combine(_root, "Loomo", "空のフォルダー"));
            _board.Columns[1].Content.IsFilterBarOpen = true;
            _board.Columns[1].Content.Filter = "md";
            _board.Columns[3].Content.Restore(new FilesColumnSnapshot { CurrentFolder = Path.Combine(_root, "消えたフォルダー") }, _root);
        }),
        new SceneStep("none", () => Tabs()),
    ];

    private static IEnumerable<ListBox> Lists(DependencyObject root)
        => Enumerable.Range(0, System.Windows.Media.VisualTreeHelper.GetChildrenCount(root))
            .Select(i => System.Windows.Media.VisualTreeHelper.GetChild(root, i))
            .SelectMany(child => child is ListBox { Name: "EntryList" } list ? [list] : Lists(child));

    public Task<FilesFacts?> FactsAsync(string folder) => Task.FromResult<FilesFacts?>(null);
    public Task<FilesFacts?> PinAsync(string folder, FilesPin pin) => Task.FromResult<FilesFacts?>(null);
    public void OpenWorkspace(string folder) { }
    public void OpenFile(string folder, string path) { }
    public void Do(string folder, FilesOrder order) { }

    private sealed class Places : IFilePlacesProvider
    {
        public IReadOnlyList<FilesPlace> QuickAccess() => [new("ダウンロード", @"C:\Users\Public\Downloads", FilesPlaceKind.QuickAccess)];
        public IReadOnlyList<FilesPlace> Drives() => [new("Windows (C:)", @"C:\", FilesPlaceKind.Drive)];
    }
}
