using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using sk0ya.Loomo.App.Services.Infrastructure;
using sk0ya.Loomo.App.ViewModels;

namespace sk0ya.Loomo.App.Services;

/// <summary>
/// Diff のファイル一覧のスクロール位置。選択が<b>移ったとき</b>だけその行を見せ、一覧の組み直しで同じファイルを選び直しただけなら
/// 読んでいた位置を保つ。
/// <para>行の <c>TreeViewItem.Selected</c> で見せてはいけない：一覧は仮想化されていて、選択中の行の器はスクロールで画面の近くへ
/// 出入りするたびに作り直され、そのたびに <c>Selected</c> が来る。ファイルが多いと、読み進める人を選択行へ引き戻し続けて
/// スクロールできなかった（2026-12-27）。</para>
/// </summary>
internal sealed class DiffFileListScroller
{
    private readonly TreeView _tree;
    private DiffFileTreeNode? _reveal;
    private double? _restoreOffset;
    private bool _scheduled;

    internal DiffFileListScroller(TreeView tree)
    {
        _tree = tree;
        // 隠れている間に移った選択は、見えたときに合わせる（隠れたペインは行の器を作らない）。
        tree.IsVisibleChanged += (_, _) => Schedule();
    }

    /// <param name="reselected">一覧の組み直しで同じファイルを選び直しただけか。</param>
    internal void OnSelectionMoved(DiffFileTreeNode node, bool reselected)
    {
        if (reselected && _reveal is null)
        {
            // 組み直した一覧がレイアウトされる前なので、まだ読んでいた位置が取れる。
            _restoreOffset ??= Viewer?.VerticalOffset;
        }
        else
        {
            // まだ見せていない移動が残っているうちの選び直しは、新しい行で見せ直す。
            _reveal = node;
            _restoreOffset = null;
        }
        Schedule();
    }

    private ScrollViewer? Viewer => WpfTreeTraversal.FindDescendant<ScrollViewer>(_tree);

    private void Schedule()
    {
        if (_scheduled || !_tree.IsVisible || (_reveal is null && _restoreOffset is null)) return;
        _scheduled = true;
        _tree.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(Apply));
    }

    private void Apply()
    {
        _scheduled = false;
        if (!_tree.IsVisible) return;
        var (node, offset) = (_reveal, _restoreOffset);
        (_reveal, _restoreOffset) = (null, null);
        if (node is not null)
            Reveal(node);
        else if (offset is { } value)
            Viewer?.ScrollToVerticalOffset(value);
    }

    /// <summary>根から順に行の器を実体化しながら降りる（画面から遠い行は、仮想化のためまだ器が無い）。</summary>
    private void Reveal(DiffFileTreeNode node)
    {
        var path = new Stack<DiffFileTreeNode>();
        for (var current = node; current is not null; current = current.Parent)
            path.Push(current);
        ItemsControl owner = _tree;
        foreach (var step in path)
        {
            if (Realize(owner, step) is not { } container) return;
            owner = container;
        }
        owner.BringIntoView();
    }

    private static TreeViewItem? Realize(ItemsControl owner, DiffFileTreeNode node)
    {
        if (owner.ItemContainerGenerator.ContainerFromItem(node) is TreeViewItem existing) return existing;
        var index = owner.Items.IndexOf(node);
        if (index < 0) return null;
        owner.ApplyTemplate();
        owner.UpdateLayout();
        WpfTreeTraversal.FindDescendant<VirtualizingStackPanel>(owner)?.BringIndexIntoViewPublic(index);
        owner.UpdateLayout();
        return owner.ItemContainerGenerator.ContainerFromIndex(index) as TreeViewItem;
    }
}
