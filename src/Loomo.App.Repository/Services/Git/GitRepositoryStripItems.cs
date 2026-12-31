using sk0ya.Loomo.App.ViewModels;
using sk0ya.Loomo.Core.Files;

namespace sk0ya.Loomo.App.Services;

/// <summary>リポジトリの帯（§40.8.3）に並べる項目を組む（純関数）。</summary>
internal static class GitRepositoryStripItems
{
    /// <summary>項目を組む：ワークスペースフォルダーの順に、フォルダーを含むリポジトリ
    /// （無ければ管理外のフォルダー）→その下の入れ子のリポジトリ。</summary>
    public static IReadOnlyList<GitRepositoryStripItem> Build(IReadOnlyList<string> folders,
        IReadOnlyList<GitRepositoryInfo> repositories, Func<string, RepositoryChipViewModel?> chipFor)
    {
        var items = new List<GitRepositoryStripItem>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in folders)
        {
            var folder = WorkspacePaths.Normalize(raw);
            var enclosing = repositories
                .Where(r => WorkspacePaths.IsWithin(r.Root, folder))
                .OrderByDescending(r => r.Root.Length)
                .FirstOrDefault();
            if (enclosing is not null)
            {
                if (seen.Add(enclosing.Root))
                    items.Add(new GitRepositoryStripItem(enclosing.Root, enclosing.Name, chipFor(enclosing.Root), true, 0));
            }
            else if (seen.Add(folder))
            {
                items.Add(new GitRepositoryStripItem(folder, $"{WorkspacePaths.FolderName(folder)}（Git 管理外）", null, false, 0));
            }
            foreach (var nested in repositories.Where(r => !string.Equals(r.Root, folder, StringComparison.OrdinalIgnoreCase)
                                                           && WorkspacePaths.IsWithin(folder, r.Root)))
            {
                if (!seen.Add(nested.Root)) continue;
                var label = Path.GetRelativePath(folder, nested.Root).Replace(Path.DirectorySeparatorChar, '/');
                items.Add(new GitRepositoryStripItem(nested.Root, label, chipFor(nested.Root), true, 1)); // 見出し（フォルダー）の下に字下げ
            }
        }
        return DisambiguateTopLevel(items);
    }

    /// <summary>上の段（字下げ 0）の見出しが同じ名前でぶつかったら、ぶつからなくなるまで親フォルダーを前に足す
    /// （<c>Projects/Loomo</c>・<c>wt/Loomo</c>）。ぶつからない見出しは変えない。別の場所に置いたワークツリーや
    /// 同じ名前のフォルダーが並ぶ部屋でも、一覧の時点でどれを選ぶか分かるように（Zed v1.29.1 のリポジトリの選択）。</summary>
    private static IReadOnlyList<GitRepositoryStripItem> DisambiguateTopLevel(List<GitRepositoryStripItem> items)
    {
        var top = items.Where(i => i.Indent == 0).ToList();
        var names = DistinctNames(top.Select(i => i.Root).ToList());
        for (var i = 0; i < items.Count; i++)
        {
            var item = items[i];
            if (item.Indent != 0) continue;
            var name = names[top.IndexOf(item)];
            var plain = WorkspacePaths.FolderName(item.Root);
            if (name != plain && item.Label.StartsWith(plain, StringComparison.Ordinal))
                items[i] = item with { Label = name + item.Label[plain.Length..] };   // 「（Git 管理外）」はそのまま後ろに
        }
        return items;
    }

    /// <summary>フォルダーの見分けられる短い名前（純関数）。同じ名前の組だけ、親フォルダーを 1 段ずつ前に足す。
    /// 区切りは <c>/</c>。根まで遡ってもぶつかるもの（大小違いだけ等）はフルパスにする。</summary>
    internal static IReadOnlyList<string> DistinctNames(IReadOnlyList<string> roots)
    {
        var segments = roots.Select(r => WorkspacePaths.Normalize(r)
            .Split(new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar }, StringSplitOptions.RemoveEmptyEntries)).ToList();
        var depth = roots.Select(_ => 1).ToArray();
        string NameOf(int i) => string.Join('/', segments[i].Skip(Math.Max(0, segments[i].Length - depth[i])));
        for (var round = 0; round < 64; round++)
        {
            var clashes = Enumerable.Range(0, roots.Count)
                .GroupBy(NameOf, StringComparer.OrdinalIgnoreCase)
                .Where(g => g.Count() > 1)
                .SelectMany(g => g)
                .Where(i => depth[i] < segments[i].Length)
                .ToList();
            if (clashes.Count == 0) break;
            foreach (var i in clashes) depth[i]++;
        }
        var names = Enumerable.Range(0, roots.Count).Select(NameOf).ToList();
        return names.Select((name, i) =>
            names.Count(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase)) > 1 ? WorkspacePaths.Normalize(roots[i])
            : depth[i] == 1 ? WorkspacePaths.FolderName(roots[i]) : name).ToList();
    }
}
