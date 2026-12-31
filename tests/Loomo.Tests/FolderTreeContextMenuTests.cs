using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.App.Views;
using sk0ya.Loomo.Core.Abstractions;
using sk0ya.Loomo.Core.Safety;
using sk0ya.Loomo.Services;

namespace sk0ya.Loomo.Tests;

/// <summary>
/// フォルダーツリーの右クリックメニューから呼ばれる ViewModel 側の入口
/// （「複製」＝<see cref="FolderTreeViewModel.DuplicateEntry"/>、
/// 「パスをコピー」＞「相対パス」＝<see cref="FolderTreeViewModel.RelativePathFor"/>、
/// 「配下をすべて折りたたむ」＝<see cref="FolderTreeViewModel.CollapseSubtree"/>）の検証。
/// 並びは <see cref="FileMenu"/> が作るので、押さずに項目名だけを見る。
/// </summary>
public sealed class FolderTreeContextMenuTests : IDisposable
{
    private readonly string _primary;
    private readonly string _secondary;

    public FolderTreeContextMenuTests()
    {
        _primary = Path.Combine(Path.GetTempPath(), $"loomo-ctxmenu-{Guid.NewGuid():N}");
        _secondary = Path.Combine(Path.GetTempPath(), $"loomo-ctxmenu-{Guid.NewGuid():N}-b");
        Directory.CreateDirectory(_primary);
        Directory.CreateDirectory(_secondary);
    }

    public void Dispose()
    {
        try { Directory.Delete(_primary, recursive: true); } catch { /* 一時フォルダの削除失敗は無視 */ }
        try { Directory.Delete(_secondary, recursive: true); } catch { /* 一時フォルダの削除失敗は無視 */ }
    }

    private static (FolderTreeViewModel Sut, IWorkspaceService Workspace) CreateSut()
    {
        var workspace = new WorkspaceService();
        var sut = new FolderTreeViewModel(workspace,
            new FolderTreeCommandHandler(workspace, new FileOperationHistory()), new FolderTreeQuery());
        return (sut, workspace);
    }

    [Fact]
    public void 複製は同じフォルダーにコピー名を付けて作る() => TestDispatcher.Run(async () =>
    {
        File.WriteAllText(Path.Combine(_primary, "note.md"), "hello");

        var (sut, _) = CreateSut();
        sut.LoadRoot(_primary);
        await sut.WhenTreeLoadedAsync();

        var created = sut.DuplicateEntry(sut.Nodes.Single(n => n.Name == "note.md"));

        Assert.Equal(Path.Combine(_primary, "note - コピー.md"), created);
        Assert.Equal("hello", File.ReadAllText(created!));
    });

    /// <summary>右クリック「元に戻す」の入口。逆操作そのものは FileOperationHistoryTests で見るので、
    /// ここは「ツリーが作り直され、開いているタブが追従できるよう EntryRenamed が飛ぶ」ところだけ。</summary>
    [Fact]
    public void 名前の変更を元に戻すとタブ追従の通知が飛ぶ() => TestDispatcher.Run(async () =>
    {
        File.WriteAllText(Path.Combine(_primary, "note.md"), "hello");

        var (sut, _) = CreateSut();
        sut.LoadRoot(_primary);
        await sut.WhenTreeLoadedAsync();
        sut.RenameEntry(sut.Nodes.Single(n => n.Name == "note.md"), "renamed.md");

        EntryRenamedEventArgs? renamed = null;
        sut.EntryRenamed += (_, e) => renamed = e;
        var result = sut.UndoFileOperation();

        Assert.Equal(Path.Combine(_primary, "renamed.md"), renamed?.OldPath);
        Assert.Equal(Path.Combine(_primary, "note.md"), renamed?.NewPath);
        Assert.Equal(Path.Combine(_primary, "note.md"), result.RevealPath);
        Assert.True(File.Exists(Path.Combine(_primary, "note.md")));
    });

    /// <summary>見出しノード（ワークスペースフォルダー自身）は複製しない——複製先がその親＝
    /// ワークスペース外になるため。View 側は CanDuplicate で項目を隠すが、入口でも拒む。</summary>
    [Fact]
    public void 複製はワークスペースフォルダー自身を対象にしない() => TestDispatcher.Run(async () =>
    {
        var (sut, workspace) = CreateSut();
        sut.LoadRoot(_primary);
        await sut.WhenTreeLoadedAsync();
        workspace.AddFolder(_secondary);
        await sut.WhenTreeLoadedAsync();

        var header = sut.Nodes.Single(n => n.RootKey == Path.GetFullPath(_secondary));

        Assert.True(header.IsWorkspaceFolderRoot);
        Assert.False(FileOperationsViewModel.CanDuplicate(header));
        Assert.Null(sut.DuplicateEntry(header));
        Assert.False(Directory.Exists(_secondary + " - コピー"));
    });

    [Fact]
    public void 相対パスは所属するワークスペースフォルダーが基準になる() => TestDispatcher.Run(async () =>
    {
        Directory.CreateDirectory(Path.Combine(_secondary, "src"));
        File.WriteAllText(Path.Combine(_secondary, "src", "app.ts"), "");

        var (sut, workspace) = CreateSut();
        sut.LoadRoot(_primary);
        await sut.WhenTreeLoadedAsync();
        workspace.AddFolder(_secondary);
        await sut.WhenTreeLoadedAsync();

        var header = sut.Nodes.Single(n => n.RootKey == Path.GetFullPath(_secondary));
        var src = header.Children.Single(c => c.Name == "src");
        src.IsExpanded = true;   // 遅延読込を起こす
        var file = src.Children.Single(c => c.Name == "app.ts");

        // プライマリ基準なら "..\...\src\app.ts" のような使えないパスになる（マルチルートの定番の間違い）。
        Assert.Equal(Path.Combine("src", "app.ts"), sut.RelativePathFor(file));
    });

