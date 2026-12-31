using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;

namespace sk0ya.Loomo.App.ViewModels;

/// <summary>
/// 変更ファイルの一覧をフォルダ階層で見せるツリーの 1 ノード。Git パネル・コミット詳細・Diff ペインの一覧は
/// どれもこの組み方で、ファイル行に載せるものだけが違う。
/// </summary>
public abstract class FileTreeNode<TNode> : ObservableObject where TNode : FileTreeNode<TNode>
{
    private bool _isExpanded = true;

    protected FileTreeNode(string name) => Name = name;

    public string Name { get; protected set; }
    public TNode? Parent { get; protected set; }
    public ObservableCollection<TNode> Children { get; } = new();
    public abstract bool IsDirectory { get; }

    /// <summary>配下のファイル件数（フォルダ行の右に出す）。</summary>
    public int LeafCount { get; private set; }

    /// <summary>展開中か。TreeViewItem.IsExpanded と TwoWay で結ぶ。</summary>
    public bool IsExpanded
    {
        get => _isExpanded;
        set => SetProperty(ref _isExpanded, value);
    }

    /// <summary>ファイル行を画面に並ぶ順（深さ優先）で列挙する。</summary>
    public static IEnumerable<TNode> Leaves(IEnumerable<TNode> nodes)
        => nodes.SelectMany(node => node.IsDirectory ? Leaves(node.Children) : [node]);

    /// <summary>フォルダ行を深さ優先で列挙する。</summary>
    public static IEnumerable<TNode> Directories(IEnumerable<TNode> nodes)
        => nodes.Where(node => node.IsDirectory).SelectMany(node => Directories(node.Children).Prepend(node));

    /// <summary><paramref name="root"/> の下へ、パスどおりの階層で並べる（フォルダ優先・名前順）。
    /// 子がフォルダ 1 つだけの階層は src/Loomo.App のように 1 行へまとめ、狭い列で縦長になるのを防ぐ。</summary>
    protected static TNode Grow<TItem>(
        TNode root, IEnumerable<TItem> items, Func<TItem, string> pathOf, Func<string, TNode> folder, Func<string, TItem, TNode> leaf)
    {
        foreach (var item in items)
        {
            var parts = pathOf(item).Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
            var current = root;
            foreach (var name in parts.SkipLast(1))
                current = current.Children.FirstOrDefault(n => n.IsDirectory
                    && string.Equals(n.Name, name, StringComparison.OrdinalIgnoreCase)) ?? current.Adopt(folder(name));
            current.Adopt(leaf(parts.LastOrDefault() ?? pathOf(item), item));
        }
        root.CompactAndSort();
        root.Recalculate();
        return root;
    }

    private TNode Adopt(TNode child)
    {
        child.Parent = (TNode)this;
        Children.Add(child);
        return child;
    }

    private void CompactAndSort()
    {
        foreach (var child in Children) child.CompactAndSort();
        while (Parent is not null && Children is [{ IsDirectory: true } only])
        {
            Name += "/" + only.Name;
            Children.Clear();
            foreach (var grandChild in only.Children) Adopt(grandChild);
        }
        var ordered = Children.OrderByDescending(n => n.IsDirectory)
            .ThenBy(n => n.Name, StringComparer.OrdinalIgnoreCase).ToArray();
        Children.Clear();
        foreach (var child in ordered) Children.Add(child);
    }

    private void Recalculate()
    {
        foreach (var child in Children) child.Recalculate();
        LeafCount = IsDirectory ? Children.Sum(child => child.LeafCount) : 1;
        OnChildrenReady();
    }

    /// <summary>子がすべて決まったあと（葉から順に）に呼ばれる。</summary>
    protected virtual void OnChildrenReady() { }
}
