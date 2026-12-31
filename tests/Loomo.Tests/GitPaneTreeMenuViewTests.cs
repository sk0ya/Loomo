using System.IO;
using System.Windows;
using System.Windows.Controls;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.App.Views;
using sk0ya.Loomo.Services;

namespace sk0ya.Loomo.Tests;

/// <summary>Git ペインの右クリックの並び（§24.17.3）。行の種類・選んだ件数で何が出るかと、項目が実際の git に効くこと。</summary>
[Collection(WpfViewTests.Name)]
public sealed class GitPaneTreeMenuViewTests
{
    private readonly WpfViewHost _host;

    public GitPaneTreeMenuViewTests(WpfViewHost host) => _host = host;

    private static readonly GitWorktreeInfo Linked = new() { Path = @"C:\work\app.worktrees\feature", Branch = "feature" };

    private static readonly GitLogRow Commit = new("* ", "0123456789abcdef0123456789abcdef01234567", "0123456", "作者", "2026-12-31 10:00", "", "件名");

    [Fact]
    public void ブランチの行ではワークツリーを下位メニューにまとめる() => _host.Run(() =>
    {
        var node = new BranchTreeNode { Label = "feature", Branch = new GitBranchInfo("feature", false, false, null) };
        Assert.Contains("ワークツリーとして別の場所に置く…", Headers(BranchMenu().TreeRows(node)));

        node.Worktree = Linked;
        var items = Items(BranchMenu().TreeRows(node));
        var worktree = items.Single(item => (string)item.Header == "ワークツリー（feature）");
        Assert.Contains("ワークスペースとして開く", worktree.Items.OfType<MenuItem>().Select(item => (string)item.Header));
        // 既に別の場所に置いているブランチを、もう一度「別の場所に置く」ことはできない（git が拒む）
        Assert.DoesNotContain("ワークツリーとして別の場所に置く…", items.Select(item => (string)item.Header));
        // リモートが無いのでプッシュは押せない
        Assert.False(items.Single(item => (string)item.Header == "プッシュ").IsEnabled);
    });

    [Fact]
    public void ブランチを持たないワークツリーの行では項目を最上段に出す() => _host.Run(() =>
    {
        var node = new BranchTreeNode { Label = "(detached)", IsWorktreeItem = true };
        node.Worktree = Linked with { Branch = null, IsDetached = true };

        var headers = Headers(BranchMenu().TreeRows(node));

        Assert.Equal("ブランチ元から入れた変更", headers[0]);
        // ロック解除・繋ぎ直しは、ロック中／フォルダーが消えたものにだけ出す（この行はどちらでもない）
        Assert.DoesNotContain("ロック解除", headers);
        Assert.DoesNotContain("動かした先を選んで繋ぎ直す…", headers);
        Assert.DoesNotContain("チェックアウト", headers);
    });

    [Fact]
    public void フォルダや見出しではメニューを出さない() => _host.Run(() =>
        Assert.Empty(Items(BranchMenu().TreeRows(new BranchTreeNode { Label = "タグ", IsSection = true }))));

    [Fact]
    public void コミットの項目は選んだ件数で替わり区切りは重ならない() => _host.Run(() =>
    {
        var menu = new GitCommitMenu(ViewModel(), new GitDialogs(() => null));
        var one = new ContextMenu();
        Assert.True(MenuRow.Fill(one, menu.Rows([Commit])));
        Assert.Contains("作業ツリーと比較（このコミット以降の変更すべて）", one.Items.OfType<MenuItem>().Select(i => (string)i.Header));
        Assert.DoesNotContain("この版のファイル", one.Items.OfType<MenuItem>().Select(i => (string)i.Header));   // ファイル履歴のときだけ
        Assert.IsNotType<Separator>(one.Items[^1]);
        Assert.All(Enumerable.Range(1, one.Items.Count - 1),
            i => Assert.False(one.Items[i] is Separator && one.Items[i - 1] is Separator));

        Assert.Contains("選択したコミットをスカッシュ（1つにまとめる）…", Rewrite([Commit, Commit]));
        Assert.DoesNotContain("ここからインタラクティブリベース…", Rewrite([Commit, Commit]));
        Assert.Contains("ここからインタラクティブリベース…", Rewrite([Commit]));
        Assert.Empty(menu.Rows([]));

        IEnumerable<string> Rewrite(IReadOnlyList<GitLogRow> rows)
            => menu.Rows(rows).Single(row => row?.Header == "履歴を書き換える")!.Items.OfType<MenuRow>().Select(row => row.Header);
    });

    private static List<MenuItem> Items(IEnumerable<MenuRow?> rows)
    {
        var menu = new ContextMenu();
        MenuRow.Fill(menu, rows);
        return menu.Items.OfType<MenuItem>().ToList();
    }

    private static List<string> Headers(IEnumerable<MenuRow?> rows) => Items(rows).Select(item => (string)item.Header).ToList();

    private static GitBranchMenu BranchMenu() => new(ViewModel(), new GitDialogs(() => null));

    private static Func<GitSessionViewModel?> ViewModel()
    {
        var root = Path.Combine(Path.GetTempPath(), "loomo-git-tree-menu", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var workspace = new FakeWorkspaceService();
        workspace.OpenFolder(root);
        var git = new GitService(workspace);
        var query = new GitSessionQuery(git);
        var vm = new GitSessionViewModel(git, new FakeEditorService(), query,
            new GitSessionCommandHandler(git), new GitHistoryViewModel(query),
            new GitRepositoryStripViewModel(git, workspace));
        return () => vm;
    }
}
