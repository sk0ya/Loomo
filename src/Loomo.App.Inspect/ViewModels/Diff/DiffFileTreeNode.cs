using System;
using System.Collections.Generic;
using System.Linq;
using sk0ya.Loomo.App.Services;

namespace sk0ya.Loomo.App.ViewModels;

/// <summary>
/// Diff ペインの「変更ファイル一覧」1ノード。
/// 選択の正本は VM の <see cref="DiffSessionViewModel.SelectedFile"/>（フラットな <see cref="DiffSessionViewModel.Files"/> の要素）で、
/// このツリーはその見せ方。アドホック比較の項目はパスを持たないことがあるので階層に割らず最上位に並べる。
/// </summary>
public sealed class DiffFileTreeNode : FileTreeNode<DiffFileTreeNode>
{
    private bool _isSelected;

    private DiffFileTreeNode(string name, DiffFileItem? file = null, string folder = "") : base(name)
    {
        File = file;
        Folder = folder;
    }

    /// <summary>フォルダーで分けない一覧（<see cref="Build(IEnumerable{DiffFileItem}, bool)"/> の既定）で、
    /// ファイル名の後ろに淡く添えるフォルダー（ルートからの相対・ルート直下なら空）。階層で見せるときは空。</summary>
    public string Folder { get; }

    /// <summary>ファイル名の末尾（拡張子と、その前の最後の語）。一覧の幅が足りないとき、名前は真ん中で省いて
    /// これを必ず残す——末尾で省くと「DetachedWindowManag…」のように、見分けに効く語尾と拡張子から消える。
    /// フォルダー行（1 本道をまとめた <c>src/Loomo.App/Views/Shell</c>）は最後の段（<c>Shell</c>）を残す。</summary>
    public string NameTail => Name[^(IsDirectory ? DirectoryTailLength(Name) : TailLength(Name))..];

    /// <summary><see cref="NameTail"/> の前の部分（ここだけを「…」で縮める）。</summary>
    public string NameHead => Name[..^(IsDirectory ? DirectoryTailLength(Name) : TailLength(Name))];

    private static int DirectoryTailLength(string name)
    {
        var slash = name.LastIndexOf('/');
        return slash < 0 ? name.Length : name.Length - slash - 1;
    }

    /// <summary>
    /// 残す末尾の長さ。拡張子（最初の「.」から・<c>.xaml.cs</c> も 1 つ）と、その前の最後の語（大文字・区切り記号・数字の
    /// 変わり目から）。それで 16 文字を超えるとき（<c>ViewModel.CommitPicker.cs</c>）は最後の「.」からを拡張子にする。
    /// 語が長すぎる・区切りが無いときは拡張子の前 6 文字まで。短い名前は丸ごと（省かない）。
    /// </summary>
    internal static int TailLength(string name)
    {
        if (name.Length <= 14) return name.Length;
        var first = TailLength(name, name.IndexOf('.', 1));
        return first <= 16 ? first : Math.Min(first, TailLength(name, name.LastIndexOf('.')));
    }

    private static int TailLength(string name, int dot)
    {
        var stemEnd = dot > 0 ? dot : name.Length;
        var start = stemEnd - 1;
        while (start > 0 && !IsWordStart(name, start)) start--;
        if (stemEnd - start is < 2 or > 16) start = Math.Max(0, stemEnd - 6);
        return name.Length - start;
    }

    private static bool IsWordStart(string name, int i)
    {
        var c = name[i];
        var prev = name[i - 1];
        if (prev is '_' or '-' or ' ') return true;
        if (char.IsUpper(c) && !char.IsUpper(prev)) return true;
        return char.IsDigit(c) != char.IsDigit(prev);
    }

    /// <summary>ファイル行ならその項目。フォルダ行は null。</summary>
    public DiffFileItem? File { get; private set; }

    /// <summary>同じファイルの新しい項目に差し替える（読み直しで増減の行数・印だけが変わったとき。行は作り直さない）。</summary>
    internal void ReplaceFile(DiffFileItem file)
    {
        if (File is null || ReferenceEquals(File, file)) return;
        File = file;
        OnPropertyChanged(nameof(File));
        OnPropertyChanged(nameof(ToolTipText));
    }
    public override bool IsDirectory => File is null;

    /// <summary>読み直しをまたいで開閉状態を引き継ぐための鍵（フォルダ行だけ意味を持つ）。
    /// 圧縮した見出し（src/Loomo.App）ではなく、根からの相対パスそのもの。</summary>
    public string Key => Parent is null ? Name : $"{Parent.Key}/{Name}";