    [Fact]
    public void 配下をすべて折りたたむはそのフォルダー自身は開いたままにする() => TestDispatcher.Run(async () =>
    {
        Directory.CreateDirectory(Path.Combine(_primary, "a", "b"));

        var (sut, _) = CreateSut();
        sut.LoadRoot(_primary);
        await sut.WhenTreeLoadedAsync();

        var a = sut.Nodes.Single(n => n.Name == "a");
        sut.ExpandSubtree(a);
        var b = a.Children.Single(c => c.Name == "b");
        Assert.True(a.IsExpanded);
        Assert.True(b.IsExpanded);

        sut.CollapseSubtree(a);

        Assert.True(a.IsExpanded);    // 直下の子は見えたまま
        Assert.False(b.IsExpanded);
    });

    // ===== 並ぶ項目（FileMenu） =====

    private static readonly FileCommands Unused = null!; // 並べるだけなら押さない

    private static List<string> Headers(IEnumerable<MenuRow?> rows)
        => rows.OfType<MenuRow>().SelectMany(row => row.Items.Length == 0 || row.Items.All(child => child is null)
            ? row.Run is null ? [] : new List<string> { row.Header }
            : Headers(row.Items).Select(child => $"{row.Header} ▸ {child}").ToList()).ToList();

    private List<string> TreeMenu(FolderTreeViewModel sut, params FileNodeViewModel[] nodes)
        => Headers(new FileMenu(sut, Unused, nodes[0], nodes).TreeRows(sut, nodes[0]));

    private static async Task<FileNodeViewModel[]> LoadAsync(FolderTreeViewModel sut, string root, params string[] names)
    {
        sut.LoadRoot(root);
        await sut.WhenTreeLoadedAsync();
        return names.Select(name => sut.Nodes.Single(node => node.Name == name)).ToArray();
    }

    [Fact]
    public void ファイルとフォルダーで並ぶ項目が変わる() => TestDispatcher.Run(async () =>
    {
        Directory.CreateDirectory(Path.Combine(_primary, "src"));
        File.WriteAllText(Path.Combine(_primary, "page.html"), "");
        var (sut, _) = CreateSut();
        var nodes = await LoadAsync(sut, _primary, "src", "page.html");

        var folder = TreeMenu(sut, nodes[0]);
        Assert.Contains("次で開く ▸ エクスプローラー（親で選択）", folder);
        Assert.Contains("ZIPに圧縮", folder);
        Assert.Contains("このフォルダーで検索", folder);
        Assert.Contains("配下をすべて展開", folder);
        Assert.Contains("ピン留めとワークスペース ▸ ルートにピン留め", folder);
        Assert.DoesNotContain(folder, header => header.StartsWith("Diffへ送る") || header.StartsWith("Git"));

        var file = TreeMenu(sut, nodes[1]);
        Assert.Contains("次で開く ▸ ブラウザ", file);
        Assert.Contains("Diffへ送る ▸ クリップボードと比較", file);
        Assert.DoesNotContain(file, header => header is "ZIPに圧縮" or "このフォルダーで検索" || header.StartsWith("ピン留め"));
    });

    [Fact]
    public void 二つ選ぶと比べられ_ファイルが混ざるとZIPは出ない() => TestDispatcher.Run(async () =>
    {
        Directory.CreateDirectory(Path.Combine(_primary, "a"));
        Directory.CreateDirectory(Path.Combine(_primary, "b"));
        File.WriteAllText(Path.Combine(_primary, "x.txt"), "");
        File.WriteAllText(Path.Combine(_primary, "y.txt"), "");
        var (sut, _) = CreateSut();
        var nodes = await LoadAsync(sut, _primary, "a", "b", "x.txt", "y.txt");

        Assert.Contains("Diffへ送る ▸ 選択した2つを比較", TreeMenu(sut, nodes[2], nodes[3]));
        var folders = TreeMenu(sut, nodes[0], nodes[1]);
        Assert.Contains("Diffへ送る ▸ 選択した2つのフォルダーを比較", folders);
        Assert.Contains("ZIPに圧縮", folders);
        Assert.DoesNotContain("ZIPに圧縮", TreeMenu(sut, nodes[0], nodes[2]));
    });

    [Fact]
    public void 履歴があるときだけ元に戻すが出る() => TestDispatcher.Run(async () =>
    {
        File.WriteAllText(Path.Combine(_primary, "x.txt"), "");
        var (sut, _) = CreateSut();
        var nodes = await LoadAsync(sut, _primary, "x.txt");
        var menu = new FileMenu(sut, Unused, null, []);
        Assert.DoesNotContain(Headers(menu.TreeBackgroundRows(sut)), header => header.StartsWith("元に戻す"));

        sut.DuplicateEntry(nodes[0]);

        Assert.Contains(Headers(menu.TreeBackgroundRows(sut)), header => header.StartsWith("元に戻す（"));
    });
}
