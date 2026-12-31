using System.Collections.Generic;
using System.Linq;
using sk0ya.Loomo.Core.Git;

namespace sk0ya.Loomo.App.ViewModels;

/// <summary>コミット詳細の「変更ファイル一覧」1ノード。</summary>
public sealed class CommitFileNode : FileTreeNode<CommitFileNode>
{
    private CommitFileNode(string name, CommitFileStat? file = null) : base(name) => File = file;

    public CommitFileStat? File { get; }
    public override bool IsDirectory => File is null;

    /// <summary>クリックで開く相対パス。フォルダ行は null。</summary>
    public string? NavigatePath => File?.Path;

    /// <summary>この行のファイル（フォルダ行なら配下の全部）。</summary>
    public IEnumerable<string> Paths => Leaves([this]).Select(leaf => leaf.NavigatePath!);

    public string ChurnLabel => File?.ChurnLabel ?? "";

    /// <summary>行のツールチップ。リネームは git の綴り（変更前 → 変更後）も見せる。</summary>
    public string ToolTipText => File is { } file
        ? (file.IsRenamed ? $"{file.DisplayPath}\n{file.Path}" : file.Path)
        : Name;

    /// <summary>ファイル一覧をフォルダ階層に組み直し、最上位ノードの並びを返す。</summary>
    public static IReadOnlyList<CommitFileNode> Build(IEnumerable<CommitFileStat> files)
        => Grow(new CommitFileNode(""), files, file => file.Path,
            name => new CommitFileNode(name), (name, file) => new CommitFileNode(name, file)).Children.ToArray();
}
