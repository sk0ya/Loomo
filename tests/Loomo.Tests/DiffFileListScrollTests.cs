using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using sk0ya.Loomo.App.Services;
using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.App.Views;

namespace sk0ya.Loomo.Tests;

/// <summary>
/// Diff ペインのファイル一覧のスクロール。フォルダー別の木は根が「src」1 つになりやすく、項目単位のスクロールでは
/// 実マウスのホイール 1 目盛りで端から端へ飛び、途中のファイルに止まれなかった（2026-12-26・本体で確認）。
/// 合成のホイールイベントではこの飛びが出ない（項目単位でも通る）ので、ピクセル単位であることを固定する。
/// </summary>
[Collection(WpfViewTests.Name)]
public sealed class DiffFileListScrollTests(WpfViewHost host)
{
    [Fact]
    public void ファイル一覧はピクセル単位でスクロールする()
    {
        host.Run(() =>
        {
            var view = new DiffSessionView();
            var tree = (TreeView)view.FindName("FileTreeView")!;
            Assert.True(VirtualizingPanel.GetIsVirtualizing(tree));
            Assert.Equal(ScrollUnit.Pixel, VirtualizingPanel.GetScrollUnit(tree));
        });
    }

    /// <summary>選択中の行の器が仮想化で作り直されるたびに一覧を引き戻し、ファイルが多いとスクロールできなかった（2026-12-27）。
    /// 終端の近くでは木の高さの見積もりが直って位置の数字だけが減ることがあるので、いちばん上に見えている行で進みを見る。</summary>
    [Theory]
    [InlineData(true, 0)]
    [InlineData(true, 60)]
    [InlineData(false, 0)]
    [InlineData(false, 60)]
    public void ファイルが多くても選択行に引き戻されず上から下まで行って戻れる(bool groupByFolder, int selected) => WithList(200, groupByFolder, (tree, nodes, _) =>
    {
        var leaves = DiffFileTreeNode.Leaves(nodes).ToList();
        leaves[selected].IsSelected = true;
        Settle();
        var scroll = Find<ScrollViewer>(tree)!;
        foreach (var direction in new[] { 1, -1 })
        {
            var top = TopLeaf(tree, leaves);
            for (var i = 0; i < 200; i++)
            {
                if (direction > 0 ? scroll.VerticalOffset >= scroll.ScrollableHeight - 1 : scroll.VerticalOffset <= 0) break;
                scroll.ScrollToVerticalOffset(scroll.VerticalOffset + direction * 150);
                Settle();
                var now = TopLeaf(tree, leaves);
                Assert.True((now - top) * direction >= 0, $"引き戻された（向き {direction}）：{top} → {now}");
                top = now;
            }
            Assert.True(direction > 0 ? scroll.VerticalOffset >= scroll.ScrollableHeight - 1 : scroll.VerticalOffset <= 0,
                $"端まで行けない（向き {direction}）：{scroll.VerticalOffset}/{scroll.ScrollableHeight}");
            Assert.True(leaves[selected].IsSelected);   // 器が使い回されても選択は残る
        }
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void 選択が画面の外の行へ移ったらその行を見せる(bool groupByFolder) => WithList(200, groupByFolder, (tree, nodes, scroller) =>
    {
        var leaves = DiffFileTreeNode.Leaves(nodes).ToList();
        foreach (var index in new[] { 150, 3, 199 })
        {
            leaves[index].IsSelected = true;
            scroller.OnSelectionMoved(leaves[index], reselected: false);
            Settle();
            Assert.Contains(index, VisibleLeaves(tree, leaves));
        }
    });

    [Fact]
    public void 一覧を組み直して同じファイルを選び直しただけなら読んでいた位置を保つ() => WithList(200, true, (tree, nodes, scroller) =>
    {
        DiffFileTreeNode.Leaves(nodes).First().IsSelected = true;
        var scroll = Find<ScrollViewer>(tree)!;
        scroll.ScrollToVerticalOffset(1500);
        Settle();
        var before = scroll.VerticalOffset;
        var rebuilt = DiffFileTreeNode.Build(Items(201), groupByFolder: true);   // ほかのタブの Claude が 1 ファイル足した
        var first = DiffFileTreeNode.Leaves(rebuilt).First();
        tree.ItemsSource = rebuilt;
        first.IsSelected = true;
        scroller.OnSelectionMoved(first, reselected: true);
        Settle();
        Assert.InRange(scroll.VerticalOffset, before - 40, before + 40);
    });

    private static List<DiffFileItem> Items(int count) => Enumerable.Range(0, count)
        .Select(i => new DiffFileItem
        {
            DisplayPath = $"src/App/Area{i / 12:00}/Sub{i % 3}/File{i:000}.cs", FullPath = $"C:/r/File{i:000}.cs", Badge = "M",
        }).ToList();

    private void WithList(int count, bool groupByFolder, Action<TreeView, IReadOnlyList<DiffFileTreeNode>, DiffFileListScroller> body)
        => host.Run(() =>
        {
            var nodes = DiffFileTreeNode.Build(Items(count), groupByFolder);
            var view = new DiffSessionView();
            var tree = (TreeView)view.FindName("FileTreeView")!;
            var window = new Window { Width = 900, Height = 500, Content = view };
            try
            {
                window.ShowOffscreen();
                tree.ItemsSource = nodes;
                Settle();
                body(tree, nodes, new DiffFileListScroller(tree));
            }
            finally { window.Close(); }
        });

    private static int TopLeaf(TreeView tree, List<DiffFileTreeNode> leaves) => VisibleLeaves(tree, leaves).Min();

    private static List<int> VisibleLeaves(TreeView tree, List<DiffFileTreeNode> leaves)
    {
        var found = new List<int>();
        Walk(tree);
        return found;

        void Walk(DependencyObject node)
        {
            if (node is TreeViewItem { IsVisible: true, DataContext: DiffFileTreeNode { IsDirectory: false } leaf } row)
            {
                var y = row.TranslatePoint(new Point(0, row.ActualHeight / 2), tree).Y;
                if (y >= 0 && y <= tree.ActualHeight && leaves.IndexOf(leaf) is >= 0 and var index) found.Add(index);
                return;
            }
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++) Walk(VisualTreeHelper.GetChild(node, i));
        }
    }

    private static void Settle() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);

    private static T? Find<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T found || (found = Find<T>(child)!) is not null) return found;
        }
        return null;
    }
}
