using sk0ya.Loomo.App.ViewModels;

namespace sk0ya.Loomo.App.Services;

/// <summary>ファイル一覧の読み取りと、並べ替え・絞り込み（WPF 無しでそのまま検証できる）。</summary>
public static class FilesListing
{
    /// <summary>読んだ一覧。<paramref name="Missing"/> はフォルダーそのものが無いとき。</summary>
    public readonly record struct ReadResult(List<FileEntryViewModel> Items, bool ReadFailed = false, bool Missing = false);

    /// <summary>フォルダーの直下を読む。Git の状態は一覧を集めたあとで一括で照会する（<see cref="ReadGitMarks"/>）——
    /// 項目ごとに check-ignore を起動すると、件数ぶん同期プロセスを起動して UI を固める。</summary>
    public static ReadResult Read(string folder, CancellationToken ct)
    {
        if (folder.Length == 0 || !Directory.Exists(folder))
            return new ReadResult([], Missing: folder.Length > 0);

        var items = new List<FileEntryViewModel>();
        try
        {
            foreach (var path in Directory.EnumerateFileSystemEntries(folder))
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    FileSystemInfo info = Directory.Exists(path) ? new DirectoryInfo(path) : new FileInfo(path);
                    items.Add(new FileEntryViewModel(path, info is DirectoryInfo, (info as FileInfo)?.Length ?? 0,
                        info.LastWriteTime, (info.Attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // 読めない項目（別プロセスが消した直後など）はその1件だけ落とす。
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new ReadResult([], ReadFailed: true);
        }
        return new ReadResult(items);
    }

    /// <summary>行に付ける Git の状態と、リポジトリの根のフォルダー行の印（§40.8.2）。git を起動するので背景で呼ぶ。</summary>
    public static List<(FileEntryViewModel Entry, GitChangeKind Status, RepositoryChipViewModel? Chip)> ReadGitMarks(
        GitWorkspaceStatus git, GitRepositoryChips? chips, IReadOnlyList<FileEntryViewModel> entries,
        string folder, bool fresh, CancellationToken ct)
    {
        if (fresh && git.Catalog.RepositoryFor(folder) is { } here)
            git.Load(here.Root, fresh: true, ct);
        var statuses = git.StatusesForPaths(entries.Select(entry => (entry.FullPath, entry.IsDirectory)).ToList(), ct);
        return entries.Select(entry => (entry, statuses.GetValueOrDefault(entry.FullPath, GitChangeKind.None),
            entry.IsDirectory ? chips?.ForRootPath(entry.FullPath) : null)).ToList();
    }

    /// <summary>絞り込み → 並べ替えを適用した表示順を返す。フォルダーは常に先（ファイル管理の作法で、
    /// 並べ替え列を変えても入れ替わらない）。</summary>
    public static List<FileEntryViewModel> Arrange(
        IEnumerable<FileEntryViewModel> source,
        FilesSortColumn column,
        bool descending,
        string filter,
        bool showHidden,
        FilesGroupBy groupBy = FilesGroupBy.None)
    {
        var matches = MatcherFor(filter);
        var items = source
            .Where(e => (showHidden || !e.IsHidden) && matches(e.Name))
            .ToList();

        items.Sort((a, b) =>
        {
            if (a.IsDirectory != b.IsDirectory)
                return a.IsDirectory ? -1 : 1;   // フォルダーが先（昇順・降順に関わらず）
            var c = column switch
            {
                FilesSortColumn.Size => a.Size.CompareTo(b.Size),
                FilesSortColumn.Modified => a.Modified.CompareTo(b.Modified),
                FilesSortColumn.Type => string.CompareOrdinal(a.TypeKey, b.TypeKey),
                _ => CompareNatural(a.Name, b.Name),
            };
            if (c != 0)
                return descending ? -c : c;
            // 同値のときは常に名前昇順で決める（更新のたびに並びが揺れないように）。
            return CompareNatural(a.Name, b.Name);
        });
        if (groupBy == FilesGroupBy.None)
            return items;

        // グループの順序は現在の並べ替え方向に合わせ、グループ内は従来の列ソートを保つ。
        var groups = items.GroupBy(entry => GroupValue(entry, groupBy));
        var orderedGroups = descending
            ? groups.OrderByDescending(group => group.Key.Order)
                .ThenByDescending(group => group.Key.Label, StringComparer.CurrentCultureIgnoreCase)
            : groups.OrderBy(group => group.Key.Order)
                .ThenBy(group => group.Key.Label, StringComparer.CurrentCultureIgnoreCase);
        return orderedGroups.SelectMany(group => group).ToList();
    }

    public static FilesGroupValue GroupValue(FileEntryViewModel entry, FilesGroupBy groupBy)
        => groupBy switch
        {
            FilesGroupBy.Type => entry.IsDirectory
                ? new FilesGroupValue("folder", "フォルダー", 0)
                : new FilesGroupValue(entry.TypeKey, entry.TypeText, 1),
            FilesGroupBy.Modified => entry.Modified == default
                ? new FilesGroupValue("unknown", "更新日時なし", int.MaxValue)
                : new FilesGroupValue(entry.Modified.Date.ToString("yyyyMMdd"),
                    entry.Modified.ToString("yyyy/MM/dd"), entry.Modified.Date.Ticks),
            FilesGroupBy.Size => entry.IsDirectory
                ? new FilesGroupValue("folder", "フォルダー", 0)
                : SizeGroup(entry.Size),
            _ => new FilesGroupValue("", "", 0),
        };

    private static FilesGroupValue SizeGroup(long size)
    {
        var (key, label, order) = size switch
        {
            0 => ("0", "0 B", 1),
            < 1024 => ("small", "1 B ～ 1 KB", 2),
            < 1024 * 1024 => ("kb", "1 KB ～ 1 MB", 3),
            < 1024L * 1024 * 1024 => ("mb", "1 MB ～ 1 GB", 4),
            _ => ("gb", "1 GB 以上", 5),
        };
        return new FilesGroupValue(key, label, order);
    }

    /// <summary>絞り込みの判定。<c>*</c>／<c>?</c> を含めばワイルドカード（全体一致）、
    /// 含まなければ部分一致。どちらも大文字小文字を区別しない。</summary>
    public static Func<string, bool> MatcherFor(string filter)
    {
        filter = filter?.Trim() ?? "";
        if (filter.Length == 0)
            return static _ => true;

        if (filter.Contains('*') || filter.Contains('?'))
        {
            var pattern = "^" + Regex.Escape(filter).Replace("\\*", ".*").Replace("\\?", ".") + "$";
            var regex = new Regex(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            return name => regex.IsMatch(name);
        }

        var needle = filter;
        return name => name.Contains(needle, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>数字を数として読む名前比較（file2 が file10 より前に来る）。
    /// 単純な序数比較だと "file10" &lt; "file2" になり、連番のファイルが並ばない。</summary>
    public static int CompareNatural(string a, string b)
    {
        int i = 0, j = 0;
        while (i < a.Length && j < b.Length)
        {
            if (char.IsDigit(a[i]) && char.IsDigit(b[j]))
            {
                var si = i;
                var sj = j;
                while (i < a.Length && char.IsDigit(a[i])) i++;
                while (j < b.Length && char.IsDigit(b[j])) j++;
                var na = a.AsSpan(si, i - si).TrimStart('0');
                var nb = b.AsSpan(sj, j - sj).TrimStart('0');
                if (na.Length != nb.Length)
                    return na.Length - nb.Length;      // 桁数がそのまま大小
                var digits = na.SequenceCompareTo(nb); // 同桁なら文字列比較＝数値比較
                if (digits != 0)
                    return digits;
                continue;
            }

            var ca = char.ToUpperInvariant(a[i]);
            var cb = char.ToUpperInvariant(b[j]);
            if (ca != cb)
                return ca - cb;
            i++;
            j++;
        }
        return (a.Length - i) - (b.Length - j);
    }
}

/// <summary>グループの識別子・表示名・並べ替え順。空の一覧では生成されないため、空グループが残らない。</summary>
public sealed record FilesGroupValue(string Key, string Label, long Order);