    public string ToolTipText => File?.DisplayPath ?? Key;

    private bool _isTouchedByHoveredCommit;

    /// <summary>コミット帯（§15.4）でカーソルを載せているコミットが、このファイルを触ったか（行に色を付けるだけ・絞り込みはしない）。</summary>
    public bool IsTouchedByHoveredCommit
    {
        get => _isTouchedByHoveredCommit;
        set => SetProperty(ref _isTouchedByHoveredCommit, value);
    }

    private DiffViewedState _viewedState;

    /// <summary>このファイルをもう読んだか（§24.107）。VM が一覧を組むたび・読み直すたびにパッチの指紋で決め直す。</summary>
    public DiffViewedState ViewedState
    {
        get => _viewedState;
        set
        {
            if (!SetProperty(ref _viewedState, value)) return;
            OnPropertyChanged(nameof(IsViewed));
            OnPropertyChanged(nameof(IsChangedSinceViewed));
            OnPropertyChanged(nameof(ViewedGlyph));
            OnPropertyChanged(nameof(ViewedToolTip));
        }
    }

    /// <summary>印を付けられる行か（アドホック比較・置き場の無いホストでは出さない）。一覧を組むときに VM が決める。</summary>
    public bool CanMarkViewed { get; set; }

    public bool IsViewed => _viewedState == DiffViewedState.Viewed;
    public bool IsChangedSinceViewed => _viewedState == DiffViewedState.ChangedSinceViewed;

    /// <summary>行の右端の印。まだ見ていないものは空（マウスを載せたときだけ ○ を出す・ビュー側）。</summary>
    public string ViewedGlyph => _viewedState switch
    {
        DiffViewedState.Viewed => "✓",
        DiffViewedState.ChangedSinceViewed => "●",
        _ => "○",
    };

    public string ViewedToolTip => _viewedState switch
    {
        DiffViewedState.Viewed => "見た（押すと印を外す）",
        DiffViewedState.ChangedSinceViewed => "見たあとに変わった（押すと、いまの中身を見たことにする）",
        _ => "見たことにする（Alt+V で印を付けて次の未読へ）",
    };

    /// <summary>TreeViewItem.IsSelected と TwoWay で結ぶ。VM 側から選択を移すときにも書く。</summary>
    public bool IsSelected
    {
        get => _isSelected;
        set => SetProperty(ref _isSelected, value);
    }

    /// <summary>
    /// 一覧を組み、最上位ノードの並びを返す。比較項目は元の順（新しいものが先頭）のまま最上位の先頭へ置く。
    /// <paramref name="groupByFolder"/> なら、パスを持つ項目をフォルダ階層に割り、フォルダ優先・名前順に並べる。
    /// そうでなければ（既定）階層に割らず、<b>ファイル名を行の頭に</b>出してフォルダーは後ろへ添える
    /// （<see cref="Folder"/>）。並びはフォルダー順・その中で名前順——同じフォルダーのファイルは続けて並ぶ。
    /// 階層にすると、狭い列では深い字下げと増減の数に押されて肝心のファイル名が真ん中で切れていた。
    /// </summary>
    public static IReadOnlyList<DiffFileTreeNode> Build(IEnumerable<DiffFileItem> items, bool groupByFolder = false)
    {
        var comparisons = new List<DiffFileTreeNode>();
        var files = new List<DiffFileItem>();
        foreach (var item in items)
        {
            if (item.IsCompare)
                comparisons.Add(new DiffFileTreeNode(item.DisplayPath, item));
            else
                files.Add(item);
        }
        if (!groupByFolder)
        {
            var ordered = files.Select(FlatLeaf)
                .OrderBy(n => n.Folder, StringComparer.OrdinalIgnoreCase)
                .ThenBy(n => n.Name, StringComparer.OrdinalIgnoreCase);
            return comparisons.Concat(ordered).ToArray();
        }
        var root = Grow(new DiffFileTreeNode(""), files, item => item.DisplayPath,
            name => new DiffFileTreeNode(name), (name, item) => new DiffFileTreeNode(name, item));
        foreach (var child in root.Children) child.Parent = null;
        return comparisons.Concat(root.Children).ToArray();
    }

    private static DiffFileTreeNode FlatLeaf(DiffFileItem item)
    {
        var path = item.DisplayPath.Replace('\\', '/').TrimEnd('/');
        var slash = path.LastIndexOf('/');
        return slash < 0
            ? new DiffFileTreeNode(path, item)
            : new DiffFileTreeNode(path[(slash + 1)..], item, path[..slash]);
    }
}
